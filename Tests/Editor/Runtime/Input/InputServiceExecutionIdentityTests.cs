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
  public sealed class InputServiceExecutionIdentityTests
  {
    [Test]
    public void AuthoredQueriesFollowTheRuntimeCloneAndItsOverride()
    {
      using var fixture = new Fixture();
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.Authored), Is.SameAs(fixture.Runtime));
      Assert.That(fixture.Authored.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.Runtime.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/e"));

      fixture.Press(Key.E);

      Assert.That(fixture.RuntimePerformed, Is.EqualTo(1), "The runtime clone must receive the overridden control.");
      Assert.That(fixture.AuthoredPerformed, Is.Zero, "The authored asset must not execute alongside its runtime clone.");
      Assert.That(fixture.ForeignPerformed, Is.Zero);
      Assert.That(fixture.Service.IsActionPressed(fixture.Authored), Is.True,
        "Queries using an authored action must observe the actual execution action.");
      Assert.That(fixture.Service.WasActionPressedThisFrame(fixture.Authored), Is.True);

      fixture.Release();
      Assert.That(fixture.Service.IsActionPressed(fixture.Authored), Is.False);
      Assert.That(fixture.Service.WasActionReleasedThisFrame(fixture.Authored), Is.True);
    }

    [Test]
    public void ForeignActionWithTheSameGuidKeepsItsOwnExecutionAndOverride()
    {
      using var fixture = new Fixture();
      Assert.That(fixture.Foreign.id, Is.EqualTo(fixture.Authored.id), "Exercise an actual identity collision.");
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.Foreign), Is.SameAs(fixture.Foreign));
      Assert.That(fixture.Foreign.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(fixture.Runtime.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/e"));

      fixture.Press(Key.R);

      Assert.That(fixture.ForeignPerformed, Is.EqualTo(1));
      Assert.That(fixture.RuntimePerformed, Is.Zero, "A foreign control must not perform the owner's action.");
      Assert.That(fixture.Service.IsActionPressed(fixture.Foreign), Is.True);
      Assert.That(fixture.Service.WasActionPressedThisFrame(fixture.Foreign), Is.True);
      Assert.That(fixture.Service.IsActionPressed(fixture.Runtime), Is.False);

      fixture.Release();
      Assert.That(fixture.Service.WasActionReleasedThisFrame(fixture.Foreign), Is.True);
    }

    private sealed class Fixture : IDisposable
    {
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode previousMode;
      private readonly InputSettings.BackgroundBehavior previousBackground;
      private readonly bool previousPlayerUpdates;
      private readonly Keyboard previousKeyboard;
      private InputActionAsset authoredAsset;
      private InputActionAsset foreignAsset;
      private Keyboard keyboard;
      private bool disposed;

      public InputService Service { get; private set; }
      public InputAction Authored { get; private set; }
      public InputAction Runtime { get; private set; }
      public InputAction Foreign { get; private set; }
      public int AuthoredPerformed { get; private set; }
      public int RuntimePerformed { get; private set; }
      public int ForeignPerformed { get; private set; }

      public Fixture()
      {
        previousMode = settings.updateMode;
        previousBackground = settings.backgroundBehavior;
        previousKeyboard = Keyboard.current;
        // InputService rewires the first active PlayerInput. Avoid mutating another
        // scene's action maps, paired devices, or selected control scheme.
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null,
          "Run this fixture in an isolated test scene with no active PlayerInput.");
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null, "Capture the installed Input System's feature state for restoration.");
        previousPlayerUpdates = (bool)feature.Invoke(settings, new object[] { PlayerUpdates });

        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(PlayerUpdates, true);
          keyboard = InputSystem.AddDevice<Keyboard>();
          authoredAsset = ScriptableObject.CreateInstance<InputActionAsset>();
          Authored = authoredAsset.AddActionMap("Player").AddAction("Confirm", InputActionType.Button, "<Keyboard>/q");
          _ = Authored.id;
          foreignAsset = InputActionAsset.FromJson(authoredAsset.ToJson());
          Foreign = foreignAsset.FindAction(Authored.id);
          Assert.That(Foreign, Is.Not.Null);
          Service = new InputService();
          Service.Initialize(authoredAsset);
          Runtime = Service.RuntimeActions.FindAction(Authored.id);
          Assert.That(Runtime, Is.Not.Null);
          Service.RuntimeActions.devices = new InputDevice[] { keyboard };
          foreignAsset.devices = new InputDevice[] { keyboard };
          Runtime.ApplyBindingOverride(0, "<Keyboard>/e");
          Foreign.ApplyBindingOverride(0, "<Keyboard>/r");
          Authored.performed += OnAuthored;
          Runtime.performed += OnRuntime;
          Foreign.performed += OnForeign;
          Service.Enable();
          Foreign.Enable();
          Release();
        }
        catch
        {
          Dispose();
          throw;
        }
      }

      public void Press(Key key)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        InputSystem.Update();
      }

      public void Release()
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        InputSystem.Update();
      }

      private void OnAuthored(InputAction.CallbackContext _) => AuthoredPerformed++;
      private void OnRuntime(InputAction.CallbackContext _) => RuntimePerformed++;
      private void OnForeign(InputAction.CallbackContext _) => ForeignPerformed++;

      public void Dispose()
      {
        if (disposed) return;
        disposed = true;
        try
        {
          if (Authored != null) Authored.performed -= OnAuthored;
          if (Runtime != null) Runtime.performed -= OnRuntime;
          if (Foreign != null) Foreign.performed -= OnForeign;
          Foreign?.Disable();
          Service?.Dispose();
          if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
          if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
          if (foreignAsset != null) Object.DestroyImmediate(foreignAsset);
          if (authoredAsset != null) Object.DestroyImmediate(authoredAsset);
        }
        finally
        {
          settings.SetInternalFeatureFlag(PlayerUpdates, previousPlayerUpdates);
          settings.backgroundBehavior = previousBackground;
          settings.updateMode = previousMode;
        }
      }
    }
  }
}
