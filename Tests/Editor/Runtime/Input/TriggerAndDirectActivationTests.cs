// Scratch-only RED drafts. Not yet compiled or run; copy to the owned package
// only after the active Unity run. The direct-invocation test checks a safety
// prerequisite; a complete pointer/touch Begin/Release API still needs its own tests.
using System;
using System.Reflection;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class TriggerAndDirectActivationTests
  {
    [Test]
    public void TriggerReleaseBelowNativeThresholdCommitsWithoutWaitingForExactZero()
    {
      using var fixture = new Fixture();
      fixture.SetTrigger(0.95f);
      Assert.That(fixture.Performed, Is.EqualTo(1), "The real runtime action must observe the press.");
      Assert.That(fixture.Commits, Is.Zero);
      float released = fixture.ReleaseValue;
      Assert.That(released, Is.GreaterThan(0f));
      fixture.SetTrigger(released);
      Assert.That(fixture.Gamepad.leftTrigger.ReadValue(), Is.GreaterThan(0f), "The effective control value must remain above zero.");
      Assert.That(fixture.Gamepad.leftTrigger.isPressed, Is.False,
        "The installed Input System must recognize release before zero.");
      Assert.That(fixture.ReleasedThisFrame, Is.True, "The real runtime action must report release.");
      Assert.That(fixture.Commits, Is.EqualTo(1), "A release-commit follows the Input System threshold.");
    }

    [Test]
    public void TriggerRearmsAfterNativeReleaseWithoutRequiringExactZero()
    {
      using var fixture = new Fixture();
      float released = fixture.ReleaseValue;
      Assert.That(released, Is.GreaterThan(0f));
      fixture.SetTrigger(0.95f);
      Assert.That(fixture.Performed, Is.EqualTo(1));
      fixture.SetTrigger(released);
      Assert.That(fixture.ReleasedThisFrame, Is.True, "The first native release crosses the Input System threshold.");
      Assert.That(fixture.Commits, Is.EqualTo(1));
      fixture.SetTrigger(0.95f);
      Assert.That(fixture.Performed, Is.EqualTo(2), "A fresh press after native release rearms the action.");
      fixture.SetTrigger(released);
      Assert.That(fixture.ReleasedThisFrame, Is.True);
      Assert.That(fixture.Commits, Is.EqualTo(2), "Both logical releases commit once without a zero sample.");
    }
    [TestCase(InputCommandOrigin.Pointer)]
    [TestCase(InputCommandOrigin.Touch)]
    public async Task DirectRequestCannotInstantlyCommitAnAuthoredReleaseGesture(InputCommandOrigin origin)
    {
      using var fixture = new Fixture();
      var result = await fixture.Coordinator.TryInvokeAsync(fixture.Lease, fixture.Command, origin).AsTask();
      Assert.That(result, Is.EqualTo(InputInvocationResult.Unavailable),
        "Until an explicit begin/release gesture is supplied, a release-only command must fail closed.");
      Assert.That(fixture.Commits, Is.Zero);
      // This is not touch acceptance: a separate actual Begin/Release/Cancel
      // contract must prove pointer and touch can complete this same command.
    }

    private sealed class Fixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldUpdates;
      private readonly Gamepad priorGamepad;
      private InputActionAsset asset;
      private InputService source;
      private InputReleaseCommitActivation activation;
      private InputAction runtime;
      public Gamepad Gamepad { get; private set; }
      public ContextualInputCoordinator Coordinator { get; private set; }
      public IInputContextLease Lease { get; private set; }
      public InputCommandId Command { get; } = new InputCommandId(Guid.NewGuid());
      public int Performed { get; private set; }
      public bool ReleasedThisFrame => runtime.WasReleasedThisFrame();
      public int Commits { get; private set; }
      public float ReleaseValue => settings.defaultButtonPressPoint * settings.buttonReleaseThreshold * 0.5f;

      public Fixture()
      {
        oldMode = settings.updateMode;
        oldBackground = settings.backgroundBehavior;
        priorGamepad = Gamepad.current;
        var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(query, Is.Not.Null);
        oldUpdates = (bool)query.Invoke(settings, new object[] { Feature });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(Feature, true);
          Gamepad = InputSystem.AddDevice<Gamepad>();
          asset = ScriptableObject.CreateInstance<InputActionAsset>();
          var action = asset.AddActionMap("UI").AddAction("Release", InputActionType.Button, "<Gamepad>/leftTrigger");
          source = new InputService(); source.Initialize(asset);
          source.RuntimeActions.devices = new InputDevice[] { Gamepad };
          runtime = source.ResolveRuntimeAction(action);
          runtime.performed += _ => Performed++;
          source.Enable();
          activation = ScriptableObject.CreateInstance<InputReleaseCommitActivation>();
          Coordinator = new ContextualInputCoordinator(source);
          var command = InputCommand.Create<Fixture>(Command, this, new InputCommandState(true, true),
            (target, origin, token) => { target.Commits++; return UniTask.FromResult(InputInvocationResult.Invoked); });
          var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, command,
            new InputGestureId(Guid.NewGuid()), activation);
          Lease = Coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
            10, false, true, new[] { claim }));
          SetTrigger(0f);
        }
        catch { Dispose(); throw; }
      }
      public void SetTrigger(float value)
      {
        InputSystem.QueueStateEvent(Gamepad, new GamepadState { leftTrigger = value });
        InputSystem.Update();
      }
      public void Dispose()
      {
        Lease?.Dispose(); Coordinator?.Dispose(); source?.Dispose();
        if (Gamepad != null && Gamepad.added) InputSystem.RemoveDevice(Gamepad);
        if (priorGamepad != null && priorGamepad.added) priorGamepad.MakeCurrent();
        settings.SetInternalFeatureFlag(Feature, oldUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
        if (activation != null) Object.DestroyImmediate(activation);
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }
  }
}
