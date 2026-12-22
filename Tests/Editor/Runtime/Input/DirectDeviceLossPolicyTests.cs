using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // EditMode-only public-router tests. They do not enter PlayMode or use PlayerPrefs.
  public sealed partial class ContextualInputCoordinatorTests
  {
    [TestCase(false)] [TestCase(true)]
    public void DirectHeldContactDeviceLossCancelsInsteadOfCompletingTapOrHold(bool touch)
    {
      RequireNoDirectPolicyInputOwner();
      var scheduler = new DirectPolicyScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      var previousEvents = EventSystem.current; var previousMouse = Mouse.current; var previousTouch = Touchscreen.current;
      GameObject root = null; InputDevice device = null; IInputDirectGesture active = null;
      Action unregister = null;
      try
      {
        root = new GameObject("direct loss endpoint");
        var events = AddDirectPolicyEventSystem(root, out unregister);
        device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
        var target = new object(); var tapRole = Guid.NewGuid(); var holdRole = Guid.NewGuid();
        var tapId = NewCommand(); var holdId = NewCommand(); var gestureId = new InputGestureId(Guid.NewGuid());
        var policy = assets.TapHold(tapRole, holdRole, 0.2f, 0.5f); var calls = new List<string>();
        var tapCommand = InputCommand.Create<object>(tapId, target, new InputCommandState(true, true),
          (_, __, ___) => { calls.Add("tap"); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var holdCommand = InputCommand.Create<object>(holdId, target, new InputCommandState(true, true),
          (_, __, ___) => { calls.Add("hold"); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claims = new[] { new InputContextClaim(new InputRoleId(tapRole), fixture.HighAction, tapCommand, gestureId, policy),
          new InputContextClaim(new InputRoleId(holdRole), fixture.HighAction, holdCommand, gestureId, policy) };
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, true, claims));
        var contact = new InputDirectContact(events, device, touch ? 1 : -1, touch ? 17 : 0, PointerEventData.InputButton.Left);
        scheduler.SynchronizeToInputClock();
        Assert.That(new InputDirectGestureRouter(fixture.Router).TryBegin(lease, tapId,
          touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer, contact, out active), Is.True);
        scheduler.SynchronizeToInputClock();
        Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The authored held contact must schedule its hold deadline.");
        InputSystem.RemoveDevice(device);
        Assert.That(device.added, Is.False, "The actual virtual device was removed.");
        scheduler.AdvanceBy(1);
        Assert.That(active.ConfirmClickAsync().GetAwaiter().GetResult(), Is.Not.EqualTo(InputInvocationResult.Invoked));
        Assert.That(calls, Is.Empty, "Device removal cannot become a release or a completed hold.");
        Assert.That(scheduler.PendingCount, Is.Zero);
      }
      finally
      {
        active?.Dispose(); unregister?.Invoke();
        if (root != null) Object.DestroyImmediate(root);
        if (previousEvents != null) EventSystem.current = previousEvents;
        if (device != null && device.added) InputSystem.RemoveDevice(device);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        if (previousTouch != null && previousTouch.added) previousTouch.MakeCurrent();
      }
    }
  }
}
