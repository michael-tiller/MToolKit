using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ProcessedValueRepeatTests
  {
    [TestCase(false, InputActivationCancellationReason.ActionDisabled)]
    [TestCase(true, InputActivationCancellationReason.DeviceLost)]
    public void InterruptedRepeatReportsCancellationRatherThanPhysicalNeutral(bool removeDevice,
      InputActivationCancellationReason reason)
    {
      using var fixture = new Fixture();
      using var coordinator = new ContextualInputCoordinator(fixture.Source, new CurrentThreadDispatcher(), fixture.Scheduler);
      using var prompts = new InputPromptService(actionSource: fixture.Source, actions: fixture.Source.RuntimeActions);
      var policy = ScriptableObject.CreateInstance<InputRepeatActivation>();
      try
      {
        var role = new InputRoleId(Guid.NewGuid());
        var target = new Target();
        var calls = new List<Sample>();
        var claim = InputValueClaim.Create<Target, Vector2>(role, fixture.Stick,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (actual, value, cancellation) =>
          {
            calls.Add(new Sample(actual, value.Value, value.IsRepeat));
            return UniTask.FromResult(InputInvocationResult.Invoked);
          }, policy);
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        using var set = new ResolvedInputActionSet(coordinator, lease, prompts);
        var states = new List<ResolvedActivationState>();
        using var changed = set.Changed.Subscribe(values => { if (values.Count != 0) states.Add(values.Single().ActivationState); });
        var runtime = fixture.Source.ResolveRuntimeAction(fixture.Stick);
        var device = fixture.TestGamepad;
        int nativeCancelled = 0, removed = 0;
        void Cancelled(InputAction.CallbackContext _) => nativeCancelled++;
        Action<InputDevice, InputDeviceChange> deviceChanged = (candidate, change) =>
        {
          if (ReferenceEquals(candidate, device) &&
              (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)) removed++;
        };
        runtime.canceled += Cancelled;
        InputSystem.onDeviceChange += deviceChanged;
        try
        {
          fixture.StickEvent(new Vector2(0.8f, 0));
          Assert.That(fixture.StickCallbacks.Count, Is.EqualTo(1), "The real processed action performed.");
          Assert.That(calls.Count, Is.EqualTo(1));
          Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Holding));
          Assert.That(fixture.Scheduler.PendingCount, Is.GreaterThan(0));
          if (removeDevice) InputSystem.RemoveDevice(device); else runtime.Disable();
          if (removeDevice)
          {
            Assert.That(device.added, Is.False);
            Assert.That(removed, Is.EqualTo(1), "The exact virtual gamepad removal was observed.");
          }
          else Assert.That(runtime.enabled, Is.False);
          Assert.That(nativeCancelled, Is.GreaterThan(0), "The real value action canceled.");
          Assert.That(states.Any(value => value.Phase == InputActivationPhase.Cancelled && value.Cancellation == reason), Is.True,
            "Disabling or losing a device is not a physical stick return to neutral.");
          Assert.That(fixture.Scheduler.PendingCount, Is.Zero);
          fixture.Scheduler.Advance(2);
          Assert.That(calls.Count, Is.EqualTo(1));
        }
        finally
        {
          InputSystem.onDeviceChange -= deviceChanged;
          runtime.canceled -= Cancelled;
        }
      }
      finally { Object.DestroyImmediate(policy); }
    }
    [Test]
    public void HeldRepeatPublishesItsAuthoredPolicyDeadlineAndNeutralState()
    {
      using var fixture = new Fixture();
      using var coordinator = new ContextualInputCoordinator(fixture.Source, new CurrentThreadDispatcher(), fixture.Scheduler);
      using var prompts = new InputPromptService(actionSource: fixture.Source, actions: fixture.Source.RuntimeActions);
      var policy = ScriptableObject.CreateInstance<InputRepeatActivation>();
      try
      {
        var role = new InputRoleId(Guid.NewGuid());
        var target = new Target();
        var calls = new List<Sample>();
        var claim = InputValueClaim.Create<Target, Vector2>(role, fixture.Stick,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (actual, value, cancellation) =>
          {
            calls.Add(new Sample(actual, value.Value, value.IsRepeat));
            return UniTask.FromResult(InputInvocationResult.Invoked);
          }, policy);
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        using var set = new ResolvedInputActionSet(coordinator, lease, prompts);
        var initial = set.Current.Single();
        var phases = new List<InputActivationPhase>();
        using var changed = set.Changed.Subscribe(values => phases.Add(values.Single().ActivationState.Phase));
        fixture.StickEvent(new Vector2(0.8f, 0));
        Assert.That(fixture.StickCallbacks.Count, Is.EqualTo(1), "The actual processed runtime action must perform.");
        Assert.That(calls.Count, Is.EqualTo(1), "The held input must dispatch its initial value.");
        var held = set.Current.Single();
        Assert.That(initial.Activation, Is.SameAs(policy), "The command exposes its authored repeat policy.");
        Assert.That(initial.ActivationState.Phase, Is.EqualTo(InputActivationPhase.Idle));
        Assert.That(held.ActivationState.Phase, Is.EqualTo(InputActivationPhase.Holding));
        Assert.That(held.ActivationState.Deadline - held.ActivationState.StartedAt,
          Is.EqualTo(policy.InitialDelaySeconds).Within(0.0001));
        Assert.That(phases, Does.Contain(InputActivationPhase.Holding));
        fixture.Scheduler.Advance(0.51);
        Assert.That(calls.Count, Is.EqualTo(2), "The authored first repeat must actually run.");
        Assert.That(calls[1].Repeated, Is.True);
        var repeated = set.Current.Single().ActivationState;
        Assert.That(repeated.Phase, Is.EqualTo(InputActivationPhase.Holding));
        Assert.That(repeated.Deadline, Is.GreaterThan(held.ActivationState.Deadline));
        fixture.StickEvent(Vector2.zero);
        Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Idle));
        Assert.That(fixture.Scheduler.PendingCount, Is.Zero);
      }
      finally { Object.DestroyImmediate(policy); }
    }
  }
}
