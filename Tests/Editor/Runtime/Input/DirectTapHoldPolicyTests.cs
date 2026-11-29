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
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // EditMode-only public-router tests. They do not enter PlayMode or use PlayerPrefs.
  public sealed partial class ContextualInputCoordinatorTests
  {
    [TestCase(false, false, true)] [TestCase(false, true, true)]
    [TestCase(true, false, true)] [TestCase(true, true, true)]
    [TestCase(false, false, false)] [TestCase(true, false, false)]
    public void DirectTapHoldUsesAuthoredDeadlineAndSuppressesCompetingTap(bool touch, bool hold, bool holdAvailable)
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
        root = new GameObject("direct tap hold endpoint");
        var events = AddDirectPolicyEventSystem(root, out unregister);
        device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
        Assert.That(device.added, Is.True); Assert.That(EventSystem.current, Is.SameAs(events));
        var target = new object(); var tapRole = Guid.NewGuid(); var holdRole = Guid.NewGuid();
        var tapId = NewCommand(); var holdId = NewCommand(); var gestureId = new InputGestureId(Guid.NewGuid());
        var policy = assets.TapHold(tapRole, holdRole, 0.2f, 0.5f); var calls = new List<string>();
        var tapCommand = InputCommand.Create<object>(tapId, target, new InputCommandState(true, true),
          (_, origin, __) => { Assert.That(origin, Is.EqualTo(touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer)); calls.Add("tap"); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var holdCommand = InputCommand.Create<object>(holdId, target, new InputCommandState(true, holdAvailable),
          (_, origin, __) => { Assert.That(origin, Is.EqualTo(touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer)); calls.Add("hold"); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claims = new[] { new InputContextClaim(new InputRoleId(tapRole), fixture.HighAction, tapCommand, gestureId, policy),
          new InputContextClaim(new InputRoleId(holdRole), fixture.HighAction, holdCommand, gestureId, policy) };
        var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, true, claims));
        var contact = new InputDirectContact(events, device, touch ? 1 : -1, touch ? 17 : 0, PointerEventData.InputButton.Left);
        scheduler.SynchronizeToInputClock();
        Assert.That(new InputDirectGestureRouter(fixture.Router).TryBegin(lease, tapId,
          touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer, contact, out active), Is.True,
          "The owned tap can begin even when the paired hold command is unavailable.");
        scheduler.SynchronizeToInputClock();
        Assert.That(calls, Is.Empty, "Neither action commits on press.");
        Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The authored hold schedules an event-driven deadline.");
        scheduler.AdvanceBy(hold ? 0.30 : 0.10);
        Assert.That(calls, Is.Empty, "The hold must not commit before its authored deadline.");
        if (hold)
        {
          scheduler.AdvanceBy(0.30);
          CollectionAssert.AreEqual(new[] { "hold" }, calls, "Hold commits at its authored deadline.");
        }
        active.ConfirmClickAsync().GetAwaiter().GetResult();
        CollectionAssert.AreEqual(new[] { hold ? "hold" : "tap" }, calls, "A completed hold must suppress its competing tap.");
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

    // The direct-contact API has no caller-supplied timestamp. Match the input
    // clock around TryBegin, then advance this scheduler deterministically.
    private sealed class DirectPolicyScheduler : IInputGestureScheduler
    {
      private readonly List<Timer> timers = new List<Timer>();
      public double Now { get; private set; } = InputState.currentTime;
      public int PendingCount => timers.Count;
      public void SynchronizeToInputClock() => Now = InputState.currentTime;
      public IDisposable Schedule(double deadline, Action callback)
      {
        var timer = new Timer(this, deadline, callback);
        timers.Add(timer);
        return timer;
      }
      public void AdvanceBy(double seconds)
      {
        if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        double target = Now + seconds;
        while (true)
        {
          Timer next = null;
          foreach (var timer in timers)
            if (timer.Deadline <= target && (next == null || timer.Deadline < next.Deadline)) next = timer;
          if (next == null) break;
          Now = next.Deadline;
          timers.Remove(next);
          next.Fire();
        }
        Now = target;
      }
      private sealed class Timer : IDisposable
      {
        private readonly DirectPolicyScheduler owner;
        private Action callback;
        public Timer(DirectPolicyScheduler owner, double deadline, Action callback)
        { this.owner = owner; Deadline = deadline; this.callback = callback ?? throw new ArgumentNullException(nameof(callback)); }
        public double Deadline { get; }
        public void Fire() { var action = callback; callback = null; action?.Invoke(); }
        public void Dispose() { callback = null; owner.timers.Remove(this); }
      }
    }
  }
}
