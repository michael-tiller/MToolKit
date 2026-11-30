// Behavior-first coverage; InputValueClaim is currently an inert typed scaffold.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ProcessedValueRepeatTests
  {
    [Test]
    public void ResolvedValueClaimRetainsAuthoredIdentityRepeatAndConflicts()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var repeat = ScriptableObject.CreateInstance<InputRepeatActivation>();
      try
      {
        var role = new InputRoleId(Guid.NewGuid());
        var gesture = new InputGestureId(Guid.NewGuid());
        var target = new Target();
        var events = new List<InputValueEvent<Vector2>>();
        var binding = new InputResolvedProfileBinding(gesture, role, f.Hybrid, repeat, default,
          new[] { new InputActionConflict(f.Stick) });
        var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(binding, new InputCommandId(Guid.NewGuid()),
          target, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Assert.That(typeof(InputContextClaim).GetProperty("Role", flags)?.GetValue(claim), Is.EqualTo(role));
        Assert.That(typeof(InputContextClaim).GetProperty("Gesture", flags)?.GetValue(claim), Is.EqualTo(gesture));
        Assert.That(typeof(InputContextClaim).GetProperty("Action", flags)?.GetValue(claim), Is.SameAs(f.Hybrid));
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        f.HybridEvent(new Vector2(0.8f, 0), false);
        Assert.That(events, Has.Count.EqualTo(1));
        f.Scheduler.Advance(0.51);
        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Repeated));
        Assert.That(f.Source.Ownership.Conflicts.IsConsumed(f.Source.ResolveRuntimeAction(f.Stick), f.TestGamepad.leftStick),
          Is.True, "The resolved conflict must be enforced by the existing ownership boundary.");
      }
      finally { Object.DestroyImmediate(repeat); }
    }

    [Test]
    public void ResolvedContinuousValueClaimDeliversChangesAndNeutralWithoutRepeating()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var continuous = ScriptableObject.CreateInstance<InputContinuousValueActivation>();
      try
      {
        var target = new Target(); var events = new List<InputValueEvent<Vector2>>();
        var role = new InputRoleId(Guid.NewGuid()); var gesture = new InputGestureId(Guid.NewGuid());
        var binding = new InputResolvedProfileBinding(gesture, role, f.Hybrid, continuous, default);
        var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(binding, new InputCommandId(Guid.NewGuid()),
          target, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Assert.That(typeof(InputContextClaim).GetProperty("Gesture", flags)?.GetValue(claim), Is.EqualTo(gesture));
        Assert.That(typeof(InputContextClaim).GetProperty("Activation", flags)?.GetValue(claim), Is.SameAs(continuous));
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        f.HybridEvent(new Vector2(0.8f, 0), false);
        f.Scheduler.Advance(2);
        Assert.That(events, Has.Count.EqualTo(1), "Continuous input must not inherit repeat timing.");
        f.HybridEvent(Vector2.zero, false);
        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Ended));
      }
      finally { Object.DestroyImmediate(continuous); }
    }

    [Test]
    public void ResolvedValueClaimRejectsIncompatibleActivation()
    {
      using var f = new Fixture();
      var press = ScriptableObject.CreateInstance<InputPressActivation>();
      try
      {
        var binding = new InputResolvedProfileBinding(new InputGestureId(Guid.NewGuid()), new InputRoleId(Guid.NewGuid()),
          f.Hybrid, press, default);
        var exception = Assert.Throws<ArgumentException>(() =>
          InputValueClaim.CreateWithLifecycle<Target, Vector2>(binding, new InputCommandId(Guid.NewGuid()),
            new Target(), new InputCommandState(true, true),
            (_, __, ___) => UniTask.FromResult(InputInvocationResult.Invoked)));
        Assert.That(exception.Message, Does.Contain("repeat").IgnoreCase);
      }
      finally { Object.DestroyImmediate(press); }
    }

    [Test]
    public void DefaultValueClaimsKeepTheirExistingNoTerminalCallbackContract()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var phases = new List<InputValuePhase>();
      var claim = InputValueClaim.Create<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { phases.Add(value.Phase); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(phases, Is.EqualTo(new[] { InputValuePhase.Started }));
    }

    [Test]
    public void OptedInValueClaimsReportTheirActualControlAndNeutralOnce()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.leftStick), Is.True);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events, Has.Count.EqualTo(2));
      Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Ended));
      Assert.That(events[1].Value, Is.EqualTo(Vector2.zero));
      Assert.That(IsFrom(events[1].Control, f.TestGamepad.leftStick), Is.True);
      f.HybridEvent(Vector2.zero, true);
      Assert.That(events, Has.Count.EqualTo(3));
      Assert.That(IsFrom(events[2].Control, f.TestGamepad.dpad), Is.True);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events, Has.Count.EqualTo(4));
      Assert.That(events[3].Phase, Is.EqualTo(InputValuePhase.Ended));
      Assert.That(IsFrom(events[3].Control, f.TestGamepad.dpad), Is.True);
    }

    [Test]
    public void OptedInValueClaimReportsDisableAsCancellationNotNeutral()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.Source.ResolveRuntimeAction(f.Hybrid).Disable();
      Assert.That(events, Has.Count.EqualTo(2));
      Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Cancelled));
      Assert.That(IsFrom(events[1].Control, f.TestGamepad.leftStick), Is.True);
    }

    [Test]
    public void LostDeviceCancelsOptedInValueWithoutAnEnd()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      var control = f.TestGamepad.leftStick;
      f.HybridEvent(new Vector2(0.8f, 0), false);
      InputSystem.RemoveDevice(f.TestGamepad);
      Assert.That(events, Has.Count.EqualTo(2));
      Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Cancelled));
      Assert.That(IsFrom(events[1].Control, control), Is.True);
    }

    [Test]
    public void RetiredLeaseDoesNotReceiveDelayedTerminalAfterInFlightValueCompletes()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return pending.Task; });
      var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      lease.Dispose();
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(events, Has.Count.EqualTo(1));
    }

    [Test]
    public void ReplacedGenerationCannotReceiveItsOldDelayedTerminal()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var context = new InputContextId(Guid.NewGuid()); var role = new InputRoleId(Guid.NewGuid());
      var oldEvents = new List<InputValueEvent<Vector2>>(); var newEvents = new List<InputValueEvent<Vector2>>();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(role, f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { oldEvents.Add(value); return pending.Task; });
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(role, f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { newEvents.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, context, 10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(lease.TryReplace(new InputContextSpec(target, context, 10, false, true, new[] { nextClaim }), out var error), Is.True, error);
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(oldEvents, Has.Count.EqualTo(1));
      Assert.That(newEvents, Is.Empty);
      f.HybridEvent(Vector2.zero, true);
      Assert.That(newEvents, Has.Count.EqualTo(1));
    }

    [Test]
    public void ValueSourceTakeoverReportsCurrentControlAndRetiresOldMonitor()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.7f, 0), false);
      f.HybridEvent(new Vector2(0.7f, 0), true);
      Assert.That(events.Exists(item => IsFrom(item.Control, f.TestGamepad.dpad)), Is.True,
        "A d-pad takeover must not be attributed to the initial stick control.");
      f.HybridEvent(new Vector2(0.7f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events[events.Count - 1].Phase, Is.EqualTo(InputValuePhase.Ended));
      Assert.That(IsFrom(events[events.Count - 1].Control, f.TestGamepad.leftStick), Is.True);
    }

    [Test]
    public void NewValueSuppressesAnOlderDelayedNeutral()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) =>
        {
          events.Add(value);
          return events.Count == 1 ? pending.Task : UniTask.FromResult(InputInvocationResult.Invoked);
        });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      f.HybridEvent(Vector2.zero, true);
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(events, Has.Count.EqualTo(2), "The old neutral must not clear the newer d-pad selection.");
      Assert.That(IsFrom(events[1].Control, f.TestGamepad.dpad), Is.True);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events, Has.Count.EqualTo(3));
      Assert.That(events[2].Phase, Is.EqualTo(InputValuePhase.Ended));
    }

    [Test]
    public void InFlightValueCoalescesToLatestControlWithoutLosingTakeover()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) =>
        {
          events.Add(value);
          return events.Count == 1 ? pending.Task : UniTask.FromResult(InputInvocationResult.Invoked);
        });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.7f, 0), false);
      f.HybridEvent(new Vector2(0.7f, 0), true);
      Assert.That(events, Has.Count.EqualTo(1));
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(events, Has.Count.EqualTo(2));
      Assert.That(IsFrom(events[1].Control, f.TestGamepad.dpad), Is.True);
    }

    [Test]
    public void ReboundRuntimeActionReportsTheActualReboundControl()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
      runtime.ApplyBindingOverride(0, "<Gamepad>/rightStick");
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.RightStickEvent(new Vector2(0.8f, 0));
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.rightStick), Is.True);
      Assert.That(f.Hybrid.bindings[0].overridePath, Is.Null, "The authored asset must not be rebound.");
    }

    [Test]
    public void RepeatAfterTakeoverUsesTheNewControlAndRestartsDelay()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var repeat = ScriptableObject.CreateInstance<InputRepeatActivation>();
      try
      {
        var target = new Target();
        var events = new List<InputValueEvent<Vector2>>();
        var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); },
          repeat: repeat);
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        f.HybridEvent(new Vector2(0.7f, 0), false);
        f.Scheduler.Advance(0.4);
        f.HybridEvent(new Vector2(0.7f, 0), true);
        int afterTakeover = events.Count;
        f.Scheduler.Advance(0.11);
        Assert.That(events.Count, Is.EqualTo(afterTakeover), "The old control's timer must retire.");
        f.Scheduler.Advance(0.4);
        Assert.That(events[events.Count - 1].Phase, Is.EqualTo(InputValuePhase.Repeated));
        Assert.That(IsFrom(events[events.Count - 1].Control, f.TestGamepad.dpad), Is.True);
      }
      finally { Object.DestroyImmediate(repeat); }
    }

    [Test]
    public void RemovingThePriorDeviceDoesNotCancelTheNewDeviceOwner()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var second = InputSystem.AddDevice<Gamepad>();
      try
      {
        f.Source.RuntimeActions.devices = new InputDevice[] { f.TestGamepad, second };
        var target = new Target();
        var events = new List<InputValueEvent<Vector2>>();
        var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        f.HybridEvent(new Vector2(0.6f, 0), false);
        InputSystem.QueueStateEvent(second, new GamepadState { leftStick = new Vector2(1, 0) }, f.Scheduler.Now);
        InputSystem.Update();
        Assert.That(IsFrom(events[events.Count - 1].Control, second.leftStick), Is.True);
        int beforeRemoval = events.Count;
        InputSystem.RemoveDevice(f.TestGamepad);
        Assert.That(events.Count, Is.EqualTo(beforeRemoval), "The prior device is no longer the value owner.");
        InputSystem.QueueStateEvent(second, new GamepadState(), f.Scheduler.Now);
        InputSystem.Update();
        Assert.That(events[events.Count - 1].Phase, Is.EqualTo(InputValuePhase.Ended));
        Assert.That(IsFrom(events[events.Count - 1].Control, second.leftStick), Is.True);
      }
      finally { if (second.added) InputSystem.RemoveDevice(second); }
    }

    [Test]
    public void NewGestureCancelsAnAlreadyStartedTerminalCallbackCooperatively()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var terminalCompleted = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken terminalToken = default;
      int staleEffects = 0;
      async UniTask<InputInvocationResult> Invoke(Target _, InputValueEvent<Vector2> value, CancellationToken token)
      {
        events.Add(value);
        if (value.Phase != InputValuePhase.Ended) return InputInvocationResult.Invoked;
        terminalToken = token;
        await terminalCompleted.Task;
        if (token.IsCancellationRequested) return InputInvocationResult.Cancelled;
        staleEffects++;
        return InputInvocationResult.Invoked;
      }
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true), Invoke);
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events[events.Count - 1].Phase, Is.EqualTo(InputValuePhase.Ended));
      Assert.That(terminalToken.CanBeCanceled, Is.True);
      f.HybridEvent(Vector2.zero, true);
      Assert.That(terminalToken.IsCancellationRequested, Is.True);
      terminalCompleted.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(staleEffects, Is.Zero);
      Assert.That(IsFrom(events[events.Count - 1].Control, f.TestGamepad.dpad), Is.True);
    }

    [Test]
    public void ModalTakeoverCancelsInFlightValueWithoutLateTerminal()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var events = new List<InputValueEvent<Vector2>>();
      var completed = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken invocation = default;
      var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, value, token) => { events.Add(value); invocation = token; return completed.Task; });
      using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { claim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      using var modal = coordinator.Register(new InputContextSpec(new Target(), new InputContextId(Guid.NewGuid()),
        20, true, true, Array.Empty<InputContextClaim>()));
      Assert.That(invocation.IsCancellationRequested, Is.True);
      f.HybridEvent(Vector2.zero, false);
      completed.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(events, Has.Count.EqualTo(1), "The covered owner must not receive a late terminal callback.");
    }

    [Test]
    public void ReentrantOwnerTakeoverCannotInstallAnOlderValueOverANewerGesture()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var firstPending = new UniTaskCompletionSource<InputInvocationResult>();
      var secondEvents = new List<InputValueEvent<Vector2>>();
      var execution = f.Source.ResolveRuntimeAction(f.Hybrid);
      bool canceled = false;
      execution.performed += context => TestContext.WriteLine($"perform: control={context.control} value={context.ReadValue<Vector2>()} physical={f.TestGamepad.leftStick.ReadValue()}");
      execution.canceled += context => TestContext.WriteLine($"cancel: control={context.control} physical={f.TestGamepad.leftStick.ReadValue()}");
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() =>
          {
            canceled = true;
            TestContext.WriteLine($"nested before: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()}");
            InputState.Change(f.TestGamepad.leftStick, new Vector2(0, 0.95f));
            TestContext.WriteLine($"nested after: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()}");
          });
          return firstPending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      // Different roles leave the first value alive until the higher-priority action wins an event.
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { secondEvents.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      TestContext.WriteLine($"outer after: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()} events={secondEvents.Count}");
      Assert.That(canceled, Is.True, "The old owner's cancellation callback must run during takeover.");
      Assert.That(secondEvents, Has.Count.EqualTo(1), "The nested newer event must win over the older outer event.");
      Assert.That(secondEvents[0].Value.y, Is.GreaterThan(0.5f));
      firstPending.TrySetResult(InputInvocationResult.Cancelled);
    }

    [Test]
    public void ReentrantControlTakeoverFailsClosedUntilNeutralAndFreshInput()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var execution = f.Source.ResolveRuntimeAction(f.Hybrid);
      bool canceled = false;
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() =>
          {
            canceled = true;
            InputState.Change(f.TestGamepad, new GamepadState { leftStick = new Vector2(0.8f, 0) }.WithButton(GamepadButton.DpadUp));
            TestContext.WriteLine($"nested: active={execution.activeControl} action={execution.ReadValue<Vector2>()} stick={f.TestGamepad.leftStick.ReadValue()} dpad={f.TestGamepad.dpad.ReadValue()}");
          });
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      Assert.That(canceled, Is.True);
      Assert.That(execution.enabled, Is.True, "The shared action must not be reset or disabled.");
      Assert.That(events, Is.Empty, "An ambiguous takeover must not dispatch the stale stick value or fabricate a d-pad value.");
      pending.TrySetResult(InputInvocationResult.Cancelled);
      f.HybridEvent(Vector2.zero, true);
      Assert.That(events, Is.Empty, "Releasing only the stick must not rearm while the d-pad remains held.");
      f.HybridEvent(Vector2.zero, false);
      Assert.That(events, Is.Empty, "Returning to neutral must not activate the new owner.");
      f.HybridEvent(Vector2.zero, true);
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(events[0].Value.x, Is.GreaterThan(0.5f));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.dpad), Is.True);
    }

    [TestCase(false, InputCommandOrigin.Pointer)]
    [TestCase(true, InputCommandOrigin.Touch)]
    public void TypedValueEventsPreservePointerOrTouchOrigin(bool touch, InputCommandOrigin expected)
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      InputDevice pointer = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
      try
      {
        f.Source.RuntimeActions.devices = new[] { f.TestGamepad, pointer };
        var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
        runtime.ApplyBindingOverride(0, touch ? "<Touchscreen>/primaryTouch/position" : "<Mouse>/position");
        var target = new Target(); var events = new List<InputValueEvent<Vector2>>();
        var claim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        if (touch) InputSystem.QueueStateEvent(pointer, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = new Vector2(100, 100) });
        else InputSystem.QueueStateEvent(pointer, new MouseState { position = new Vector2(100, 100) });
        InputSystem.Update();
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That(events[0].Origin, Is.EqualTo(expected));
        Assert.That(events[0].Control.device, Is.SameAs(pointer));
        InputSystem.DisableDevice(pointer);
        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[1].Phase, Is.EqualTo(InputValuePhase.Cancelled));
        Assert.That(events[1].Origin, Is.EqualTo(expected));
      }
      finally { if (pointer.added) InputSystem.RemoveDevice(pointer); }
    }

    [Test]
    public void PersistentPointerPositionsDoNotKeepAmbiguousFenceClosed()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var previousMouse = Mouse.current;
      var firstMouse = InputSystem.AddDevice<Mouse>();
      var secondMouse = InputSystem.AddDevice<Mouse>();
      try
      {
        f.Source.RuntimeActions.devices = new InputDevice[] { firstMouse, secondMouse };
        var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
        // One binding resolves both mice; duplicating this path makes Unity
        // perform twice for each movement before the coordinator sees it.
        runtime.ApplyBindingOverride(0, "<Mouse>/position");
        var first = new Target(); var second = new Target();
        var pending = new UniTaskCompletionSource<InputInvocationResult>();
        var events = new List<InputValueEvent<Vector2>>();
        var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
          (_, __, token) =>
          {
            token.Register(() => InputState.Change(secondMouse.position, new Vector2(200, 200)));
            return pending.Task;
          });
        using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { oldClaim }));
        InputSystem.QueueStateEvent(firstMouse, new MouseState { position = new Vector2(100, 100) });
        InputSystem.Update();
        var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
          20, false, true, new[] { nextClaim }));
        InputSystem.QueueStateEvent(firstMouse, new MouseState { position = new Vector2(110, 100) });
        InputSystem.Update();
        Assert.That(events, Is.Empty, "A competing nested pointer update must not deliver a stale source.");
        pending.TrySetResult(InputInvocationResult.Cancelled);
        InputSystem.QueueStateEvent(secondMouse, new MouseState { position = new Vector2(210, 200) });
        InputSystem.Update();
        Assert.That(events, Has.Count.EqualTo(1), "A fresh pointer move must rearm without returning positions to screen origin.");
        Assert.That(events[0].Control.device, Is.SameAs(secondMouse));
        Assert.That(events[0].Origin, Is.EqualTo(InputCommandOrigin.Pointer));
      }
      finally
      {
        if (firstMouse.added) InputSystem.RemoveDevice(firstMouse);
        if (secondMouse.added) InputSystem.RemoveDevice(secondMouse);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
      }
    }

    [Test]
    public void RebindingWhileAmbiguousFenceHeldRequiresNewSourceNeutral()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => InputState.Change(f.TestGamepad, new GamepadState {
            leftStick = new Vector2(0.8f, 0), rightStick = new Vector2(0, 0.9f) }.WithButton(GamepadButton.DpadUp)));
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      Assert.That(events, Is.Empty);
      pending.TrySetResult(InputInvocationResult.Cancelled);
      runtime.ApplyBindingOverride(1, "<Gamepad>/rightStick");
      f.RightStickEvent(new Vector2(0, 0.9f)); // old stick and old d-pad neutral; new binding remains held
      f.RightStickEvent(new Vector2(0, 0.95f));
      Assert.That(events, Is.Empty, "A newly rebound held source must not bypass the action fence.");
      f.RightStickEvent(Vector2.zero);
      f.RightStickEvent(new Vector2(0, 0.9f));
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.rightStick), Is.True);
    }

    [Test]
    public void DeviceAddedDuringAmbiguousFenceRequiresNewDeviceNeutral()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var secondPad = InputSystem.AddDevice<Gamepad>();
      try
      {
        var first = new Target(); var second = new Target();
        var pending = new UniTaskCompletionSource<InputInvocationResult>();
        var events = new List<InputValueEvent<Vector2>>();
        var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
          (_, __, token) =>
          {
            token.Register(() => InputState.Change(f.TestGamepad, new GamepadState {
              leftStick = new Vector2(0.8f, 0) }.WithButton(GamepadButton.DpadUp)));
            return pending.Task;
          });
        using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { oldClaim }));
        f.HybridEvent(new Vector2(0.5f, 0), false);
        var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
          (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
          20, false, true, new[] { nextClaim }));
        f.HybridEvent(new Vector2(0.8f, 0), false);
        Assert.That(events, Is.Empty);
        pending.TrySetResult(InputInvocationResult.Cancelled);
        InputSystem.QueueStateEvent(secondPad, new GamepadState { leftStick = new Vector2(0, 0.9f) });
        InputSystem.Update();
        f.Source.RuntimeActions.devices = new InputDevice[] { f.TestGamepad, secondPad };
        InputSystem.RemoveDevice(f.TestGamepad);
        InputSystem.Update();
        InputSystem.QueueStateEvent(secondPad, new GamepadState { leftStick = new Vector2(0, 0.95f) });
        InputSystem.Update();
        Assert.That(events, Is.Empty, "A new held device must not bypass the action fence.");
        InputSystem.QueueStateEvent(secondPad, new GamepadState()); InputSystem.Update();
        InputSystem.QueueStateEvent(secondPad, new GamepadState { leftStick = new Vector2(0, 0.9f) }); InputSystem.Update();
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That(IsFrom(events[0].Control, secondPad.leftStick), Is.True);
      }
      finally { if (secondPad.added) InputSystem.RemoveDevice(secondPad); }
    }

    [Test]
    public void ReentrantCompetingControlsAlreadyNeutralRearmWithoutAnotherRelease()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
      runtime.ApplyBindingOverride(1, "<Gamepad>/rightStick");
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => InputState.Change(f.TestGamepad, new GamepadState()));
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      InputSystem.QueueStateEvent(f.TestGamepad, new GamepadState { leftStick = new Vector2(0.5f, 0), rightStick = new Vector2(0.2f, 0) });
      InputSystem.Update();
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      InputSystem.QueueStateEvent(f.TestGamepad, new GamepadState { leftStick = new Vector2(0.8f, 0), rightStick = new Vector2(0.2f, 0) });
      InputSystem.Update();
      Assert.That(events, Is.Empty, "The ambiguous outer value must not be dispatched.");
      Assert.That(f.TestGamepad.leftStick.IsActuated(), Is.False);
      Assert.That(f.TestGamepad.rightStick.IsActuated(), Is.False);
      pending.TrySetResult(InputInvocationResult.Cancelled);
      f.RightStickEvent(new Vector2(0, 0.9f));
      Assert.That(events, Has.Count.EqualTo(1), "Both controls were already neutral at the end of takeover; a fresh press must rearm.");
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.rightStick), Is.True);
    }

    [Test]
    public void ReentrantTakeoverRearmsReboundProcessedControlAfterNeutral()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var execution = f.Source.ResolveRuntimeAction(f.Hybrid);
      execution.ApplyBindingOverride(1, new InputBinding {
        overridePath = "<Gamepad>/rightStick", overrideProcessors = "scaleVector2(x=0.5,y=0.5)" });
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => InputState.Change(f.TestGamepad, new GamepadState {
            leftStick = new Vector2(0.8f, 0), rightStick = new Vector2(0, 0.95f) }));
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      Assert.That(events, Is.Empty);
      Assert.That(execution.enabled, Is.True);
      pending.TrySetResult(InputInvocationResult.Cancelled);
      f.RightStickEvent(Vector2.zero);
      Assert.That(events, Is.Empty);
      f.RightStickEvent(new Vector2(0, 0.9f));
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.rightStick), Is.True);
      Assert.That(events[0].Value.y, Is.EqualTo(execution.ReadValue<Vector2>().y).Within(0.0001f));
      Assert.That(events[0].Value.y, Is.GreaterThan(0.2f).And.LessThan(0.6f));
    }

    [Test]
    public void ReentrantUnboundControlChangeDoesNotFenceTheAction()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var runtime = f.Source.ResolveRuntimeAction(f.Hybrid);
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => InputState.Change(f.TestGamepad.rightStick, new Vector2(0, 0.95f)));
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.leftStick), Is.True);
      Assert.That(events[0].Value.x, Is.EqualTo(runtime.ReadValue<Vector2>().x).Within(0.0001f));
      pending.TrySetResult(InputInvocationResult.Cancelled);
    }

    [Test]
    public void ReentrantLatestValueRetainsExecutionActionProcessors()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var events = new List<InputValueEvent<Vector2>>();
      var runtime = f.Source.ResolveRuntimeAction(f.Stick);
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Stick,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => InputState.Change(f.TestGamepad.leftStick, new Vector2(0, 0.95f)));
          return pending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.StickEvent(new Vector2(0.5f, 0));
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Stick,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { events.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(events, Has.Count.EqualTo(1));
      Assert.That(events[0].Value.y, Is.EqualTo(runtime.ReadValue<Vector2>().y).Within(0.0001f));
      Assert.That(events[0].Value.y, Is.GreaterThan(0.2f).And.LessThan(0.6f),
        "The re-read must retain the execution action's scale processor.");
      Assert.That(IsFrom(events[0].Control, f.TestGamepad.leftStick), Is.True);
      pending.TrySetResult(InputInvocationResult.Cancelled);
    }

    [Test]
    public void ReentrantNeutralDuringOwnerTakeoverCannotReviveAnOlderValue()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target();
      var firstPending = new UniTaskCompletionSource<InputInvocationResult>();
      var secondEvents = new List<InputValueEvent<Vector2>>();
      var execution = f.Source.ResolveRuntimeAction(f.Hybrid);
      bool canceled = false;
      execution.performed += context => TestContext.WriteLine($"perform: control={context.control} value={context.ReadValue<Vector2>()} physical={f.TestGamepad.leftStick.ReadValue()}");
      execution.canceled += context => TestContext.WriteLine($"cancel: control={context.control} physical={f.TestGamepad.leftStick.ReadValue()}");
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() =>
          {
            canceled = true;
            TestContext.WriteLine($"nested before: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()}");
            InputState.Change(f.TestGamepad.leftStick, Vector2.zero);
            TestContext.WriteLine($"nested after: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()}");
          });
          return firstPending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      f.HybridEvent(new Vector2(0.5f, 0), false);
      var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
        (_, value, __) => { secondEvents.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
        20, false, true, new[] { nextClaim }));
      f.HybridEvent(new Vector2(0.8f, 0), false);
      TestContext.WriteLine($"outer after: physical={f.TestGamepad.leftStick.ReadValue()} action={execution.ReadValue<Vector2>()} events={secondEvents.Count}");
      Assert.That(canceled, Is.True, "The old owner's cancellation callback must run during takeover.");
      Assert.That(secondEvents, Is.Empty, "A neutral event produced during cancellation supersedes the old perform.");
      firstPending.TrySetResult(InputInvocationResult.Cancelled);
      f.HybridEvent(new Vector2(0.9f, 0), false);
      Assert.That(secondEvents, Has.Count.EqualTo(1), "A fresh value after neutral rearms the new owner.");
    }

    [Test]
    public void ReentrantHigherPriorityOwnerPreventsThePreviouslySelectedOwnerFromInvoking()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var first = new Target(); var second = new Target(); var third = new Target();
      var firstPending = new UniTaskCompletionSource<InputInvocationResult>();
      var secondEvents = new List<InputValueEvent<Vector2>>();
      var thirdEvents = new List<InputValueEvent<Vector2>>();
      IInputContextLease thirdLease = null;
      var thirdClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), third, new InputCommandState(true, true),
        (_, value, __) => { thirdEvents.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
      var oldClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
        new InputCommandId(Guid.NewGuid()), first, new InputCommandState(true, true),
        (_, __, token) =>
        {
          token.Register(() => thirdLease = coordinator.Register(new InputContextSpec(third,
            new InputContextId(Guid.NewGuid()), 30, false, true, new[] { thirdClaim })));
          return firstPending.Task;
        });
      using var oldLease = coordinator.Register(new InputContextSpec(first, new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { oldClaim }));
      try
      {
        f.HybridEvent(new Vector2(0.5f, 0), false);
        var nextClaim = InputValueClaim.CreateWithLifecycle<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Hybrid,
          new InputCommandId(Guid.NewGuid()), second, new InputCommandState(true, true),
          (_, value, __) => { secondEvents.Add(value); return UniTask.FromResult(InputInvocationResult.Invoked); });
        using var nextLease = coordinator.Register(new InputContextSpec(second, new InputContextId(Guid.NewGuid()),
          20, false, true, new[] { nextClaim }));
        f.HybridEvent(new Vector2(0.8f, 0), false);
        Assert.That(thirdLease, Is.Not.Null);
        Assert.That(secondEvents, Is.Empty, "The previously selected owner lost arbitration during cancellation.");
        firstPending.TrySetResult(InputInvocationResult.Cancelled);
        f.HybridEvent(Vector2.zero, false);
        f.HybridEvent(new Vector2(0.9f, 0), false);
        Assert.That(thirdEvents, Has.Count.EqualTo(1));
      }
      finally { thirdLease?.Dispose(); }
    }

    private static bool IsFrom(InputControl control, InputControl root)
    {
      for (var current = control; current != null; current = current.parent)
        if (ReferenceEquals(current, root)) return true;
      return false;
    }

    [Test]
    public void ProcessedStickValueReachesTypedTarget()
    {
      using var f = new Fixture();
      var calls = new List<Sample>();
      var target = new Target();
      using var seam = ValueSeam.Create(f.Source, f.Scheduler);
      using var lease = seam.Register(f.Stick, target, calls, repeat: false);
      f.StickEvent(new Vector2(0.6f, 0.2f));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(1), "The real execution action must perform.");
      Assert.That(calls.Count, Is.EqualTo(1));
      Assert.That(calls[0].Target, Is.SameAs(target));
      Assert.That(calls[0].Value.x, Is.EqualTo(f.StickCallbacks[0].x).Within(0.0001f));
      Assert.That(calls[0].Value.y, Is.EqualTo(f.StickCallbacks[0].y).Within(0.0001f));
      Assert.That(calls[0].Value, Is.Not.EqualTo(new Vector2(0.6f, 0.2f)),
        "The action applies scaleVector2; a raw stick read is insufficient.");
    }

    [Test]
    public void CompositeValueReachesTypedTarget()
    {
      using var f = new Fixture();
      var calls = new List<Sample>();
      var target = new Target();
      using var seam = ValueSeam.Create(f.Source, f.Scheduler);
      using var compositeLease = seam.Register(f.Composite, target, calls, repeat: false);
      f.KeyboardEvent(Key.W, Key.D);
      Assert.That(f.CompositeCallbacks.Count, Is.GreaterThan(0), "The execution composite must perform.");
      Assert.That(calls.Count, Is.GreaterThan(0));
      Assert.That(calls[calls.Count - 1].Value.x, Is.EqualTo(f.CompositeCallbacks[f.CompositeCallbacks.Count - 1].x).Within(0.0001f));
      Assert.That(calls[calls.Count - 1].Value.y, Is.EqualTo(f.CompositeCallbacks[f.CompositeCallbacks.Count - 1].y).Within(0.0001f));
      Assert.That(calls[calls.Count - 1].Value.x, Is.GreaterThan(0));
      Assert.That(calls[calls.Count - 1].Value.y, Is.GreaterThan(0));
    }

    [Test]
    public void HeldValueRepeatsAtAuthoredDeadlinesAndStopsAtNeutral()
    {
      using var f = new Fixture();
      var calls = new List<Sample>();
      using var seam = ValueSeam.Create(f.Source, f.Scheduler);
      using var lease = seam.Register(f.Stick, new Target(), calls, repeat: true);
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(1));
      Assert.That(calls.Count, Is.EqualTo(1), "A held value starts with one initial dispatch.");
      Assert.That(calls[0].Repeated, Is.False);
      f.Scheduler.Advance(0.49);
      Assert.That(calls.Count, Is.EqualTo(1));
      f.Scheduler.Advance(0.02);
      Assert.That(calls.Count, Is.EqualTo(2));
      Assert.That(calls[1].Repeated, Is.True);
      Assert.That(calls[1].Value, Is.EqualTo(calls[0].Value));
      f.Scheduler.Advance(0.10);
      Assert.That(calls.Count, Is.EqualTo(3));
      f.StickEvent(Vector2.zero);
      int afterNeutral = calls.Count;
      f.Scheduler.Advance(2);
      Assert.That(calls.Count, Is.EqualTo(afterNeutral));
      Assert.That(f.Scheduler.PendingCount, Is.Zero);
    }

    [Test]
    public void DirectionChangeRestartsDelayAndUsesLatestProcessedValue()
    {
      using var f = new Fixture();
      var calls = new List<Sample>();
      using var seam = ValueSeam.Create(f.Source, f.Scheduler);
      using var lease = seam.Register(f.Stick, new Target(), calls, repeat: true);
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(1));
      f.Scheduler.Advance(0.4);
      f.StickEvent(new Vector2(0, 0.8f));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(2));
      Assert.That(calls.Count, Is.EqualTo(2), "A new direction gets an immediate event.");
      f.Scheduler.Advance(0.11);
      Assert.That(calls.Count, Is.EqualTo(2), "The old direction's deadline is retired.");
      f.Scheduler.Advance(0.4);
      Assert.That(calls.Count, Is.EqualTo(3));
      Assert.That(calls[2].Repeated, Is.True);
      Assert.That(calls[2].Value.y, Is.EqualTo(f.StickCallbacks[1].y).Within(0.0001f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisableOrLeaseDisposalCancelsPendingRepeatWithoutReleaseCommit(bool dispose)
    {
      using var f = new Fixture();
      var calls = new List<Sample>();
      using var seam = ValueSeam.Create(f.Source, f.Scheduler);
      var lease = seam.Register(f.Stick, new Target(), calls, repeat: true);
      try
      {
        f.StickEvent(new Vector2(0.8f, 0));
        Assert.That(f.StickCallbacks.Count, Is.EqualTo(1));
        Assert.That(calls.Count, Is.EqualTo(1));
        if (dispose) lease.Dispose(); else f.Source.ResolveRuntimeAction(f.Stick).Disable();
        f.Scheduler.Advance(2);
        Assert.That(calls.Count, Is.EqualTo(1));
        Assert.That(f.Scheduler.PendingCount, Is.Zero);
      }
      finally { lease.Dispose(); }
    }

    [Test]
    public void ReplacementWhileStickHeldRequiresNeutralBeforeNewOwnerCanReceiveValues()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var owner = new Target();
      var context = new InputContextId(Guid.NewGuid());
      var role = new InputRoleId(Guid.NewGuid());
      var oldValues = new List<Sample>();
      var newValues = new List<Sample>();
      InputContextClaim Claim(List<Sample> output) => InputValueClaim.Create<Target, Vector2>(role, f.Stick,
        new InputCommandId(Guid.NewGuid()), owner, new InputCommandState(true, true),
        (actual, value, cancellation) =>
        {
          output.Add(new Sample(actual, value.Value, value.IsRepeat));
          return UniTask.FromResult(InputInvocationResult.Invoked);
        });
      using var lease = coordinator.Register(new InputContextSpec(owner, context, 10, false, true, new[] { Claim(oldValues) }));
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(1), "The actual execution action must perform.");
      Assert.That(oldValues.Count, Is.EqualTo(1));
      Assert.That(lease.TryReplace(new InputContextSpec(owner, context, 10, false, true, new[] { Claim(newValues) }), out var error),
        Is.True, error);
      f.StickEvent(new Vector2(0.9f, 0));
      Assert.That(f.StickCallbacks.Count, Is.EqualTo(2), "The held stick must actually produce a changed action value.");
      Assert.That(newValues, Is.Empty, "A newly exposed owner cannot receive an already-held gesture.");
      f.StickEvent(Vector2.zero);
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(newValues.Count, Is.EqualTo(1), "Neutral followed by a fresh gesture rearms the new owner.");
    }

    [Test]
    public void ReplacingHeldValueOwnerDoesNotFenceAnUnrelatedKeyboardControl()
    {
      using var f = new Fixture();
      using var coordinator = new ContextualInputCoordinator(f.Source, new CurrentThreadDispatcher(), f.Scheduler);
      var target = new Target();
      var context = new InputContextId(Guid.NewGuid());
      var role = new InputRoleId(Guid.NewGuid());
      int keyboardValues = 0;
      InputContextClaim StickClaim() => InputValueClaim.Create<Target, Vector2>(role, f.Stick,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, __, ___) => UniTask.FromResult(InputInvocationResult.Invoked));
      var keyboard = InputValueClaim.Create<Target, Vector2>(new InputRoleId(Guid.NewGuid()), f.Composite,
        new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
        (_, __, ___) => { keyboardValues++; return UniTask.FromResult(InputInvocationResult.Invoked); });
      using var keyboardLease = coordinator.Register(new InputContextSpec(new Target(), new InputContextId(Guid.NewGuid()),
        10, false, true, new[] { keyboard }));
      using var stickLease = coordinator.Register(new InputContextSpec(target, context, 10, false, true, new[] { StickClaim() }));
      f.StickEvent(new Vector2(0.8f, 0));
      Assert.That(stickLease.TryReplace(new InputContextSpec(target, context, 10, false, true, new[] { StickClaim() }), out var error), Is.True, error);
      f.KeyboardEvent(Key.W);
      Assert.That(keyboardValues, Is.EqualTo(1), "Replacing a stick owner must not fence an unrelated keyboard action.");
    }

    private sealed class Target { }
    private readonly struct Sample
    {
      public Sample(Target target, Vector2 value, bool repeated) { Target = target; Value = value; Repeated = repeated; }
      public Target Target { get; }
      public Vector2 Value { get; }
      public bool Repeated { get; }
    }

    // Narrow adapter exercises the actual source and coordinator. Register uses
    // an authored 0.5 s delay and 0.1 s interval.
    private interface IValueSeam : IDisposable
    {
      IDisposable Register(InputAction authoredAction, Target target, List<Sample> samples, bool repeat);
    }
    private static class ValueSeam
    {
      public static IValueSeam Create(InputService source, ManualScheduler scheduler)
      {
        return new ValueSeamImplementation(source, scheduler);
      }
    }

    private sealed class ValueSeamImplementation : IValueSeam
    {
      private readonly ContextualInputCoordinator coordinator;
      private readonly List<InputRepeatActivation> definitions = new List<InputRepeatActivation>();
      public ValueSeamImplementation(InputService source, ManualScheduler scheduler)
        => coordinator = new ContextualInputCoordinator(source, new CurrentThreadDispatcher(), scheduler);
      public IDisposable Register(InputAction action, Target target, List<Sample> samples, bool repeat)
      {
        InputRepeatActivation policy = null;
        if (repeat)
        {
          policy = ScriptableObject.CreateInstance<InputRepeatActivation>();
          definitions.Add(policy);
          var serialized = new SerializedObject(policy);
          serialized.FindProperty("initialDelaySeconds").floatValue = 0.5f;
          serialized.FindProperty("repeatIntervalSeconds").floatValue = 0.1f;
          serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        var claim = InputValueClaim.Create<Target, Vector2>(new InputRoleId(Guid.NewGuid()), action,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (actual, value, cancellation) =>
          {
            samples.Add(new Sample(actual, value.Value, value.IsRepeat));
            return UniTask.FromResult(InputInvocationResult.Invoked);
          }, policy);
        return coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
      }
      public void Dispose()
      {
        coordinator.Dispose();
        foreach (var definition in definitions) if (definition != null) Object.DestroyImmediate(definition);
      }
    }
    private sealed class CurrentThreadDispatcher : IInputOwnerDispatcher
    {
      private readonly int thread = Thread.CurrentThread.ManagedThreadId;
      public bool IsAvailable => true;
      public bool IsOwnerThread => Thread.CurrentThread.ManagedThreadId == thread;
      public bool TryPost(Action action) => false;
    }

    private sealed class ManualScheduler : IInputGestureScheduler
    {
      private readonly List<Timer> timers = new List<Timer>();
      public double Now { get; private set; } = InputState.currentTime + 10;
      public int PendingCount => timers.Count;
      public IDisposable Schedule(double deadline, Action callback)
      {
        var timer = new Timer(this, deadline, callback);
        timers.Add(timer);
        return timer;
      }
      public void Advance(double seconds)
      {
        double end = Now + seconds;
        while (true)
        {
          Timer next = null;
          foreach (var timer in timers)
            if (timer.Deadline <= end && (next == null || timer.Deadline < next.Deadline)) next = timer;
          if (next == null) break;
          Now = next.Deadline;
          timers.Remove(next);
          next.Fire();
        }
        Now = end;
      }
      private sealed class Timer : IDisposable
      {
        private readonly ManualScheduler owner;
        private Action callback;
        public Timer(ManualScheduler owner, double deadline, Action callback)
        { this.owner = owner; Deadline = deadline; this.callback = callback; }
        public double Deadline { get; }
        public void Fire() { var current = callback; callback = null; current?.Invoke(); }
        public void Dispose() { callback = null; owner.timers.Remove(this); }
      }
    }

    private sealed class Fixture : IDisposable
    {
      private const string FeatureName = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode mode;
      private readonly InputSettings.BackgroundBehavior background;
      private readonly bool playerUpdates;
      private readonly Keyboard previousKeyboard;
      private readonly Gamepad previousGamepad;
      private Keyboard keyboard;
      private Gamepad gamepad;
      private InputActionAsset asset;
      public Gamepad TestGamepad => gamepad;
      public InputService Source { get; private set; }
      public InputAction Stick { get; private set; }
      public InputAction Composite { get; private set; }
      public InputAction Hybrid { get; private set; }
      public ManualScheduler Scheduler { get; private set; }
      public List<Vector2> StickCallbacks { get; } = new List<Vector2>();
      public List<Vector2> CompositeCallbacks { get; } = new List<Vector2>();
      public Fixture()
      {
        mode = settings.updateMode;
        background = settings.backgroundBehavior;
        previousKeyboard = Keyboard.current;
        previousGamepad = Gamepad.current;
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        playerUpdates = (bool)feature.Invoke(settings, new object[] { FeatureName });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Use an isolated test scene.");
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(FeatureName, true);
          keyboard = InputSystem.AddDevice<Keyboard>();
          gamepad = InputSystem.AddDevice<Gamepad>();
          asset = ScriptableObject.CreateInstance<InputActionAsset>();
          var map = asset.AddActionMap("UI");
          Stick = map.AddAction("Stick", InputActionType.Value, "<Gamepad>/leftStick", processors: "scaleVector2(x=0.5,y=0.5)", expectedControlLayout: "Vector2");
          Composite = map.AddAction("Composite", InputActionType.Value, expectedControlLayout: "Vector2");
          Composite.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
          Hybrid = map.AddAction("Hybrid", InputActionType.Value, expectedControlLayout: "Vector2");
          Hybrid.AddBinding("<Gamepad>/leftStick");
          Hybrid.AddBinding("<Gamepad>/dpad");
          Source = new InputService();
          Source.Initialize(asset);
          Source.RuntimeActions.devices = new InputDevice[] { keyboard, gamepad };
          Source.ResolveRuntimeAction(Stick).performed += ctx => StickCallbacks.Add(ctx.ReadValue<Vector2>());
          Source.ResolveRuntimeAction(Composite).performed += ctx => CompositeCallbacks.Add(ctx.ReadValue<Vector2>());
          Source.Enable();
          StickEvent(Vector2.zero);
          KeyboardEvent();
          Scheduler = new ManualScheduler(); // after setup, so test timestamps cannot predate fixture setup
        }
        catch { Dispose(); throw; }
      }
      public void StickEvent(Vector2 value)
      {
        var state = new GamepadState { leftStick = value };
        InputSystem.QueueStateEvent(gamepad, state, Scheduler == null ? -1 : Scheduler.Now);
        InputSystem.Update();
      }
      public void HybridEvent(Vector2 value, bool right)
      {
        var state = new GamepadState { leftStick = value };
        if (right) state = state.WithButton(GamepadButton.DpadRight);
        InputSystem.QueueStateEvent(gamepad, state, Scheduler == null ? -1 : Scheduler.Now);
        InputSystem.Update();
      }
      public void RightStickEvent(Vector2 value)
      {
        InputSystem.QueueStateEvent(gamepad, new GamepadState { rightStick = value }, Scheduler.Now);
        InputSystem.Update();
      }
      public void KeyboardEvent(params Key[] keys)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys), Scheduler == null ? -1 : Scheduler.Now);
        InputSystem.Update();
      }
      public void Dispose()
      {
        Source?.Dispose();
        if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
        if (previousGamepad != null && previousGamepad.added) previousGamepad.MakeCurrent();
        settings.SetInternalFeatureFlag(FeatureName, playerUpdates);
        settings.backgroundBehavior = background;
        settings.updateMode = mode;
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }
  }
}
