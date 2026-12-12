using System;
using System.Collections;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using Serilog;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Composites;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Processors;
using UnityEngine.InputSystem.UI;
using UnityEngine.InputSystem.Utilities;
using Object = UnityEngine.Object;

namespace MToolKit.Runtime.Input
{
  /// <summary>Native operations claimed by a scoped UI owner.</summary>
  public enum NativeUiNavigationOperations { Cancel, All, Menu }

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

    private sealed class TextFocusLease : IDisposable
    {
      private NativeUiInputBoundary owner;
      public TextFocusLease(NativeUiInputBoundary owner) => this.owner = owner;
      public void Dispose() { var current = owner; owner = null; current?.ReleaseTextFocus(); }
    }

    private static readonly Dictionary<EventSystem, NativeUiInputBoundary> owners = new();
    // Ownership transfer is transactional and must complete before optional observers run.
    internal static event Action<EventSystem, NativeUiInputBoundary> OwnershipCreated;
    internal static event Action<EventSystem> NavigationResumed;

    /// <summary>Raised synchronously after an endpoint boundary is created.</summary>
    public static event Action<EventSystem, NativeUiInputBoundary> Created;

    /// <summary>Finds the boundary already responsible for an EventSystem without taking ownership of it.</summary>
    public static bool TryGet(EventSystem events, out NativeUiInputBoundary boundary)
    {
      if (events == null) { boundary = null; return false; }
      return owners.TryGetValue(events, out boundary);
    }
    private readonly EventSystem events;
    private readonly InputSystemUIInputModule module;
    private readonly List<ReferenceSwap> swaps = new();
    private Dictionary<InputControl, long> monitors = new();
    private long nextMonitorIndex;
    private NativeUiBoundaryTransition transition;
    private Coroutine pending;
    private Coroutine cancelPending;
    private int leases;
    private int menuLeases;
    private int textFocusLeases;
    private int cancelLeases;
    private bool desiredNavigation;
    private bool fencing;
    private bool navigationExposed;
    private bool cancelFencing;
    private bool monitoring;
    private InputActionReference detachedCancel;
    private bool borrowedCancelEnable;
    private bool disposed;
    private bool finished;
    private bool refreshQueued;
    private Dictionary<InputControl, StickMoveGroup> stickMoveGroups = new();

    /// <summary>The endpoint's Cancel action, including while native dispatch is temporarily gated.</summary>
    public InputAction CancelAction
    {
      get
      {
        if (module == null || finished) return null;
        var reference = module.cancel != null ? module.cancel : detachedCancel;
        return reference != null ? reference.action : null;
      }
    }

    public NativeUiInputBoundary(EventSystem events, InputSystemUIInputModule module, IInputActionSource source)
      : this(events, module, source ?? throw new ArgumentNullException(nameof(source)), true) { }

    // Some hosts provide their own native endpoint and binding asset.
    internal static NativeUiInputBoundary ForExistingBindings(EventSystem events, InputSystemUIInputModule module)
      => new(events, module, null, false);

    private NativeUiInputBoundary(EventSystem events, InputSystemUIInputModule module, IInputActionSource source,
      bool registerOwner)
    {
      this.events = events != null ? events : throw new ArgumentNullException(nameof(events));
      this.module = module != null ? module : throw new ArgumentNullException(nameof(module));
      if (module.gameObject != events.gameObject)
        throw new ArgumentException("The input module must belong to the supplied EventSystem.", nameof(module));
      if (registerOwner && owners.ContainsKey(events))
        throw new InvalidOperationException("The EventSystem already has an input boundary.");
      if (registerOwner) owners.Add(events, this);
      try
      {
        // Do not assign module.actionsAsset: Unity rewrites every reference by name.
        if (source != null)
        {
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
        }
        transition = events.gameObject.AddComponent<NativeUiBoundaryTransition>();
        transition.Owner = this;
        if (registerOwner)
        {
          OwnershipCreated?.Invoke(events, this);
          NotifyCreated();
        }
      }
      catch
      {
        Finish();
        throw;
      }
    }

    private void NotifyCreated()
    {
      var observers = Created;
      if (observers == null) return;
      foreach (Action<EventSystem, NativeUiInputBoundary> observer in observers.GetInvocationList())
      {
        try { observer(events, this); }
        catch (Exception exception)
        { Log.ForContext<NativeUiInputBoundary>().Warning(exception, "Native UI boundary observer failed"); }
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
      if (!fencing || navigationExposed) events.sendNavigationEvents = enabled;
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

    /// <summary>Temporarily yields menu-owned navigation to an eligible native text field.</summary>
    /// <remarks>Independent All leases remain exclusive. Exposure waits for neutral and a UI transition.</remarks>
    public IDisposable AcquireTextFocus()
    {
      if (disposed || finished) throw new ObjectDisposedException(nameof(NativeUiInputBoundary));
      if (events == null || module == null) throw new InvalidOperationException("The native UI endpoint was destroyed.");
      textFocusLeases++;
      try { if (fencing && !IsNavigationBlocked()) ScheduleIfNeutral(); }
      catch { textFocusLeases--; throw; }
      return new TextFocusLease(this);
    }

    private void ReleaseTextFocus()
    {
      if (finished || textFocusLeases == 0) return;
      textFocusLeases--;
      if (fencing && IsNavigationBlocked()) CloseNavigation();
    }

    private bool IsNavigationBlocked() => leases != 0 || (menuLeases != 0 && textFocusLeases == 0);

    private void CloseNavigation()
    {
      CancelPending();
      navigationExposed = false;
      if (events != null) events.sendNavigationEvents = false;
    }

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
      if (operations != NativeUiNavigationOperations.All && operations != NativeUiNavigationOperations.Menu)
        throw new ArgumentOutOfRangeException(nameof(operations));
      if (operations == NativeUiNavigationOperations.All) leases++; else menuLeases++;
      if (!fencing)
      {
        desiredNavigation = events.sendNavigationEvents;
        fencing = true;
        try { BeginMonitoring(); }
        catch
        {
          fencing = false;
          if (operations == NativeUiNavigationOperations.All) leases--; else menuLeases--;
          throw;
        }
      }
      if (IsNavigationBlocked()) CloseNavigation();
      else ScheduleIfNeutral();
      return new Lease(this, operations);
    }

    private void Release(NativeUiNavigationOperations operations)
    {
      if (operations == NativeUiNavigationOperations.Cancel)
      {
        if (!finished && cancelLeases > 0 && --cancelLeases == 0) ScheduleCancelIfNeutral();
        return;
      }
      if (finished) return;
      if (operations == NativeUiNavigationOperations.Menu)
      { if (menuLeases == 0) return; menuLeases--; }
      else
      { if (leases == 0) return; leases--; }
      if (IsNavigationBlocked()) CloseNavigation();
      else if (navigationExposed && menuLeases == 0)
      { fencing = false; navigationExposed = false; FinishTransitionIfIdle(); }
      else ScheduleIfNeutral();
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      leases = 0;
      menuLeases = 0;
      textFocusLeases = 0;
      cancelLeases = 0;
      navigationExposed = false;
      if (!fencing && !cancelFencing) Finish();
      else { ScheduleIfNeutral(); ScheduleCancelIfNeutral(); }
    }

    private void BeginMonitoring()
    {
      bool started = !monitoring;
      if (!monitoring)
      {
        monitoring = true;
        InputSystem.onActionChange += OnActionChange;
        InputSystem.onDeviceChange += OnDeviceChange;
      }
      try { RefreshControls(); }
      catch { if (started) StopMonitoring(); throw; }
    }

    private void RefreshControls()
    {
      var next = new List<InputControl>();
      var nonMove = new List<InputControl>();
      InputActionReference move = null;
      if (module != null)
      {
        move = module.move;
        AddControls(next, move);
        AddControls(nonMove, module.submit);
        AddControls(nonMove, module.cancel);
        if (cancelFencing) AddControls(nonMove, detachedCancel);
        foreach (var control in nonMove)
          if (!next.Contains(control)) next.Add(control);
      }
      var nextStickGroups = ResolveStickMoveGroups(move, nonMove);
      var nextMonitors = new Dictionary<InputControl, long>(next.Count);
      try
      {
        foreach (var control in next)
        {
          if (!monitors.TryGetValue(control, out var index))
          {
            // Unity removes monitors by device, instance, and index. Controls
            // on the same device need distinct indices to survive rebinding.
            index = ++nextMonitorIndex;
            InputState.AddChangeMonitor(control, this, index);
          }
          nextMonitors.Add(control, index);
        }
      }
      catch
      {
        foreach (var pair in nextMonitors)
          if (!monitors.ContainsKey(pair.Key) && pair.Key.device.added)
            InputState.RemoveChangeMonitor(pair.Key, this, pair.Value);
        throw;
      }
      foreach (var pair in monitors)
        if (pair.Key.device.added && !nextMonitors.ContainsKey(pair.Key))
          InputState.RemoveChangeMonitor(pair.Key, this, pair.Value);
      monitors = nextMonitors;
      stickMoveGroups = nextStickGroups;
    }

    private static void AddControls(List<InputControl> result, InputActionReference reference)
    {
      var action = reference != null ? reference.action : null;
      if (action == null) return;
      foreach (var control in action.controls)
      {
        if (control == null || !control.device.added || result.Contains(control)) continue;
        result.Add(control);
      }
    }

    private bool IsNeutral()
    {
      foreach (var control in monitors.Keys)
        if (control.device.added && control.EvaluateMagnitude() > 0.0001f &&
          (!stickMoveGroups.TryGetValue(control, out var group) || !group.IsNeutral())) return false;
      return true;
    }

    // Recognize an explicitly dead-zoned native analog composite. Other bindings still
    // require physical release, including keyboard, D-pad, Submit, and Cancel.
    private static Dictionary<InputControl, StickMoveGroup> ResolveStickMoveGroups(
      InputActionReference reference, List<InputControl> nonMove)
    {
      var result = new Dictionary<InputControl, StickMoveGroup>();
      var move = reference != null ? reference.action : null;
      if (move?.type != InputActionType.PassThrough || !string.IsNullOrEmpty(move.processors) ||
        !string.IsNullOrEmpty(move.interactions))
        return result;

      var bindings = move.bindings;
      for (var root = 0; root < bindings.Count; root++)
      {
        if (!TryGetStickDeadzone(move, root, out var processor)) continue;
        var parts = new List<(AxisControl Control, bool Horizontal)>();
        if (!CollectStickMoveParts(move, root, parts)) continue;
        var group = new StickMoveGroup(processor, parts);
        foreach (var part in parts)
          if (!nonMove.Contains(part.Control)) result.Add(part.Control, group);
      }
      return result;
    }

    private static bool TryGetStickDeadzone(InputAction move, int root, out StickDeadzoneProcessor processor)
    {
      processor = null;
      var binding = move.bindings[root];
      if (!binding.isComposite || string.IsNullOrEmpty(binding.effectivePath) ||
        string.IsNullOrEmpty(binding.effectiveProcessors) || !string.IsNullOrEmpty(binding.effectiveInteractions))
        return false;

      string name = NameAndParameters.Parse(binding.effectivePath).name;
      if (InputSystem.TryGetBindingComposite(name) != typeof(Vector2Composite) ||
        move.GetParameterValue(name + ":mode", root)?.ToInt32() != (int)Vector2Composite.Mode.Analog)
        return false;

      using var processors = NameAndParameters.ParseMultiple(binding.effectiveProcessors).GetEnumerator();
      if (!processors.MoveNext()) return false;
      string radial = processors.Current.name;
      if (InputSystem.TryGetProcessor(radial) != typeof(StickDeadzoneProcessor) || processors.MoveNext()) return false;
      var minimum = move.GetParameterValue(radial + ":min", root);
      var maximum = move.GetParameterValue(radial + ":max", root);
      if (!minimum.HasValue || !maximum.HasValue) return false;
      processor = new StickDeadzoneProcessor { min = minimum.Value.ToSingle(), max = maximum.Value.ToSingle() };
      return true;
    }

    private static bool CollectStickMoveParts(InputAction move, int root,
      List<(AxisControl Control, bool Horizontal)> parts)
    {
      var bindings = move.bindings;
      var controls = move.controls;
      for (var index = root + 1; index < bindings.Count && bindings[index].isPartOfComposite; index++)
      {
        var part = bindings[index];
        if (string.IsNullOrEmpty(part.effectivePath)) continue;
        if (!string.IsNullOrEmpty(part.effectiveProcessors) || !string.IsNullOrEmpty(part.effectiveInteractions)) return false;
        bool horizontal = string.Equals(part.name, "left", StringComparison.OrdinalIgnoreCase) ||
          string.Equals(part.name, "right", StringComparison.OrdinalIgnoreCase);
        if (!horizontal && !string.Equals(part.name, "up", StringComparison.OrdinalIgnoreCase) &&
          !string.Equals(part.name, "down", StringComparison.OrdinalIgnoreCase))
          return false;
        foreach (var control in controls)
        {
          if (!InputControlPath.Matches(part.effectivePath, control)) continue;
          if (control is not AxisControl axis || axis.parent is not StickControl stick ||
            (axis != stick.up && axis != stick.down && axis != stick.left && axis != stick.right) ||
            move.GetBindingIndexForControl(control) != index || HasOtherMoveBinding(bindings, index, control))
            return false;
          parts.Add((axis, horizontal));
        }
      }
      return parts.Count != 0;
    }

    private static bool HasOtherMoveBinding(ReadOnlyArray<InputBinding> bindings, int ownIndex, InputControl control)
    {
      for (var index = 0; index < bindings.Count; index++)
      {
        var binding = bindings[index];
        if (index != ownIndex && !binding.isComposite && !string.IsNullOrEmpty(binding.effectivePath) &&
          InputControlPath.Matches(binding.effectivePath, control)) return true;
      }
      return false;
    }

    private sealed class StickMoveGroup
    {
      private readonly StickDeadzoneProcessor processor;
      private readonly List<(AxisControl Control, bool Horizontal)> parts;

      internal StickMoveGroup(StickDeadzoneProcessor processor, List<(AxisControl Control, bool Horizontal)> parts)
      {
        this.processor = processor;
        this.parts = parts;
      }

      internal bool IsNeutral()
      {
        // Bound the composite's magnitude without letting opposing live sticks cancel.
        // Unity chooses one value per part and subtracts the opposite direction.
        var upperBound = Vector2.zero;
        foreach (var part in parts)
        {
          if (!part.Control.device.added) continue;
          float value = part.Control.ReadValue();
          if (!(value >= 0f)) return false;
          if (part.Horizontal) upperBound.x = Mathf.Max(upperBound.x, value);
          else upperBound.y = Mathf.Max(upperBound.y, value);
        }
        return processor.Process(upperBound).sqrMagnitude == 0f;
      }
    }

    private void ScheduleIfNeutral()
    {
      if (finished || !fencing || IsNavigationBlocked() || navigationExposed || pending != null) return;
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
      if (finished || !fencing || IsNavigationBlocked()) yield break;
      if (events == null || module == null) { Finish(false); yield break; }
      if (!IsNeutral() || EventSystem.current != events || events.currentInputModule != module || !module.isActiveAndEnabled)
        yield break;
      events.sendNavigationEvents = desiredNavigation;
      if (desiredNavigation) NavigationResumed?.Invoke(events);
      if (menuLeases != 0) { navigationExposed = true; yield break; }
      fencing = false;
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
      foreach (var pair in monitors)
        if (pair.Key.device.added) InputState.RemoveChangeMonitor(pair.Key, this, pair.Value);
      monitors.Clear();
      stickMoveGroups.Clear();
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
      if (!ReferenceEquals(events, null) && owners.TryGetValue(events, out var registered) &&
          ReferenceEquals(registered, this))
        owners.Remove(events);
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
