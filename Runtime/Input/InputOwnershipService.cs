using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace MToolKit.Runtime.Input
{
  /// <summary>Exposes ownership associated with one execution input source.</summary>
  public interface IInputOwnershipSource
  {
    InputOwnershipService Ownership { get; }
  }

  /// <summary>Tracks desired action enablement while modal or capture leases suppress gameplay.</summary>
  public sealed class InputOwnershipService : IDisposable, IInputStateChangeMonitor
  {
    private sealed class Entry
    {
      public InputAction Action;
      public bool Desired;
      public bool Gameplay;
      public bool ModeManaged;
      public bool MapEligible = true;
      public int CaptureClaims;
      public int EnableClaims;
      public readonly HashSet<InputControl> Held = new HashSet<InputControl>();
    }

    private readonly Dictionary<InputAction, Entry> entries = new Dictionary<InputAction, Entry>();
    private readonly Dictionary<InputControl, int> gameplayControls = new Dictionary<InputControl, int>();
    private readonly Dictionary<InputControl, long> fences = new Dictionary<InputControl, long>();
    private readonly Dictionary<InputControl, List<Entry>> lostFences = new Dictionary<InputControl, List<Entry>>();
    private int modalCount, captureCount;
    private long nextFence;
    private readonly HashSet<InputAction> applyingActions = new HashSet<InputAction>();
    private InputAction modalSuppressedAction;
    private object modalSuppressionOwner;
    private bool watchingDevices, watchingReconnectState, disposed;
    public event Action Changed;
    /// <summary>Scoped per-action conflict gate for this execution source.</summary>
    public InputActionConflictBoundary Conflicts { get; } = new InputActionConflictBoundary();
    public bool HasModal => modalCount != 0;
    public bool IsCapturing => captureCount != 0;
    public bool BlocksGameplay => HasModal || IsCapturing;

    public InputOwnershipService() => InputSystem.onActionChange += OnActionChange;

    public void TrackGameplayAction(InputAction action)
    {
      if (action == null) return;
      GetEntry(action).Gameplay = true;
      Apply(entries[action]);
    }

    public void TrackGameplayMap(InputActionMap map)
    {
      if (map == null) return;
      bool wasEnabled = map.enabled;
      foreach (var action in map.actions)
      {
        bool existed = entries.ContainsKey(action);
        var entry = GetEntry(action);
        if (!existed) entry.Desired = !wasEnabled || action.enabled;
        entry.Gameplay = true;
        entry.ModeManaged = true;
        entry.MapEligible = wasEnabled;
        Apply(entry);
      }
    }

    /// <summary>Changes an action's desired state even while an ownership lease suppresses it.</summary>
    public void SetDesiredAction(InputAction action, bool enabled)
    {
      if (disposed || action == null) return;
      var entry = GetEntry(action);
      entry.Desired = enabled;
      Apply(entry);
    }

    /// <summary>Temporarily contributes an action enablement requirement.</summary>
    /// <remarks>Use this lease or SetDesiredAction for concurrent owners; a redundant raw Enable call cannot identify a new owner.</remarks>
    public IDisposable AcquireActionEnablement(InputAction action)
    {
      ThrowIfDisposed();
      if (action == null) throw new ArgumentNullException(nameof(action));
      var entry = GetEntry(action);
      entry.EnableClaims++;
      try { Apply(entry); }
      catch { entry.EnableClaims--; throw; }
      return new Lease(() =>
      {
        if (disposed) return;
        entry.EnableClaims--;
        Apply(entry);
      });
    }

    public void SetDesiredMap(InputActionMap map, bool enabled)
    {
      if (disposed || map == null) return;
      foreach (var action in map.actions)
      {
        var entry = GetEntry(action);
        entry.Gameplay = true;
        entry.ModeManaged = true;
        entry.MapEligible = enabled;
        Apply(entry);
      }
    }

    public IDisposable AcquireModal() => AcquireModal(null);

    internal IDisposable AcquireModal(object owner)
    {
      ThrowIfDisposed();
      FenceTrackedGameplayControls();
      modalCount++;
      Reconcile(owner);
      Changed?.Invoke();
      return new Lease(() =>
      {
        if (disposed) return;
        FenceTrackedGameplayControls();
        modalCount--; Reconcile(); Changed?.Invoke();
      });
    }

    public IDisposable AcquireCapture(InputAction action)
    {
      ThrowIfDisposed();
      if (action == null) throw new ArgumentNullException(nameof(action));
      if (IsCapturing) throw new InvalidOperationException("An input capture is already active for this execution source.");
      FenceTrackedGameplayControls();
      var captured = new List<Entry>();
      if (action.actionMap != null)
        foreach (var item in action.actionMap.actions) captured.Add(GetEntry(item));
      else captured.Add(GetEntry(action));
      foreach (var entry in captured) entry.CaptureClaims++;
      captureCount++;
      Reconcile();
      Changed?.Invoke();
      return new Lease(() =>
      {
        if (disposed) return;
        FenceTrackedGameplayControls();
        foreach (var entry in captured) entry.CaptureClaims--;
        captureCount--;
        Reconcile();
        Changed?.Invoke();
      });
    }

    /// <summary>Tracks one exact physical control used by a gameplay fallback outside an InputAction.</summary>
    /// <remarks>Keep the returned scope for the consumer lifetime and replace it when the control changes.
    /// A held control is quarantined across modal and capture transitions until physical neutral; retiring
    /// one scope does not clear that quarantine or another consumer's registration.</remarks>
    public IDisposable TrackGameplayControl(InputControl control)
    {
      ThrowIfDisposed();
      if (control == null) throw new ArgumentNullException(nameof(control));
      gameplayControls.TryGetValue(control, out var count);
      gameplayControls[control] = count + 1;
      if (BlocksGameplay) QuarantineControl(control);
      return new Lease(() =>
      {
        if (disposed || !gameplayControls.TryGetValue(control, out var current)) return;
        if (BlocksGameplay) QuarantineControl(control);
        if (current == 1) gameplayControls.Remove(control);
        else gameplayControls[control] = current - 1;
      });
    }

    /// <summary>Whether a tracked gameplay control is eligible after ownership transitions.</summary>
    /// <remarks>The caller should hold a tracking scope before reading a physical edge.</remarks>
    public bool IsGameplayControlEligible(InputControl control)
      => !disposed && control != null && control.device.added && gameplayControls.ContainsKey(control) &&
         !BlocksGameplay && !IsControlQuarantined(control);

    private void FenceTrackedGameplayControls()
    {
      foreach (var control in gameplayControls.Keys) QuarantineControl(control);
    }

    private Entry GetEntry(InputAction action)
    {
      ThrowIfDisposed();
      if (!entries.TryGetValue(action, out var entry))
      {
        entry = new Entry { Action = action, Desired = action.enabled };
        entries.Add(action, entry);
      }
      return entry;
    }

    private bool Blocked(Entry entry) => entry.Gameplay && BlocksGameplay || entry.CaptureClaims > 0;

    internal object SuppressingModalOwner(InputAction action)
      => ReferenceEquals(action, modalSuppressedAction) ? modalSuppressionOwner : null;

    internal bool CanContinueModalHandoff(InputAction action)
      => !disposed && !IsCapturing && HasModal && entries.TryGetValue(action, out var entry) &&
         entry.Gameplay && entry.MapEligible && (entry.Desired || entry.EnableClaims > 0);

    private void Reconcile(object modalOwner = null)
    {
      foreach (var entry in new List<Entry>(entries.Values)) Apply(entry, modalOwner);
    }

    private void Apply(Entry entry, object modalOwner = null)
    {
      if (disposed) return;
      bool blocked = Blocked(entry);
      bool desired = entry.Desired || entry.EnableClaims > 0;
      if (!blocked && desired && entry.MapEligible && !entry.Action.enabled) FenceHeldControls(entry);
      bool enable = desired && entry.MapEligible && !blocked && entry.Held.Count == 0;
      if (entry.Action.enabled == enable) return;
      var priorAction = modalSuppressedAction;
      var priorOwner = modalSuppressionOwner;
      // Mark only the exact disable being issued by this modal acquisition.
      modalSuppressedAction = !enable && modalOwner != null && desired && entry.MapEligible &&
        entry.Gameplay && !IsCapturing ? entry.Action : null;
      modalSuppressionOwner = modalSuppressedAction != null ? modalOwner : null;
      applyingActions.Add(entry.Action);
      try { if (enable) entry.Action.Enable(); else entry.Action.Disable(); }
      finally
      {
        applyingActions.Remove(entry.Action);
        modalSuppressedAction = priorAction;
        modalSuppressionOwner = priorOwner;
      }
    }

    private void FenceHeldControls(Entry entry)
    {
      foreach (var control in entry.Action.controls)
      {
        if (!IsHeld(control) || !entry.Held.Add(control)) continue;
        FenceControl(control);
      }
    }

    // A contextual action can remain enabled during rebinding. Retain the
    // actual held control until neutral without changing that action's state.
    internal void QuarantineControl(InputControl control)
    {
      if (disposed || control == null || !control.device.added || !IsHeld(control)) return;
      FenceControl(control);
    }

    internal bool IsControlQuarantined(InputControl control)
      => control != null && (fences.ContainsKey(control) || lostFences.ContainsKey(control));

    private void FenceControl(InputControl control)
    {
      if (lostFences.ContainsKey(control) || fences.ContainsKey(control)) return;
      long id = ++nextFence;
      fences.Add(control, id);
      try { InputState.AddChangeMonitor(control, this, id); }
      catch { fences.Remove(control); throw; }
      if (!watchingDevices)
      { InputSystem.onDeviceChange += OnDeviceChange; watchingDevices = true; }
    }

    // Pointer positions persist independently of a gesture, so they are not neutral-fenced.
    internal static bool IsHeld(InputControl control)
    {
      if (control is ButtonControl button) return button.isPressed;
      if (control.device is Pointer) return false;
      return (control is AxisControl || control is Vector2Control || control is Vector3Control)
        && control.IsActuated();
    }

    private static bool IsNeutralEvent(InputControl control, InputEventPtr eventPtr)
    {
      if (control is ButtonControl button)
        return button.ReadValueFromEvent(eventPtr, out var buttonValue) && buttonValue <= 0;
      if (control is AxisControl axis)
        return axis.ReadValueFromEvent(eventPtr, out var axisValue) && axisValue == 0;
      if (control is Vector2Control vector2)
        return vector2.ReadValueFromEvent(eventPtr, out var vector2Value) && vector2Value == Vector2.zero;
      if (control is Vector3Control vector3)
        return vector3.ReadValueFromEvent(eventPtr, out var vector3Value) && vector3Value == Vector3.zero;
      return false;
    }
    void IInputStateChangeMonitor.NotifyControlStateChanged(InputControl control, double time, InputEventPtr eventPtr, long monitorIndex)
    {
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) ||
          IsHeld(control) || !fences.TryGetValue(control, out var id) || id != monitorIndex) return;
      RetireFence(control, id);
    }
    void IInputStateChangeMonitor.NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex) { }

    private void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
      if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
      {
        foreach (var pair in new List<KeyValuePair<InputControl, long>>(fences))
        {
          if (!ReferenceEquals(pair.Key.device, device)) continue;
          var affected = new List<Entry>();
          foreach (var entry in entries.Values)
            if (entry.Held.Remove(pair.Key)) affected.Add(entry);
          fences.Remove(pair.Key);
          lostFences[pair.Key] = affected;
          foreach (var entry in affected) Apply(entry);
        }
      }
      else if (change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected)
      {
        foreach (var pair in lostFences)
        {
          if (!ReferenceEquals(pair.Key.device, device) || fences.ContainsKey(pair.Key)) continue;
          fences[pair.Key] = ++nextFence;
          foreach (var entry in pair.Value) { entry.Held.Add(pair.Key); Apply(entry); }
        }
        if (lostFences.Count != 0 && !watchingReconnectState)
        { InputState.onChange += OnReconnectStateChanged; watchingReconnectState = true; }
      }
    }

    private void OnReconnectStateChanged(InputDevice device, InputEventPtr eventPtr)
    {
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())) return;
      foreach (var control in new List<InputControl>(lostFences.Keys))
      {
        if (!ReferenceEquals(control.device, device) || !IsNeutralEvent(control, eventPtr) || IsHeld(control)) continue;
        if (fences.TryGetValue(control, out var id)) RetireFence(control, id);
      }
    }

    private void RetireFence(InputControl control, long id)
    {
      if (!fences.Remove(control)) return;
      bool lost = lostFences.Remove(control);
      if (!lost && control.device.added) InputState.RemoveChangeMonitor(control, this, id);
      foreach (var entry in new List<Entry>(entries.Values))
        if (entry.Held.Remove(control)) Apply(entry);
      if (fences.Count == 0 && lostFences.Count == 0 && watchingDevices)
      { InputSystem.onDeviceChange -= OnDeviceChange; watchingDevices = false; }
      if (lostFences.Count == 0 && watchingReconnectState)
      { InputState.onChange -= OnReconnectStateChanged; watchingReconnectState = false; }
    }

    private void OnActionChange(object changed, InputActionChange change)
    {
      if (disposed) return;
      if (change != InputActionChange.ActionEnabled && change != InputActionChange.ActionDisabled &&
          change != InputActionChange.ActionMapEnabled && change != InputActionChange.ActionMapDisabled) return;
      foreach (var entry in new List<Entry>(entries.Values))
      {
        if (!ReferenceEquals(changed, entry.Action) && !ReferenceEquals(changed, entry.Action.actionMap)) continue;
        if (applyingActions.Contains(entry.Action)) continue;
        if (entry.ModeManaged && ReferenceEquals(changed, entry.Action.actionMap))
          entry.MapEligible = entry.Action.actionMap.enabled;
        else entry.Desired = entry.Action.enabled;
        if (Blocked(entry) || !entry.MapEligible || entry.EnableClaims > 0) Apply(entry);
      }
    }

    private void ThrowIfDisposed() { if (disposed) throw new ObjectDisposedException(nameof(InputOwnershipService)); }
    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      Conflicts.Dispose();
      InputSystem.onActionChange -= OnActionChange;
      if (watchingDevices) InputSystem.onDeviceChange -= OnDeviceChange;
      if (watchingReconnectState) InputState.onChange -= OnReconnectStateChanged;
      foreach (var pair in fences)
        if (!lostFences.ContainsKey(pair.Key) && pair.Key.device.added) InputState.RemoveChangeMonitor(pair.Key, this, pair.Value);
      lostFences.Clear(); fences.Clear(); gameplayControls.Clear();
      var retired = new List<Entry>(entries.Values);
      entries.Clear();
      modalCount = captureCount = 0;
      Changed = null;
      // Release temporary claims and fences without acquiring new monitors during teardown.
      foreach (var entry in retired)
      {
        bool enable = entry.Desired && entry.MapEligible;
        if (entry.Action.enabled == enable) continue;
        if (enable) entry.Action.Enable();
        else entry.Action.Disable();
      }
    }

    private sealed class Lease : IDisposable
    {
      private Action release;
      public Lease(Action release) => this.release = release;
      public void Dispose() { var action = release; release = null; action?.Invoke(); }
    }
  }
}
