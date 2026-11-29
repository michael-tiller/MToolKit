using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace MToolKit.Runtime.Input
{
  /// <summary>Per-execution-source gate for actions sharing a physical gesture with contextual owners.</summary>
  /// <remarks>Consumers of a conflicting action must call <see cref="IsConsumed"/> from its callback before invoking domain behavior.</remarks>
  public sealed class InputActionConflictBoundary : IDisposable, IInputStateChangeMonitor
  {
    private sealed class Fence
    {
      public long Index;
      public bool Lost;
      public readonly HashSet<InputAction> Actions = new HashSet<InputAction>();
    }

    private readonly List<Func<InputAction, InputControl, bool>> resolvers = new List<Func<InputAction, InputControl, bool>>();
    private readonly Dictionary<InputControl, Fence> fences = new Dictionary<InputControl, Fence>();
    private long nextIndex;
    private bool watchingDevices, watchingReconnect, disposed;

    internal IDisposable Register(Func<InputAction, InputControl, bool> resolver)
    {
      if (disposed) throw new ObjectDisposedException(nameof(InputActionConflictBoundary));
      if (resolver == null) throw new ArgumentNullException(nameof(resolver));
      resolvers.Add(resolver);
      return new Registration(() => resolvers.Remove(resolver));
    }

    /// <summary>Returns true when this action's actual control is owned by a contextual claim or its held gesture.</summary>
    public bool IsConsumed(InputAction action, InputControl control)
    {
      if (disposed || action == null || control == null) return false;
      if (fences.TryGetValue(control, out var current) && current.Actions.Contains(action)) return true;
      foreach (var resolver in new List<Func<InputAction, InputControl, bool>>(resolvers))
      {
        if (!resolver(action, control)) continue;
        FenceActions(control, new[] { action });
        return true;
      }
      return false;
    }

    internal void FenceActions(InputControl control, IEnumerable<InputAction> actions)
    {
      if (disposed || control == null || actions == null || !control.device.added) return;
      if (!fences.TryGetValue(control, out var fence))
      {
        fence = new Fence { Index = ++nextIndex };
        fences.Add(control, fence);
        InputState.AddChangeMonitor(control, this, fence.Index);
        if (!watchingDevices) { InputSystem.onDeviceChange += OnDeviceChange; watchingDevices = true; }
      }
      foreach (var action in actions) if (action != null) fence.Actions.Add(action);
    }

    void IInputStateChangeMonitor.NotifyControlStateChanged(InputControl control, double time,
      InputEventPtr eventPtr, long monitorIndex)
    {
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) ||
          !fences.TryGetValue(control, out var fence) || fence.Lost || fence.Index != monitorIndex || control.IsActuated()) return;
      Retire(control, fence);
    }

    void IInputStateChangeMonitor.NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex) { }

    private void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
      if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
      {
        foreach (var pair in fences)
          if (ReferenceEquals(pair.Key.device, device)) pair.Value.Lost = true;
      }
      else if ((change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected) && !watchingReconnect)
      {
        foreach (var pair in fences)
          if (pair.Value.Lost && ReferenceEquals(pair.Key.device, device))
          { InputState.onChange += OnReconnectStateChanged; watchingReconnect = true; break; }
      }
    }

    private void OnReconnectStateChanged(InputDevice device, InputEventPtr eventPtr)
    {
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())) return;
      foreach (var pair in new List<KeyValuePair<InputControl, Fence>>(fences))
      {
        if (!pair.Value.Lost || !ReferenceEquals(pair.Key.device, device) ||
            !(pair.Key is ButtonControl button) || !button.ReadValueFromEvent(eventPtr, out var value) ||
            value > 0 || button.isPressed) continue;
        Retire(pair.Key, pair.Value);
      }
    }

    private void Retire(InputControl control, Fence fence)
    {
      if (!fences.Remove(control)) return;
      if (!fence.Lost && control.device.added) InputState.RemoveChangeMonitor(control, this, fence.Index);
      bool anyLost = false;
      foreach (var item in fences.Values) if (item.Lost) { anyLost = true; break; }
      if (!anyLost && watchingReconnect) { InputState.onChange -= OnReconnectStateChanged; watchingReconnect = false; }
      if (fences.Count == 0 && watchingDevices) { InputSystem.onDeviceChange -= OnDeviceChange; watchingDevices = false; }
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      if (watchingDevices) InputSystem.onDeviceChange -= OnDeviceChange;
      if (watchingReconnect) InputState.onChange -= OnReconnectStateChanged;
      foreach (var pair in fences)
        if (!pair.Value.Lost && pair.Key.device.added) InputState.RemoveChangeMonitor(pair.Key, this, pair.Value.Index);
      fences.Clear(); resolvers.Clear();
    }

    private sealed class Registration : IDisposable
    {
      private Action release;
      public Registration(Action release) => this.release = release;
      public void Dispose() { var current = release; release = null; current?.Invoke(); }
    }
  }
}
