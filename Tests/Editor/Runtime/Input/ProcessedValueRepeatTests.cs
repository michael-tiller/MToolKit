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
