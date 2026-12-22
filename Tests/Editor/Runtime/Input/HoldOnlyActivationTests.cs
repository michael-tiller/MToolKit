using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [Test]
    public void HoldOnlyDefaultPolicyCanBeAuthoredFromThePackage()
    {
      var policy = AssetDatabase.LoadAssetAtPath<InputHoldActivation>(
        "Packages/com.michael-tiller.mtoolkit/Runtime/Input/Profiles/HoldToConfirm.asset");
      Assert.That(policy, Is.Not.Null);
      Assert.That(policy.HoldSeconds, Is.EqualTo(0.5f));
      Assert.That(policy.ProgressIntervalSeconds, Is.GreaterThan(0f));
    }

    [Test]
    public async Task HoldOnlyShortcutRejectsTapAndInvokesOnceAtDeadline()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var owner = new object();
      int calls = 0;
      var command = GestureCommand(owner, () => calls++);
      var claim = new InputContextClaim(fixture.Role, fixture.HighAction, command,
        new InputGestureId(Guid.NewGuid()), CreateHoldOnly(assets));
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false, claim));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var observed = new List<ResolvedActivationState>();
      using var changed = set.Changed.Subscribe(values => observed.Add(values.Single().ActivationState));
      scheduler.SynchronizeAfterSetup();

      Assert.That(await set.TryInvokeAsync(set.Current.Single().Handle, InputCommandOrigin.KeyboardOrGamepad),
        Is.EqualTo(InputInvocationResult.Unavailable));
      fixture.PressAt(scheduler.Now);
      scheduler.AdvanceBy(0.2);
      Assert.That(calls, Is.Zero);
      Assert.That(observed.Any(state => state.Phase == InputActivationPhase.Holding &&
        state.Progress > 0f && state.Progress < 1f), Is.True);
      fixture.ReleaseAt(scheduler.Now);
      scheduler.AdvanceBy(1);
      Assert.That(calls, Is.Zero);
      Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Idle));

      fixture.PressAt(scheduler.Now);
      scheduler.AdvanceBy(0.49);
      Assert.That(calls, Is.Zero);
      scheduler.AdvanceBy(0.02);
      Assert.That(calls, Is.EqualTo(1));
      Assert.That(observed.Any(state => state.Phase == InputActivationPhase.Completed &&
        state.Progress == 1f), Is.True);
      scheduler.AdvanceBy(1);
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(calls, Is.EqualTo(1));
      Assert.That(scheduler.PendingCount, Is.Zero);

      // Input can observe release beyond the deadline before the scheduled callback runs.
      scheduler.AdvanceBy(0.1);
      fixture.PressAt(scheduler.Now);
      fixture.ReleaseAt(scheduler.Now + 0.51);
      Assert.That(calls, Is.EqualTo(2));
      scheduler.AdvanceBy(1);
      Assert.That(calls, Is.EqualTo(2));
      Assert.That(scheduler.PendingCount, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HoldOnlyDirectShortcutRequiresSustainedContact(bool touch)
    {
      RequireNoDirectPolicyInputOwner();
      var scheduler = new DirectPolicyScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      var previousEvents = EventSystem.current;
      var previousMouse = Mouse.current;
      var previousTouch = Touchscreen.current;
      var root = new GameObject("Hold-only direct gesture EventSystem");
      InputDevice device = null;
      IInputDirectGesture direct = null;
      Action unregister = null;
      try
      {
        var events = AddDirectPolicyEventSystem(root, out unregister);
        device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
        var owner = new object();
        int calls = 0;
        var command = GestureCommand(owner, () => calls++);
        var claim = new InputContextClaim(fixture.Role, fixture.HighAction, command,
          new InputGestureId(Guid.NewGuid()), CreateHoldOnly(assets));
        var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, true, claim));
        var router = new InputDirectGestureRouter(fixture.Router);
        var contact = new InputDirectContact(events, device, touch ? 1 : -1, touch ? 17 : 0,
          PointerEventData.InputButton.Left);
        var origin = touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer;

        scheduler.SynchronizeToInputClock();
        Assert.That(router.TryBegin(lease, command.Id, origin, contact, out direct), Is.True);
        scheduler.AdvanceBy(0.2);
        Assert.That(await direct.ConfirmClickAsync(), Is.EqualTo(InputInvocationResult.Unavailable));
        direct.Dispose();
        scheduler.AdvanceBy(1);
        Assert.That(calls, Is.Zero);

        Assert.That(router.TryBegin(lease, command.Id, origin, contact, out direct), Is.True);
        scheduler.AdvanceBy(0.51);
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(await direct.ConfirmClickAsync(), Is.EqualTo(InputInvocationResult.Cancelled));
        Assert.That(calls, Is.EqualTo(1));

        Assert.That(router.TryBegin(lease, command.Id, origin, contact, out direct), Is.True);
        direct.Cancel(InputActivationCancellationReason.FocusLost);
        scheduler.AdvanceBy(1);
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(scheduler.PendingCount, Is.Zero);
      }
      finally
      {
        direct?.Dispose();
        unregister?.Invoke();
        Object.DestroyImmediate(root);
        if (previousEvents != null) EventSystem.current = previousEvents;
        if (device != null && device.added) InputSystem.RemoveDevice(device);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        if (previousTouch != null && previousTouch.added) previousTouch.MakeCurrent();
      }
    }

    private static InputHoldActivation CreateHoldOnly(ActivationAssets assets)
      => assets.Own(ScriptableObject.CreateInstance<InputHoldActivation>());
  }
}
