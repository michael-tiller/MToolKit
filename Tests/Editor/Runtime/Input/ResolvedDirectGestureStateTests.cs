using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [TestCase(false)]
    [TestCase(true)]
    public async Task DirectGesturePublishesOwnedPressAndCancellation(bool touch)
    {
      using var fixture = new Fixture();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var oldEvents = EventSystem.current;
      var oldMouse = Mouse.current;
      var oldTouch = Touchscreen.current;
      GameObject root = null;
      InputDevice device = null;
      IInputDirectGesture direct = null;
      try
      {
        root = new GameObject("Resolved direct gesture EventSystem");
        var events = root.AddComponent<EventSystem>();
        EventSystem.current = events;
        device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
        Assert.That(device.added, Is.True);
        Assert.That(EventSystem.current, Is.SameAs(events));
        Assert.That(fixture.HighRuntime.enabled, Is.True);
        var owner = new object();
        var role = new InputRoleId(Guid.NewGuid());
        var id = NewCommand();
        int calls = 0;
        InputCommandOrigin? lastOrigin = null;
        var command = InputCommand.Create<object>(id, owner, new InputCommandState(true, true),
          (target, origin, cancellation) => { calls++; lastOrigin = origin; return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claim = new InputContextClaim(role, fixture.HighAction, command,
          new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit());
        var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, true, claim));
        using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        var changes = new List<ResolvedActivationState>();
        using var changed = set.Changed.Subscribe(values => changes.Add(values.Single().ActivationState));
        var contact = new InputDirectContact(events, device, touch ? 1 : -1, touch ? 17 : 0, PointerEventData.InputButton.Left);
        var router = new InputDirectGestureRouter(fixture.Router);
        Assert.That(router.TryBegin(lease, id, touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer,
          contact, out direct), Is.True, "A real direct gesture must begin before state assertions; this seam is currently inert.");
        Assert.That(direct, Is.Not.Null);
        Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Pressed));
        Assert.That(calls, Is.Zero, "Press alone must not commit a release gesture.");
        direct.Cancel(InputActivationCancellationReason.ExplicitCancel);
        Assert.That(changes.Any(state => state.Phase == InputActivationPhase.Cancelled &&
          state.Cancellation == InputActivationCancellationReason.ExplicitCancel), Is.True);
        Assert.That(calls, Is.Zero);
        Assert.That(await direct.ConfirmClickAsync(), Is.Not.EqualTo(InputInvocationResult.Invoked));
        Assert.That(calls, Is.Zero);
        direct.Dispose();
        direct = null;
        var expectedOrigin = touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer;
        Assert.That(router.TryBegin(lease, id, expectedOrigin, contact, out direct), Is.True);
        Assert.That(await direct.ConfirmClickAsync(), Is.EqualTo(InputInvocationResult.Invoked));
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(lastOrigin, Is.EqualTo(expectedOrigin));
        Assert.That(changes.Any(state => state.Phase == InputActivationPhase.Completed), Is.True,
          "A confirmed direct gesture exposes its completed state through the same command.");
      }
      finally
      {
        direct?.Dispose();
        if (root != null) Object.DestroyImmediate(root);
        if (oldEvents != null) EventSystem.current = oldEvents;
        if (device != null && device.added) InputSystem.RemoveDevice(device);
        if (oldMouse != null && oldMouse.added) oldMouse.MakeCurrent();
        if (oldTouch != null && oldTouch.added) oldTouch.MakeCurrent();
      }
    }
  }
}
