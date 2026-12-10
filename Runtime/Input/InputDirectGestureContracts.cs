using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Identifies one pointer contact within its EventSystem and input device.</summary>
  public readonly struct InputDirectContact
  {
    public InputDirectContact(EventSystem eventSystem, InputDevice device, int pointerId, int touchId,
      PointerEventData.InputButton button)
    { EventSystem = eventSystem; Device = device; PointerId = pointerId; TouchId = touchId; Button = button; }
    public EventSystem EventSystem { get; }
    public InputDevice Device { get; }
    public int PointerId { get; }
    public int TouchId { get; }
    public PointerEventData.InputButton Button { get; }

    internal ButtonControl ResolveButton(out TouchControl touch)
    {
      touch = null;
      if (Device is Mouse mouse)
      {
        if (Button == PointerEventData.InputButton.Left) return mouse.leftButton;
        if (Button == PointerEventData.InputButton.Right) return mouse.rightButton;
        return mouse.middleButton;
      }
      if (Device is Touchscreen screen && TouchId != 0)
        foreach (var slot in screen.touches)
          if (slot.touchId.ReadValue() == TouchId) { touch = slot; return slot.press; }
      return null;
    }
  }

  /// <summary>Scoped direct activation; cancellation is not a successful release.</summary>
  public interface IInputDirectGesture : IDisposable
  {
    UniTask<InputInvocationResult> ConfirmClickAsync(CancellationToken cancellation = default);
    void Cancel(InputActivationCancellationReason reason);
  }

  public interface IInputDirectGestureSource
  {
    bool TryBegin(IInputContextLease owner, InputCommandId command, InputCommandOrigin origin,
      InputDirectContact contact, out IInputDirectGesture gesture);
  }

  internal interface IInputDirectGestureLifetime
  {
    event Action Closed;
    void ObserveRelease(double time);
  }

  /// <summary>Begins direct contacts against the same authority used by contextual commands.</summary>
  public sealed class InputDirectGestureRouter : IInputDirectGestureSource
  {
    private readonly ContextualInputCoordinator coordinator;
    public InputDirectGestureRouter(IContextualInputCoordinator coordinator)
      => this.coordinator = coordinator as ContextualInputCoordinator ?? throw new ArgumentException("Direct gestures require the shared coordinator.", nameof(coordinator));
    public bool TryBegin(IInputContextLease owner, InputCommandId command, InputCommandOrigin origin,
      InputDirectContact contact, out IInputDirectGesture gesture)
    {
      gesture = null;
      if ((origin != InputCommandOrigin.Pointer && origin != InputCommandOrigin.Touch) ||
          contact.EventSystem == null || !ReferenceEquals(EventSystem.current, contact.EventSystem) ||
          contact.Device == null || !contact.Device.added ||
          (origin == InputCommandOrigin.Touch && !(contact.Device is Touchscreen)) ||
          (origin == InputCommandOrigin.Pointer && !(contact.Device is Pointer)) ||
          !coordinator.TryBeginDirect(owner, command, out var authority, out var holdAuthority, out var activation))
        return false;
      var current = new DirectGesture(coordinator, authority, holdAuthority, activation, origin, contact);
      if (!current.Begin()) return false;
      gesture = current; return true;
    }

    private sealed class DirectGesture : IInputDirectGesture, IInputDirectGestureLifetime, IInputStateChangeMonitor
    {
      private readonly ContextualInputCoordinator owner;
      private readonly object authority, holdAuthority;
      private readonly InputCommandOrigin origin;
      private readonly InputDirectContact contact;
      private readonly InputActivationDefinition activation;
      private readonly IInputGestureScheduler scheduler;
      private readonly ButtonControl button;
      private readonly TouchControl touch;
      private readonly CancellationTokenSource gestureLifetime = new CancellationTokenSource();
      private readonly double started, deadline;
      private IDisposable changed, holdTimer, progressTimer;
      private CancellationTokenRegistration lifetime;
      private double? releasedAt;
      private bool closed, confirmed, invoked, inFlight, monitoring, cancelling;
      public event Action Closed;

      public DirectGesture(ContextualInputCoordinator owner, object authority, object holdAuthority,
        InputActivationDefinition activation, InputCommandOrigin origin, InputDirectContact contact)
      {
        this.owner = owner;
        this.authority = authority;
        this.holdAuthority = holdAuthority;
        this.activation = activation;
        this.origin = origin;
        this.contact = contact;
        scheduler = owner.DirectScheduler;
        button = contact.ResolveButton(out touch);
        started = Now;
        deadline = activation is InputTimedHoldActivation timedHold ? started + timedHold.HoldSeconds : 0;
      }

      private double Now => scheduler?.Now ?? InputState.currentTime;

      public bool Begin()
      {
        InputSystem.onDeviceChange += OnDeviceChange;
        Application.focusChanged += OnFocusChange;
        changed = owner.NativeFocusClaimsChanged.Subscribe(_ => Reconcile());
        lifetime = owner.DirectLifetime(authority).Register(() => Cancel(InputActivationCancellationReason.OwnerRetired));
        if (closed) { lifetime.Dispose(); return false; }
        Publish(InputActivationPhase.Pressed, activation is InputTimedHoldActivation ? 0f : (float?)null);
        Reconcile();
        if (closed) return false;
        if (activation is InputPressActivation)
          InvokeAsync(authority, default).Forget();
        else if (activation is InputTimedHoldActivation timedHold)
        {
          if (scheduler == null)
          {
            if (!IsPhysicalContactHeld())
            {
              Cancel(InputActivationCancellationReason.ExplicitCancel);
              return false;
            }
            InputState.AddChangeMonitor(button, this, 0);
            monitoring = true;
          }
          Schedule(deadline, false);
          ScheduleProgress(timedHold, started);
        }
        return !closed;
      }

      private void Schedule(double at, bool progress)
      {
        if (scheduler != null)
        {
          var timer = scheduler.Schedule(at, () =>
            owner.DispatchDirectDeadline(() => { if (progress) OnProgress(); else OnHold(); }));
          if (progress) progressTimer = timer;
          else holdTimer = timer;
        }
        else InputState.AddChangeMonitorTimeout(button, this, at, 0, progress ? 1 : 0);
      }

      private void ScheduleProgress(InputTimedHoldActivation policy, double time)
      {
        double at = time + policy.ProgressIntervalSeconds;
        if (!closed && !releasedAt.HasValue && !invoked && policy.ProgressIntervalSeconds > 0 && at < deadline)
          Schedule(at, true);
      }

      private bool IsPhysicalContactHeld()
        => button != null && button.isPressed && (touch == null || touch.touchId.ReadValue() == contact.TouchId);

      private bool CanAdvanceHold()
      {
        Reconcile();
        return !closed && !releasedAt.HasValue && !invoked && (scheduler != null || IsPhysicalContactHeld());
      }

      private void OnProgress()
      {
        progressTimer = null;
        if (!CanAdvanceHold() || !owner.DirectIsCurrent(holdAuthority ?? authority) ||
            Now >= deadline || !(activation is InputTimedHoldActivation policy)) return;
        Publish(InputActivationPhase.Holding, (float)Math.Max(0, (Now - started) / policy.HoldSeconds));
        ScheduleProgress(policy, Now);
      }

      private void OnHold()
      {
        holdTimer = null;
        var command = holdAuthority ?? authority;
        if (!CanAdvanceHold() || !owner.DirectIsCurrent(command)) return;
        StopTimers();
        InvokeAsync(command, default).Forget();
      }

      // A state release stops the timer immediately. A click is still required to commit a tap.
      public void ObserveRelease(double time)
      {
        if (closed || releasedAt.HasValue) return;
        releasedAt = Math.Max(started, time);
        StopTimers();
        // A qualified release can arrive in the same input update as the deadline.
        if (!invoked && activation is InputHoldActivation && releasedAt.Value >= deadline &&
            owner.DirectIsCurrent(authority))
          InvokeAsync(authority, default).Forget();
      }

      void IInputStateChangeMonitor.NotifyControlStateChanged(InputControl control, double time,
        InputEventPtr eventPtr, long monitorIndex)
      {
        if (!closed && eventPtr.valid && !IsPhysicalContactHeld()) ObserveRelease(time);
      }

      void IInputStateChangeMonitor.NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex)
      {
        if (timerIndex == 0) OnHold();
        else OnProgress();
      }

      private void Reconcile()
      {
        if (closed) return;
        bool available = owner.DirectIsCurrent(authority) ||
          (holdAuthority != null && owner.DirectIsCurrent(holdAuthority));
        if (!available || contact.EventSystem == null || !ReferenceEquals(EventSystem.current, contact.EventSystem))
          Cancel(InputActivationCancellationReason.OwnerRetired);
      }

      private void OnFocusChange(bool focused)
      {
        if (!focused) Cancel(InputActivationCancellationReason.FocusLost);
      }

      private void OnDeviceChange(InputDevice device, InputDeviceChange change)
      {
        if (ReferenceEquals(device, contact.Device) && (change == InputDeviceChange.Removed ||
            change == InputDeviceChange.Disconnected || change == InputDeviceChange.Disabled ||
            change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset))
          Cancel(InputActivationCancellationReason.DeviceLost);
      }

      public async UniTask<InputInvocationResult> ConfirmClickAsync(CancellationToken cancellation = default)
      {
        Reconcile();
        if (closed || confirmed) return InputInvocationResult.Cancelled;
        if (cancellation.IsCancellationRequested)
        {
          Cancel(InputActivationCancellationReason.ExplicitCancel);
          return InputInvocationResult.Cancelled;
        }
        ObserveRelease(Now);
        confirmed = true;
        if (invoked)
        {
          if (!inFlight) Retire();
          return InputInvocationResult.Cancelled;
        }
        if (activation is InputHoldActivation || !owner.DirectIsCurrent(authority) ||
            (activation is InputTapHoldActivation policy && releasedAt.Value - started > policy.TapLimitSeconds))
        {
          Publish(InputActivationPhase.Released);
          Retire();
          return InputInvocationResult.Unavailable;
        }
        return await InvokeAsync(authority, cancellation);
      }

      private async UniTask<InputInvocationResult> InvokeAsync(object command, CancellationToken cancellation)
      {
        invoked = true;
        inFlight = true;
        try
        {
          Publish(InputActivationPhase.Completed, 1f);
          if (closed) return InputInvocationResult.Cancelled;
          return await owner.InvokeDirectAsync(command, origin, cancellation, gestureLifetime.Token);
        }
        finally
        {
          inFlight = false;
          if (closed && !cancelling) gestureLifetime.Dispose();
          else if (confirmed) Retire();
        }
      }

      public void Cancel(InputActivationCancellationReason reason)
      {
        if (closed) return;
        // Retire first so cancellation or state observers cannot reenter the gesture.
        Retire(false);
        cancelling = true;
        try { gestureLifetime.Cancel(); }
        catch (AggregateException exception) { Debug.LogException(exception); }
        finally
        {
          cancelling = false;
          if (!inFlight) gestureLifetime.Dispose();
        }
        Publish(InputActivationPhase.Cancelled, null, reason);
      }

      private void Publish(InputActivationPhase phase, float? progress = null,
        InputActivationCancellationReason? reason = null)
        => owner.PublishDirectState(authority, holdAuthority, new ResolvedActivationState(
          phase, started, deadline, progress, reason));

      private void StopTimers()
      {
        holdTimer?.Dispose();
        holdTimer = null;
        progressTimer?.Dispose();
        progressTimer = null;
        if (!monitoring) return;
        monitoring = false;
        InputState.RemoveChangeMonitorTimeout(this, 0, 0);
        InputState.RemoveChangeMonitorTimeout(this, 0, 1);
        InputState.RemoveChangeMonitor(button, this, 0);
      }

      private void Retire(bool disposeToken = true)
      {
        if (closed) return;
        closed = true;
        StopTimers();
        InputSystem.onDeviceChange -= OnDeviceChange;
        Application.focusChanged -= OnFocusChange;
        changed?.Dispose();
        lifetime.Dispose();
        owner.RetireDirect(authority);
        if (holdAuthority != null) owner.RetireDirect(holdAuthority);
        if (disposeToken) gestureLifetime.Dispose();
        var listener = Closed;
        Closed = null;
        listener?.Invoke();
      }

      public void Dispose()
      {
        if (!confirmed) Cancel(InputActivationCancellationReason.ExplicitCancel);
      }
    }
  }

  /// <summary>Native click adapter; an input-state release and native click are both required.</summary>
  public sealed class InputDirectGestureAdapter : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, ICancelHandler
  {
    private IInputDirectGestureSource source;
    private IInputContextLease owner;
    private InputCommandId command;
    private Selectable buttonTarget;
    private Func<InputControl, bool> handledByShortcut;
    private IInputDirectGesture gesture;
    private InputDirectContact contact;
    private ButtonControl button;
    private TouchControl touch;
    private bool actualRelease, nativeUp, nativeConfirmed;
    public void Configure(IInputDirectGestureSource source, IInputContextLease owner, InputCommandId command)
    {
      Cancel(InputActivationCancellationReason.ContextReplaced);
      this.source = source ?? throw new ArgumentNullException(nameof(source));
      this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
      this.command = command;
      buttonTarget = null;
      handledByShortcut = null;
    }
    internal void ConfigureButton(IInputDirectGestureSource source, IInputContextLease owner,
      InputCommandId command, Selectable target, Func<InputControl, bool> handledByShortcut)
    {
      Configure(source, owner, command);
      buttonTarget = target;
      this.handledByShortcut = handledByShortcut;
    }
    internal void ClearBinding()
    {
      Cancel(InputActivationCancellationReason.ContextReplaced);
      source = null;
      owner = null;
      buttonTarget = null;
      handledByShortcut = null;
    }
    public void OnPointerDown(PointerEventData eventData)
    {
      if (buttonTarget != null && (eventData.button != PointerEventData.InputButton.Left ||
          !buttonTarget.IsActive() || !buttonTarget.IsInteractable())) return;
      Cancel(InputActivationCancellationReason.ContextReplaced);
      if (!(eventData is ExtendedPointerEventData extended) || source == null || owner == null || extended.device == null) return;
      contact = new InputDirectContact(EventSystem.current, extended.device, extended.pointerId, extended.touchId, extended.button);
      var origin = extended.device is Touchscreen ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer;
      button = contact.ResolveButton(out touch);
      if (button == null || !button.isPressed || handledByShortcut?.Invoke(button) == true ||
          !source.TryBegin(owner, command, origin, contact, out gesture))
      { gesture = null; button = null; touch = null; return; }
      actualRelease = false; nativeUp = false; nativeConfirmed = false;
      if (gesture is IInputDirectGestureLifetime lifetime) lifetime.Closed += OnGestureClosed;
      InputSystem.onEvent += OnInputEvent;
    }
    private void OnGestureClosed()
    {
      InputSystem.onEvent -= OnInputEvent;
      gesture = null; button = null; touch = null;
    }
    private void OnInputEvent(InputEventPtr evt, InputDevice device)
    {
      if (gesture == null || !ReferenceEquals(device, contact.Device) || !evt.valid ||
          (!evt.IsA<StateEvent>() && !evt.IsA<DeltaStateEvent>())) return;
      if (touch != null)
      {
        // A TouchState event is readable through primaryTouch even when it
        // targets another slot. Compare its ID before accepting end or cancel.
        if (!ReadContactPhase(touch, evt, out var phase) &&
            !ReadContactPhase(((Touchscreen)device).primaryTouch, evt, out phase)) return;
        if (phase == UnityEngine.InputSystem.TouchPhase.Canceled)
        {
          Cancel(InputActivationCancellationReason.ExplicitCancel);
          return;
        }
        if (phase == UnityEngine.InputSystem.TouchPhase.Ended) ObserveRelease(evt.time);
      }
      else if (button.ReadValueFromEvent(evt, out var value) && value <= 0) ObserveRelease(evt.time);
    }

    private bool ReadContactPhase(TouchControl control, InputEventPtr evt, out UnityEngine.InputSystem.TouchPhase phase)
    {
      phase = default;
      return control.touchId.ReadValueFromEvent(evt, out var id) && id == contact.TouchId &&
             control.phase.ReadValueFromEvent(evt, out phase);
    }

    private void ObserveRelease(double time)
    {
      if (actualRelease) return;
      actualRelease = true;
      if (gesture is IInputDirectGestureLifetime lifetime) lifetime.ObserveRelease(time);
    }
    private bool Matches(PointerEventData data) => data is ExtendedPointerEventData e &&
      ReferenceEquals(e.device, contact.Device) && e.pointerId == contact.PointerId && e.touchId == contact.TouchId && e.button == contact.Button;
    public void OnPointerUp(PointerEventData eventData)
    {
      if (gesture == null || !Matches(eventData)) return;
      nativeUp = true;
      CancelUnconfirmed(gesture).Forget();
    }
    private async UniTaskVoid CancelUnconfirmed(IInputDirectGesture expected)
    {
      await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
      if (ReferenceEquals(gesture, expected) && !nativeConfirmed)
        Cancel(InputActivationCancellationReason.ExplicitCancel);
    }
    public void OnPointerClick(PointerEventData eventData)
    {
      if (gesture == null || nativeConfirmed || !Matches(eventData)) return;
      nativeConfirmed = true;
      if (!nativeUp || !actualRelease)
      {
        Cancel(InputActivationCancellationReason.Unknown);
        return;
      }
      Confirm(gesture).Forget();
    }
    private static async UniTaskVoid Confirm(IInputDirectGesture current)
    { try { await current.ConfirmClickAsync(); } catch (Exception exception) { Debug.LogException(exception); } finally { current.Dispose(); } }
    private void Cancel(InputActivationCancellationReason reason)
    {
      InputSystem.onEvent -= OnInputEvent;
      var current = gesture; gesture = null; button = null; touch = null;
      if (current == null) return;
      current.Cancel(reason); current.Dispose();
    }
    public void OnCancel(BaseEventData eventData) => Cancel(InputActivationCancellationReason.ExplicitCancel);
    private void OnDisable() => Cancel(InputActivationCancellationReason.SceneDestroyed);
    private void OnApplicationFocus(bool focused) { if (!focused) Cancel(InputActivationCancellationReason.FocusLost); }
  }

  /// <summary>Transfers one active opening gesture to a destination context without replaying its press.</summary>
  public sealed class InputGestureTransferCoordinator
  {
    private readonly ContextualInputCoordinator coordinator;
    public InputGestureTransferCoordinator(IContextualInputCoordinator coordinator)
      => this.coordinator = coordinator as ContextualInputCoordinator ?? throw new ArgumentException("Gesture transfer requires the shared coordinator.", nameof(coordinator));
    public bool TryTransfer(IInputContextLease openingOwner, InputGestureId gesture,
      IInputContextLease destinationOwner, InputCommandId releaseCommand, InputCommandId? cancellationCommand = null)
      => coordinator.TryTransferGesture(openingOwner, gesture, destinationOwner, releaseCommand, cancellationCommand);
  }
}
