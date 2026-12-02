using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [Test]
    public void AuthoredPressPublishesPressedAndCompletedForItsActualInvocation()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var activation = ScriptableObject.CreateInstance<InputPressActivation>();
      try
      {
        var target = new object();
        var role = new InputRoleId(Guid.NewGuid());
        int invoked = 0;
        var claim = new InputContextClaim(role, fixture.HighAction, GestureCommand(target, () => invoked++),
          new InputGestureId(Guid.NewGuid()), activation);
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claim));
        using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        var initial = set.Current.Single().ActivationState;
        var phases = new List<InputActivationPhase>();
        using var changes = set.Changed.Subscribe(values => phases.Add(values.Single().ActivationState.Phase));
        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action must receive the physical gesture.");
        Assert.That(invoked, Is.EqualTo(1), "The authored press must actually invoke the target once.");
        Assert.That(initial.Phase, Is.EqualTo(InputActivationPhase.Idle));
        Assert.That(phases, Does.Contain(InputActivationPhase.Pressed));
        Assert.That(phases, Does.Contain(InputActivationPhase.Completed));
        fixture.Release();
        Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Idle));
        Assert.That(invoked, Is.EqualTo(1));
      }
      finally { Object.DestroyImmediate(activation); }
    }

    [TestCase(false, InputActivationCancellationReason.ActionDisabled)]
    [TestCase(true, InputActivationCancellationReason.DeviceLost)]
    public void HeldPressReportsTheActualCancellationReason(bool removeDevice, InputActivationCancellationReason reason)
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var activation = ScriptableObject.CreateInstance<InputPressActivation>();
      try
      {
        var target = new object();
        int invoked = 0, nativeCancelled = 0, removed = 0;
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), fixture.HighAction,
          GestureCommand(target, () => invoked++), new InputGestureId(Guid.NewGuid()), activation);
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claim));
        using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        var phases = new List<ResolvedActivationState>();
        using var changed = set.Changed.Subscribe(values => { if (values.Count != 0) phases.Add(values.Single().ActivationState); });
        void Cancelled(InputAction.CallbackContext _) => nativeCancelled++;
        Action<InputDevice, InputDeviceChange> deviceChanged = (device, change) =>
        {
          if (ReferenceEquals(device, fixture.TestKeyboard) &&
              (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)) removed++;
        };
        fixture.HighRuntime.canceled += Cancelled;
        InputSystem.onDeviceChange += deviceChanged;
        try
        {
          fixture.Press();
          Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action physically performed.");
          Assert.That(invoked, Is.EqualTo(1));
          Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Completed),
            "A completed press is held before the interruption.");
          if (removeDevice) InputSystem.RemoveDevice(fixture.TestKeyboard);
          else fixture.HighRuntime.Disable();
          if (removeDevice)
          {
            Assert.That(fixture.TestKeyboard.added, Is.False);
            Assert.That(removed, Is.EqualTo(1), "The exact virtual keyboard removal was observed.");
          }
          else Assert.That(fixture.HighRuntime.enabled, Is.False);
          Assert.That(nativeCancelled, Is.GreaterThan(0), "The real action cancellation occurred.");
          Assert.That(phases.Any(value => value.Phase == InputActivationPhase.Cancelled && value.Cancellation == reason),
            Is.True, "An interruption is not the physical neutral release of the pressed control.");
          Assert.That(invoked, Is.EqualTo(1));
        }
        finally
        {
          InputSystem.onDeviceChange -= deviceChanged;
          fixture.HighRuntime.canceled -= Cancelled;
        }
      }
      finally { Object.DestroyImmediate(activation); }
    }
    [Test]
    public void PressedStateObserverCanRetireOwnerBeforePressInvocation()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var activation = ScriptableObject.CreateInstance<InputPressActivation>();
      try
      {
        var target = new object();
        int invoked = 0;
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), fixture.HighAction,
          GestureCommand(target, () => invoked++), new InputGestureId(Guid.NewGuid()), activation);
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claim));
        using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        bool retired = false;
        using var changed = set.Changed.Subscribe(values =>
        {
          if (!retired && values.Any(value => value.ActivationState.Phase == InputActivationPhase.Pressed))
          { retired = true; lease.Dispose(); }
        });
        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
        Assert.That(retired, Is.True);
        Assert.That(invoked, Is.Zero, "A callback cannot invoke after its pressed-state observer retires ownership.");
      }
      finally { Object.DestroyImmediate(activation); }
    }

    [Test]
    public void HoldProgressUsesItsAuthoredCadenceAndStopsWhenOwnerRetires()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid(); var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var serialized = new SerializedObject(policy);
      var interval = serialized.FindProperty("progressIntervalSeconds");
      Assert.That(interval, Is.Not.Null, "Progress cadence belongs to the authored activation policy.");
      interval.floatValue = 0.2f;
      serialized.ApplyModifiedPropertiesWithoutUndo();
      Assert.That(policy.ProgressIntervalSeconds, Is.EqualTo(0.2f).Within(0.0001f));
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      bool retired = false;
      using var changed = set.Changed.Subscribe(values =>
      {
        if (!retired && values.Any(value => value.Role.HasValue && value.Role.Value.Equals(new InputRoleId(hold)) &&
            value.ActivationState.Phase == InputActivationPhase.Holding))
        { retired = true; lease.Dispose(); }
      });
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      scheduler.AdvanceBy(0.19);
      Assert.That(retired, Is.False, "No intermediate update is due before the authored interval.");
      scheduler.AdvanceBy(0.02);
      Assert.That(retired, Is.True, "The authored progress callback was published.");
      Assert.That(scheduler.PendingCount, Is.Zero, "Reentrant retirement cancels both deadline and progress timers.");
      scheduler.AdvanceBy(1);
      Assert.That(calls, Is.Empty);
    }
    [TestCase(false)]
    [TestCase(true)]
    public void UnavailableHoldDoesNotPublishProgressOrComplete(bool disableWhileHeld)
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid(); var hold = Guid.NewGuid();
      var target = new object();
      var calls = new List<string>();
      var tapId = NewCommand(); var holdId = NewCommand();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var gesture = new InputGestureId(Guid.NewGuid());
      var tapCommand = InputCommand.Create<object>(tapId, target, new InputCommandState(true, true),
        (_, __, ___) => { calls.Add("tap"); return UniTask.FromResult(InputInvocationResult.Invoked); });
      var holdCommand = InputCommand.Create<object>(holdId, target, new InputCommandState(true, disableWhileHeld),
        (_, __, ___) => { calls.Add("hold"); return UniTask.FromResult(InputInvocationResult.Invoked); });
      var claims = new[]
      {
        new InputContextClaim(new InputRoleId(tap), fixture.HighAction, tapCommand, gesture, policy),
        new InputContextClaim(new InputRoleId(hold), fixture.HighAction, holdCommand, gesture, policy)
      };
      var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claims));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var holdRole = new InputRoleId(hold);
      var states = new List<ResolvedInputCommand>();
      using var changed = set.Changed.Subscribe(values =>
        states.Add(values.Single(value => value.Role.HasValue && value.Role.Value.Equals(holdRole))));
      Assert.That(set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(holdRole)).Enabled,
        Is.EqualTo(disableWhileHeld), "The fixture must start with the intended actual availability.");
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action physically performed.");
      if (disableWhileHeld)
      {
        Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "An enabled hold started before becoming unavailable.");
        Assert.That(set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(holdRole)).ActivationState.Phase,
          Is.EqualTo(InputActivationPhase.Pressed));
        var updater = ((IInputContextStateUpdaterSource)lease).CaptureStateUpdater();
        Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
          { [holdId] = new InputCommandState(true, false) }, out var error), Is.True, error);
        Assert.That(set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(holdRole)).Enabled, Is.False);
      }
      int afterUnavailable = states.Count;
      int pendingAtUnavailable = scheduler.PendingCount;
      scheduler.AdvanceBy(0.51);
      Assert.That(calls, Is.Empty, "An unavailable hold does not invoke or move to the tap role.");
      Assert.That(states.Skip(afterUnavailable).Any(value =>
        value.ActivationState.Phase == InputActivationPhase.Holding ||
        value.ActivationState.Phase == InputActivationPhase.Completed), Is.False,
        "The unavailable hold must not report progress or completion after becoming unavailable.");
      if (disableWhileHeld) Assert.That(pendingAtUnavailable, Is.Zero, "Availability loss immediately retires pending gesture timers.");
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(calls, Is.Empty);
    }
    [Test]
    public void HoldPublishesIntermediateProgressFromAnEventDrivenTimer()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid(); var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var role = new InputRoleId(hold);
      var observed = new List<ResolvedActivationState>();
      using var changed = set.Changed.Subscribe(values => observed.Add(values.Single(item =>
        item.Role.HasValue && item.Role.Value.Equals(role)).ActivationState));
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action must receive the hold gesture.");
      Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The hold must schedule an event-driven timer.");
      scheduler.AdvanceBy(0.26);
      Assert.That(calls, Is.Empty, "The gesture has not reached the authored hold deadline.");
      var middle = set.Current.Single(item => item.Role.HasValue && item.Role.Value.Equals(role)).ActivationState;
      Assert.That(middle.Phase, Is.EqualTo(InputActivationPhase.Holding));
      Assert.That(middle.Progress, Is.GreaterThan(0f).And.LessThan(1f));
      Assert.That(observed.Any(state => state.Phase == InputActivationPhase.Holding &&
        state.Progress > 0f && state.Progress < 1f), Is.True, "Intermediate progress must arrive through Changed.");
      scheduler.AdvanceBy(0.25);
      CollectionAssert.AreEqual(new[] { "hold" }, calls);
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(scheduler.PendingCount, Is.Zero);
    }

    [Test]
    public void CancellingHoldRetiresIntermediateProgressNotifications()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid(); var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var role = new InputRoleId(hold);
      var observed = new List<InputActivationPhase>();
      using var changed = set.Changed.Subscribe(values => observed.Add(values.Single(item =>
        item.Role.HasValue && item.Role.Value.Equals(role)).ActivationState.Phase));
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      scheduler.AdvanceBy(0.26);
      Assert.That(observed, Does.Contain(InputActivationPhase.Holding), "A progress event must occur before cancellation.");
      fixture.HighRuntime.Disable();
      Assert.That(observed, Does.Contain(InputActivationPhase.Cancelled));
      int afterCancel = observed.Count;
      Assert.That(scheduler.PendingCount, Is.Zero);
      scheduler.AdvanceBy(1);
      Assert.That(observed.Count, Is.EqualTo(afterCancel), "Retired progress must not publish later state.");
      Assert.That(calls, Is.Empty);
    }
  }
}
