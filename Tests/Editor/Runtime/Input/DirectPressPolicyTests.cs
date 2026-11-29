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
    private static void RequireNoDirectPolicyInputOwner()
    {
      var field = typeof(InputService).GetField("activeInstance", BindingFlags.Static | BindingFlags.NonPublic);
      Assert.That(field, Is.Not.Null, "SETUP: locate the process-wide input owner.");
      Assert.That(field.GetValue(null), Is.Null, "SETUP: refuse to displace an existing InputService.");
      Assert.That(EventSystem.current, Is.Null, "SETUP: refuse to displace an existing EventSystem.");
    }

    private static EventSystem AddDirectPolicyEventSystem(GameObject root, out Action unregister)
    {
      unregister = null;
      var events = root.AddComponent<EventSystem>();
      if (EventSystem.current != events)
      {
        const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
        var enable = typeof(EventSystem).GetMethod("OnEnable", lifecycle);
        var disable = typeof(EventSystem).GetMethod("OnDisable", lifecycle);
        Assert.That(enable, Is.Not.Null);
        Assert.That(disable, Is.Not.Null);
        // Plain EditMode tests do not deliver this component's runtime lifecycle.
        unregister = () => disable.Invoke(events, null);
        enable.Invoke(events, null);
      }
      Assert.That(EventSystem.current, Is.SameAs(events), "SETUP: the test EventSystem must be current.");
      return events;
    }

    [TestCase(false)] [TestCase(true)]
    public void DirectPressInvokesImmediatelyAndDoesNotRepeatOnClick(bool touch)
    {
      RequireNoDirectPolicyInputOwner();
      using var fixture = new Fixture();
      var previousEvents = EventSystem.current; var previousMouse = Mouse.current; var previousTouch = Touchscreen.current;
      var policy = ScriptableObject.CreateInstance<InputPressActivation>();
      GameObject root = null; InputDevice device = null; IInputDirectGesture active = null;
      Action unregister = null;
      try
      {
        root = new GameObject("direct press endpoint");
        var events = AddDirectPolicyEventSystem(root, out unregister);
        device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
        var target = new object(); var id = NewCommand(); int calls = 0;
        var command = InputCommand.Create<object>(id, target, new InputCommandState(true, true),
          (_, origin, __) => { Assert.That(origin, Is.EqualTo(touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer)); calls++; return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), fixture.HighAction, command, new InputGestureId(Guid.NewGuid()), policy);
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, true, claim));
        var contact = new InputDirectContact(events, device, touch ? 1 : -1, touch ? 17 : 0, PointerEventData.InputButton.Left);
        Assert.That(new InputDirectGestureRouter(fixture.Router).TryBegin(lease, id,
          touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer, contact, out active), Is.True);
        Assert.That(calls, Is.EqualTo(1), "Authored press commits on the direct down, before click.");
        active.ConfirmClickAsync().GetAwaiter().GetResult();
        Assert.That(calls, Is.EqualTo(1), "The release cannot invoke a second time.");
      }
      finally
      {
        active?.Dispose(); unregister?.Invoke();
        if (root != null) Object.DestroyImmediate(root); Object.DestroyImmediate(policy);
        if (previousEvents != null) EventSystem.current = previousEvents;
        if (device != null && device.added) InputSystem.RemoveDevice(device);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        if (previousTouch != null && previousTouch.added) previousTouch.MakeCurrent();
      }
    }
  }
}
