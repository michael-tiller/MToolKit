using System;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Settings;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Settings
{
  public sealed partial class InputBindingTransactionTests
  {
    [Test]
    public async Task InteractiveRebindReloadCancelAndResetKeepExecutionAndPromptAligned()
    {
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Do not alter a live PlayerInput.");
      using var fixture = new IniFixture();
      await fixture.Settings.Initialization.AsTask();
      // Retire the fixture's original transaction before creating a runtime-clone
      // transaction. Both sequential scopes use the same existing INI store.
      fixture.Settings.Dispose();
      var oldKeyboard = Keyboard.current;
      var inputSettings = InputSystem.settings;
      var oldUpdateMode = inputSettings.updateMode;
      var oldBackground = inputSettings.backgroundBehavior;
      const string playerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var featureQuery = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(featureQuery, Is.Not.Null, "The fixture must preserve the installed Input System feature state.");
      bool oldPlayerUpdates = (bool)featureQuery.Invoke(inputSettings, new object[] { playerUpdates });
      var updates = new List<InputUpdateType>();
      Keyboard keyboard = null;
      Action<InputEventPtr, InputDevice> observe = (inputEvent, device) =>
      {
        if (ReferenceEquals(device, keyboard) && (inputEvent.IsA<StateEvent>() || inputEvent.IsA<DeltaStateEvent>()))
          updates.Add(InputState.currentUpdateType);
      };
      bool observing = false;
      try
      {
        inputSettings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        inputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        inputSettings.SetInternalFeatureFlag(playerUpdates, true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        InputSystem.onEvent += observe;
        observing = true;
        string defaultPrompt;
        string savedPrompt;
        using (var input = new InputService())
        {
          input.Initialize(fixture.Actions.Asset);
          input.RuntimeActions.devices = new InputDevice[] { keyboard };
          var action = input.RuntimeActions.FindAction("Colony/Pause", true);
          Assert.That(action, Is.Not.SameAs(fixture.Actions.Pause));
          using var rebinder = new InputRebinderService(input);
          using var settings = new SettingsSystem(rebinder, fixture.Ini, input.RuntimeActions);
          await settings.Initialization.AsTask();
          using var prompts = new InputPromptService(actionSource: input, bindingChanges: rebinder, actions: input.RuntimeActions);
          var context = new InputPromptContext(bindingGroup: null);
          defaultPrompt = prompts.Resolve(action, InputPromptStyle.LocalizedName, context);
          CompletePhysicalCandidate(rebinder, action, keyboard.tKey);
          savedPrompt = prompts.Resolve(action, InputPromptStyle.LocalizedName, context);
          Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
          Assert.That(savedPrompt, Is.Not.EqualTo(defaultPrompt));
          Assert.That(fixture.Actions.Pause.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/escape"));
          settings.Apply(autoFinish: true, gotoMenu: false);
          await fixture.WaitForWrites();
        }
        using (var input = new InputService())
        using (var reader = new MToolKit.Runtime.Settings.Ini.IniService(fixture.Config))
        {
          input.Initialize(fixture.Actions.Asset);
          input.RuntimeActions.devices = new InputDevice[] { keyboard };
          var action = input.RuntimeActions.FindAction("Colony/Pause", true);
          using var rebinder = new InputRebinderService(input);
          using var settings = new SettingsSystem(rebinder, reader, input.RuntimeActions);
          await settings.Initialization.AsTask();
          using var prompts = new InputPromptService(actionSource: input, bindingChanges: rebinder, actions: input.RuntimeActions);
          var context = new InputPromptContext(bindingGroup: null);
          int calls = 0;
          action.performed += _ => calls++;
          action.Enable();
          Assert.That(action.enabled, Is.True);
          Assert.That(action.controls, Does.Contain(keyboard.tKey), "The reloaded runtime action resolves the fixture device.");
          Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
          Assert.That(prompts.Resolve(action, InputPromptStyle.LocalizedName, context), Is.EqualTo(savedPrompt));
          Press(keyboard, Key.T, updates);
          Assert.That(calls, Is.EqualTo(1), "The loaded binding must execute on the runtime clone.");
          Press(keyboard, Key.Escape, updates);
          Assert.That(calls, Is.EqualTo(1), "The authored default must not remain an extra active binding.");
          CompletePhysicalCandidate(rebinder, action, keyboard.yKey);
          Assert.That(prompts.Resolve(action, InputPromptStyle.LocalizedName, context), Is.Not.EqualTo(savedPrompt));
          settings.InputSettings.Cancel();
          Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
          Assert.That(prompts.Resolve(action, InputPromptStyle.LocalizedName, context), Is.EqualTo(savedPrompt));
          Press(keyboard, Key.T, updates);
          Assert.That(calls, Is.EqualTo(2), "Cancel restores the actual applied control.");
          Press(keyboard, Key.Y, updates);
          Assert.That(calls, Is.EqualTo(2));
          settings.InputSettings.RevertToDefaultSettings();
          Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/escape"));
          Assert.That(prompts.Resolve(action, InputPromptStyle.LocalizedName, context), Is.EqualTo(defaultPrompt));
          Press(keyboard, Key.Escape, updates);
          Assert.That(calls, Is.EqualTo(3), "Reset restores the actual authored control.");
          Press(keyboard, Key.T, updates);
          Assert.That(calls, Is.EqualTo(3));
        }
      }
      finally
      {
        try { if (observing) InputSystem.onEvent -= observe; }
        finally
        {
          try { if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard); }
          finally
          {
            try { if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent(); }
            finally
            {
              try { inputSettings.backgroundBehavior = oldBackground; }
              finally
              {
                try { inputSettings.updateMode = oldUpdateMode; }
                finally { inputSettings.SetInternalFeatureFlag(playerUpdates, oldPlayerUpdates); }
              }
            }
          }
        }
      }
    }

    private static void CompletePhysicalCandidate(InputRebinderService rebinder, InputAction action,
      UnityEngine.InputSystem.Controls.KeyControl key)
    {
      Assert.That(rebinder.StartInteractiveRebinding(action, 0), Is.True);
      var field = typeof(InputRebinderService).GetField("currentRebindingOperation", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(field, Is.Not.Null);
      var operation = (InputActionRebindingExtensions.RebindingOperation)field.GetValue(rebinder);
      Assert.That(operation, Is.Not.Null);
      // Uses Unity's actual interactive operation with a virtual-device candidate.
      // This does not claim physical-device acceptance.
      operation.AddCandidate(key, 1f, 1f);
      operation.Complete();
      Assert.That(rebinder.IsRebinding, Is.False);
    }

    private static void Press(Keyboard keyboard, Key key, List<InputUpdateType> updates)
    {
      int before = updates.Count;
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
      InputSystem.Update();
      Assert.That(updates.Count, Is.GreaterThan(before), "The virtual device must actually receive its queued press.");
      Assert.That(updates[updates.Count - 1], Is.EqualTo(InputUpdateType.Dynamic), "The press must use a player input update.");
      Assert.That(keyboard[key].isPressed, Is.True, "The target key must be physically pressed in the virtual device state.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      InputSystem.Update();
      Assert.That(keyboard[key].isPressed, Is.False, "Each gesture must release before the next one.");
    }
  }
}
