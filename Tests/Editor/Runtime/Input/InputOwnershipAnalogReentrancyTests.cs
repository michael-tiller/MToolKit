using System;
using System.Reflection;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputOwnershipAnalogReentrancyTests
  {
    [TestCase(false)]
    [TestCase(true)]
    public void HeldAnalogMustReturnToNeutralBeforeNewGameplayInput(bool capture)
    {
      using var fixture = new Fixture();
      var asset = fixture.Asset();
      var move = asset.AddActionMap("Gameplay").AddAction("Move", InputActionType.Value,
        "<Gamepad>/leftStick", expectedControlLayout: "Vector2");
      var captureAction = asset.AddActionMap("UI").AddAction("Rebind", InputActionType.Button, "<Keyboard>/r");
      asset.devices = new InputDevice[] { fixture.Keyboard, fixture.Gamepad };
      int performed = 0;
      move.performed += _ => performed++;
      move.Enable();
      fixture.Ownership.TrackGameplayAction(move);
      InputSystem.QueueStateEvent(fixture.Gamepad, new GamepadState { leftStick = Vector2.right });
      InputSystem.Update();
      Assert.That(fixture.Gamepad.leftStick.ReadValue().x, Is.GreaterThan(.5f), "The actual virtual stick is held.");
      Assert.That(move.ReadValue<Vector2>().x, Is.GreaterThan(.5f), "The gameplay action initially receives the held stick.");
      Assert.That(performed, Is.EqualTo(1));

      using (var lease = capture ? fixture.Ownership.AcquireCapture(captureAction) : fixture.Ownership.AcquireModal())
      {
        Assert.That(move.enabled, Is.False, "Gameplay is suppressed during ownership.");
      }
      InputSystem.Update();
      Assert.That(move.ReadValue<Vector2>(), Is.EqualTo(Vector2.zero),
        "Releasing ownership must not expose the still-held analog gesture to gameplay.");
      Assert.That(performed, Is.EqualTo(1), "The old stick gesture must not replay on reopening.");
      InputSystem.QueueStateEvent(fixture.Gamepad, new GamepadState { leftStick = Vector2.zero });
      InputSystem.Update();
      Assert.That(move.enabled, Is.True, "A real neutral event rearms the currently desired action.");
      InputSystem.QueueStateEvent(fixture.Gamepad, new GamepadState { leftStick = Vector2.right });
      InputSystem.Update();
      Assert.That(performed, Is.EqualTo(2), "A subsequent fresh movement is delivered once.");
      Assert.That(move.ReadValue<Vector2>().x, Is.GreaterThan(.5f));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ReentrantOtherActionStateChangeSurvivesOwnership(bool capture, bool otherInitiallyEnabled)
    {
      using var fixture = new Fixture();
      // Independent assets ensure the callbacks represent two unrelated actions.
      var firstAsset = fixture.Asset();
      var secondAsset = fixture.Asset();
      var captureAsset = fixture.Asset();
      firstAsset.devices = new InputDevice[] { fixture.Keyboard };
      secondAsset.devices = new InputDevice[] { fixture.Keyboard };
      captureAsset.devices = new InputDevice[] { fixture.Keyboard };
      var first = firstAsset.AddActionMap("First").AddAction("First", InputActionType.Button, "<Keyboard>/q");
      var other = secondAsset.AddActionMap("Second").AddAction("Other", InputActionType.Button, "<Keyboard>/r");
      var captureAction = captureAsset.AddActionMap("UI").AddAction("Rebind", InputActionType.Button, "<Keyboard>/f");
      first.Enable();
      if (otherInitiallyEnabled) other.Enable();
      fixture.Ownership.TrackGameplayAction(first);
      fixture.Ownership.TrackGameplayAction(other);
      int cancellations = 0;
      bool observedInitialState = false;
      first.canceled += _ =>
      {
        cancellations++;
        observedInitialState = other.enabled == otherInitiallyEnabled;
        if (otherInitiallyEnabled) other.Disable();
        else other.Enable();
      };
      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.Q));
      InputSystem.Update();
      Assert.That(first.IsPressed(), Is.True, "The first action must be active so suppression actually cancels it.");
      using (var lease = capture ? fixture.Ownership.AcquireCapture(captureAction) : fixture.Ownership.AcquireModal())
      {
        Assert.That(cancellations, Is.EqualTo(1));
        Assert.That(observedInitialState, Is.True, "The callback must really change the other action's state.");
        Assert.That(other.enabled, Is.False, "Ownership keeps the unrelated gameplay action suppressed.");
      }
      Assert.That(other.enabled, Is.EqualTo(!otherInitiallyEnabled),
        "An unrelated action's actual reentrant state change is its desired state after ownership ends.");
      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
      InputSystem.Update();
      Assert.That(first.enabled, Is.True, "Neutral reopens the first action after its held key.");
      Assert.That(other.enabled, Is.EqualTo(!otherInitiallyEnabled));
    }

    private sealed class Fixture : IDisposable
    {
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldPlayerUpdates;
      private readonly Keyboard oldKeyboard;
      private readonly Gamepad oldGamepad;
      private readonly System.Collections.Generic.List<InputActionAsset> assets = new();
      public readonly Keyboard Keyboard;
      public readonly Gamepad Gamepad;
      public readonly InputOwnershipService Ownership;

      public Fixture()
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Use an isolated Editor test scene.");
        settings = InputSystem.settings;
        oldMode = settings.updateMode;
        oldBackground = settings.backgroundBehavior;
        oldKeyboard = UnityEngine.InputSystem.Keyboard.current;
        oldGamepad = UnityEngine.InputSystem.Gamepad.current;
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        oldPlayerUpdates = (bool)feature.Invoke(settings, new object[] { PlayerUpdates });
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(PlayerUpdates, true);
          Keyboard = InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
          Gamepad = InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
          Ownership = new InputOwnershipService();
        }
        catch
        {
          Dispose();
          throw;
        }
      }

      public InputActionAsset Asset()
      {
        var asset = ScriptableObject.CreateInstance<InputActionAsset>();
        assets.Add(asset);
        return asset;
      }

      public void Dispose()
      {
        try
        {
          Ownership?.Dispose();
          foreach (var asset in assets)
            if (asset != null) { asset.Disable(); Object.DestroyImmediate(asset); }
        }
        finally
        {
          if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard);
          if (Gamepad != null && Gamepad.added) InputSystem.RemoveDevice(Gamepad);
          if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
          if (oldGamepad != null && oldGamepad.added) oldGamepad.MakeCurrent();
          settings.SetInternalFeatureFlag(PlayerUpdates, oldPlayerUpdates);
          settings.backgroundBehavior = oldBackground;
          settings.updateMode = oldMode;
        }
      }
    }
  }
}
