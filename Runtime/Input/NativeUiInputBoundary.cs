using System;
using System.Collections;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Runtime.Input
{
  /// <summary>Native operations claimed by a scoped UI owner.</summary>
  public enum NativeUiNavigationOperations { Cancel, All }

  /// <summary>Coordinates one explicitly supplied native UI endpoint with contextual input.</summary>
  public sealed class NativeUiInputBoundary : IDisposable, IInputStateChangeMonitor
  {
    private sealed class ReferenceSwap
    {
      public Func<InputActionReference> Get;
      public Action<InputActionReference> Set;
      public InputActionReference Original;
      public InputActionReference Replacement;
    }

    private sealed class Lease : IDisposable
    {
      private NativeUiInputBoundary owner;
      private readonly NativeUiNavigationOperations operations;
      public Lease(NativeUiInputBoundary owner, NativeUiNavigationOperations operations)
      { this.owner = owner; this.operations = operations; }
      public void Dispose()
      {
        var current = owner;
        owner = null;
        current?.Release(operations);
      }
    }

    private static readonly Dictionary<EventSystem, NativeUiInputBoundary> owners = new();
    private readonly EventSystem events;
    private readonly InputSystemUIInputModule module;
    private readonly List<ReferenceSwap> swaps = new();
    private readonly List<InputControl> controls = new();
    private NativeUiBoundaryTransition transition;
    private Coroutine pending;
    private Coroutine cancelPending;
    private int leases;
    private int cancelLeases;
    private bool desiredNavigation;
    private bool fencing;
    private bool cancelFencing;
    private bool monitoring;
    private InputActionReference detachedCancel;
    private bool borrowedCancelEnable;
    private bool disposed;
    private bool finished;
    private bool refreshQueued;

    public NativeUiInputBoundary(EventSystem events, InputSystemUIInputModule module, IInputActionSource source)
    {
      this.events = events != null ? events : throw new ArgumentNullException(nameof(events));
      this.module = module != null ? module : throw new ArgumentNullException(nameof(module));
      if (source == null) throw new ArgumentNullException(nameof(source));
      if (module.gameObject != events.gameObject)
        throw new ArgumentException("The input module must belong to the supplied EventSystem.", nameof(module));
      if (owners.ContainsKey(events))
        throw new InvalidOperationException("The EventSystem already has an input boundary.");
      owners.Add(events, this);
      try
      {
        // Do not assign module.actionsAsset: Unity rewrites every reference by name.
        Bind(() => module.move, value => module.move = value, source);
        Bind(() => module.submit, value => module.submit = value, source);
        Bind(() => module.cancel, value => module.cancel = value, source);
        Bind(() => module.point, value => module.point = value, source);
        Bind(() => module.leftClick, value => module.leftClick = value, source);
        Bind(() => module.rightClick, value => module.rightClick = value, source);
        Bind(() => module.middleClick, value => module.middleClick = value, source);
        Bind(() => module.scrollWheel, value => module.scrollWheel = value, source);
        Bind(() => module.trackedDevicePosition, value => module.trackedDevicePosition = value, source);
        Bind(() => module.trackedDeviceOrientation, value => module.trackedDeviceOrientation = value, source);
        transition = events.gameObject.AddComponent<NativeUiBoundaryTransition>();
        transition.Owner = this;
      }
      catch
      {
        Finish();
        throw;
      }
    }

    private void Bind(Func<InputActionReference> get, Action<InputActionReference> set, IInputActionSource source)
    {
      var original = get();
      var action = original != null ? original.action : null;
      if (action == null) return;
      var resolved = source.ResolveRuntimeAction(action);
      if (resolved == null || ReferenceEquals(action, resolved)) return;
      var replacement = CreateExecutionReference(source, resolved);
      var swap = new ReferenceSwap { Get = get, Set = set, Original = original, Replacement = replacement };
      swaps.Add(swap);
      set(replacement);
    }

    private static InputActionReference CreateExecutionReference(IInputActionSource source, InputAction resolved)
    {
      var asset = source.RuntimeActions;
      InputActionMap actualMap = null;
      if (asset != null)
        foreach (var map in asset.actionMaps)
          foreach (var candidate in map.actions)
            if (ReferenceEquals(candidate, resolved)) actualMap = map;
      if (actualMap == null)
        throw new InvalidOperationException("Resolved action is not a member of the execution asset.");

      var reference = ScriptableObject.CreateInstance<InputActionReference>();
      try
      {
        // Set(action) requires a map.asset back-reference, which serialized assets
        // can lack. The explicit-asset overload also accepts map and action IDs.
        reference.Set(asset, actualMap.id.ToString(), resolved.id.ToString());
        if (!ReferenceEquals(reference.action, resolved))
          throw new InvalidOperationException("Execution reference resolved a different action object.");
        return reference;
      }
      catch
      {
        if (Application.isPlaying) Object.Destroy(reference);
        else Object.DestroyImmediate(reference);
        throw;
      }
    }
    /// <summary>Sets the endpoint's current desired navigation state, including while fenced.</summary>
    public void SetDesiredNavigationEnabled(bool enabled)
    {
      if (disposed || finished) throw new ObjectDisposedException(nameof(NativeUiInputBoundary));
      if (events == null) throw new InvalidOperationException("The native UI endpoint was destroyed.");
      desiredNavigation = enabled;
      if (!fencing) events.sendNavigationEvents = enabled;
    }

    /// <summary>Notifies the boundary when endpoint activation or EventSystem routing changes.</summary>
    public void NotifyEndpointStateChanged()
    {
      if (finished || (!fencing && !cancelFencing)) return;
      if (events == null || module == null) { Finish(false); return; }
      CancelPending();
      CancelPartialPending();
      RefreshControls();
      ScheduleIfNeutral();
      ScheduleCancelIfNeutral();
    }

    internal void TransitionDisabled()
    {
      CancelPending();
      CancelPartialPending();
    }

    public IDisposable AcquireNavigationOwnership() => AcquireNavigationOwnership(NativeUiNavigationOperations.All);

    public IDisposable AcquireNavigationOwnership(NativeUiNavigationOperations operations)
    {
      if (disposed || finished) throw new ObjectDisposedException(nameof(NativeUiInputBoundary));
      if (events == null || module == null) throw new InvalidOperationException("The native UI endpoint was destroyed.");
      if (operations == NativeUiNavigationOperations.Cancel)
      {
        if (cancelLeases++ == 0)
        {
          CancelPartialPending();
          if (!cancelFencing)
          {
            cancelFencing = true;
            try
            {
              detachedCancel = module.cancel;
              var action = detachedCancel != null ? detachedCancel.action : null;
              bool wasEnabled = action != null && action.enabled;
              module.cancel = null;
              // Unity can disable an action it originally enabled for the module.
              // Contextual consumers still need that execution action while native
              // Cancel is detached.
              borrowedCancelEnable = wasEnabled && !action.enabled;
              if (borrowedCancelEnable) action.Enable();
              BeginMonitoring();
            }
            catch
            {
              cancelLeases = 0;
              cancelFencing = false;
              try { RestoreDetachedCancel(); }
              finally
              {
                if (!fencing) StopMonitoring();
                else RefreshControls();
              }
              throw;
            }
          }
        }
        return new Lease(this, operations);
      }
      if (operations != NativeUiNavigationOperations.All) throw new ArgumentOutOfRangeException(nameof(operations));
      if (leases++ == 0)
      {
        if (!fencing)
        {
          desiredNavigation = events.sendNavigationEvents;
          fencing = true;
          events.sendNavigationEvents = false;
          BeginMonitoring();
        }
        CancelPending();
      }
      return new Lease(this, operations);
    }

    private void Release(NativeUiNavigationOperations operations)
    {
      if (operations == NativeUiNavigationOperations.Cancel)
      {
        if (!finished && cancelLeases > 0 && --cancelLeases == 0) ScheduleCancelIfNeutral();
        return;
      }
      if (finished || leases == 0) return;
      if (--leases == 0) ScheduleIfNeutral();
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      leases = 0;
      cancelLeases = 0;
      if (!fencing && !cancelFencing) Finish();
      else { ScheduleIfNeutral(); ScheduleCancelIfNeutral(); }
    }

    private void BeginMonitoring()
    {
      if (!monitoring)
      {
        monitoring = true;
        InputSystem.onActionChange += OnActionChange;
        InputSystem.onDeviceChange += OnDeviceChange;
      }
      RefreshControls();
    }

    private void RefreshControls()
    {
      foreach (var control in controls)
        if (control.device.added) InputState.RemoveChangeMonitor(control, this);
      controls.Clear();
      if (module == null) return;
      AddControls(module.move);
      AddControls(module.submit);
      AddControls(module.cancel);
      if (cancelFencing) AddControls(detachedCancel);
    }

    private void AddControls(InputActionReference reference)
    {
      var action = reference != null ? reference.action : null;
      if (action == null) return;
      foreach (var control in action.controls)
      {
        if (control == null || !control.device.added || controls.Contains(control)) continue;
        controls.Add(control);
        InputState.AddChangeMonitor(control, this);
      }
    }

    private bool IsNeutral()
    {
      foreach (var control in controls)
        if (control.device.added && control.EvaluateMagnitude() > 0.0001f) return false;
      return true;
    }

    private void ScheduleIfNeutral()
    {
      if (finished || !fencing || leases != 0 || pending != null) return;
      if (events == null || module == null || transition == null)
      {
        Finish(false);
        return;
      }
      if (!IsNeutral() || !transition.isActiveAndEnabled) return;
      pending = transition.StartCoroutine(RearmAfterUiTransition());
    }

    private IEnumerator RearmAfterUiTransition()
    {
      // Coroutines resume after Update. Keep navigation closed through at least one
      // following EventSystem update; onAfterUpdate runs too early for this purpose.
      yield return null;
      pending = null;
      if (finished || !fencing || leases != 0) yield break;
      if (events == null || module == null) { Finish(false); yield break; }
      if (!IsNeutral() || EventSystem.current != events || events.currentInputModule != module || !module.isActiveAndEnabled)
        yield break;
      fencing = false;
      events.sendNavigationEvents = desiredNavigation;
      FinishTransitionIfIdle();
    }

    private bool IsCancelNeutral()
    {
      var action = detachedCancel != null ? detachedCancel.action : null;
      if (action == null) return true;
      foreach (var control in action.controls)
        if (control.device.added && control.EvaluateMagnitude() > 0.0001f) return false;
      return true;
    }

    private void ScheduleCancelIfNeutral()
    {
      if (finished || !cancelFencing || cancelLeases != 0 || cancelPending != null) return;
      if (events == null || module == null || transition == null) { Finish(false); return; }
      if (!IsCancelNeutral() || !transition.isActiveAndEnabled) return;
      cancelPending = transition.StartCoroutine(RearmCancelAfterUiTransition());
    }

    private IEnumerator RearmCancelAfterUiTransition()
    {
      yield return null;
      cancelPending = null;
      if (finished || !cancelFencing || cancelLeases != 0) yield break;
      if (events == null || module == null) { Finish(false); yield break; }
      if (!IsCancelNeutral() || EventSystem.current != events || events.currentInputModule != module || !module.isActiveAndEnabled)
        yield break;
      RestoreDetachedCancel();
      cancelFencing = false;
      FinishTransitionIfIdle();
    }

    private void RestoreDetachedCancel()
    {
      var action = detachedCancel != null ? detachedCancel.action : null;
      if (module != null && module.cancel == null && detachedCancel != null)
      {
        bool enabledBeforeRestore = action != null && action.enabled;
        // Hand the enable back to Unity's module before restoring its reference.
        if (borrowedCancelEnable && enabledBeforeRestore) action.Disable();
        module.cancel = detachedCancel;
        // Reattaching a null module slot enables its new action even if it was
        // deliberately disabled while detached; retain that current state.
        if (!enabledBeforeRestore && action != null && action.enabled) action.Disable();
      }
      detachedCancel = null;
      borrowedCancelEnable = false;
    }

    private void FinishTransitionIfIdle()
    {
      if (fencing || cancelFencing) return;
      StopMonitoring();
      if (disposed) Finish();
    }

    private void CancelPending()
    {
      if (pending == null) return;
      if (transition != null) transition.StopCoroutine(pending);
      pending = null;
    }

    private void CancelPartialPending()
    {
      if (cancelPending == null) return;
      if (transition != null) transition.StopCoroutine(cancelPending);
      cancelPending = null;
    }

    private void OnActionChange(object value, InputActionChange change)
    {
      if (change == InputActionChange.BoundControlsChanged) QueueRefresh();
    }

    private void OnDeviceChange(InputDevice device, InputDeviceChange change) => QueueRefresh();

    private void QueueRefresh()
    {
      if ((!fencing && !cancelFencing) || finished || refreshQueued) return;
      refreshQueued = true;
      InputSystem.onAfterUpdate += RefreshAfterInput;
    }

    private void RefreshAfterInput()
    {
      InputSystem.onAfterUpdate -= RefreshAfterInput;
      refreshQueued = false;
      if ((!fencing && !cancelFencing) || finished) return;
      CancelPending();
      CancelPartialPending();
      RefreshControls();
      ScheduleIfNeutral();
      ScheduleCancelIfNeutral();
    }

    void IInputStateChangeMonitor.NotifyControlStateChanged(InputControl control, double time,
      InputEventPtr eventPtr, long monitorIndex)
    {
      ScheduleIfNeutral();
      ScheduleCancelIfNeutral();
    }
    void IInputStateChangeMonitor.NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex) { }

    private void StopMonitoring()
    {
      CancelPending();
      CancelPartialPending();
      InputSystem.onActionChange -= OnActionChange;
      InputSystem.onDeviceChange -= OnDeviceChange;
      if (refreshQueued) InputSystem.onAfterUpdate -= RefreshAfterInput;
      refreshQueued = false;
      foreach (var control in controls)
        if (control.device.added) InputState.RemoveChangeMonitor(control, this);
      controls.Clear();
      monitoring = false;
    }

    internal void TransitionDestroyed()
    {
      transition = null;
      Finish(false);
    }

    private void Finish(bool restoreNavigation = true)
    {
      if (finished) return;
      finished = true;
      StopMonitoring();
      if (events != null && fencing && restoreNavigation) events.sendNavigationEvents = desiredNavigation;
      // A destroyed Unity object compares equal to null but still owns a dictionary entry.
      if (!ReferenceEquals(events, null)) owners.Remove(events);
      for (int i = swaps.Count - 1; i >= 0; i--)
      {
        var swap = swaps[i];
        if (module != null && ReferenceEquals(swap.Get(), swap.Replacement)) swap.Set(swap.Original);
        if (swap.Replacement != null) Object.Destroy(swap.Replacement);
      }
      swaps.Clear();
      if (transition != null)
      {
        transition.Owner = null;
        Object.Destroy(transition);
        transition = null;
      }
    }
  }

  // Exists only to host a scoped, single-shot transition coroutine; it has no Update loop.
  internal sealed class NativeUiBoundaryTransition : MonoBehaviour
  {
    internal NativeUiInputBoundary Owner;
    private void OnEnable() => Owner?.NotifyEndpointStateChanged();
    private void OnDisable() => Owner?.TransitionDisabled();
    private void OnDestroy() => Owner?.TransitionDestroyed();
  }
}
