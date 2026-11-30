#if UNITY_EDITOR
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
    [StructLayout(LayoutKind.Explicit, Size = 4)]
    public struct Pr74ForeignUsageState : IInputStateTypeInfo
    {
        public FourCC format => new FourCC('P', '7', '4', 'F');
        [FieldOffset(0)]
        [InputControl(name = "accept", layout = "Button", usage = "Submit", bit = 0)]
        [InputControl(name = "back", layout = "Button", usage = "Cancel", bit = 1)]
        public uint buttons;
    }

    [InputControlLayout(stateType = typeof(Pr74ForeignUsageState))]
    public sealed class Pr74ForeignUsageDevice : InputDevice { }

    // Registration and part names are provisional until the package API is fixed.
    // These use actual virtual input events, not physical-device acceptance.
    public sealed class ForeignUsageCompositeTests
    {
        private const string Composite = "ContextualForeignUsage";
        private const string Layout = "Pr74PackageForeignUsageDevice";
        private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
        private InputSettings settings;
        private InputSettings.UpdateMode priorMode;
        private InputSettings.BackgroundBehavior priorBackground;
        private bool priorPlayerUpdates, settingsCaptured, layoutRegistered;
        private Keyboard keyboard, priorKeyboard;
        private Gamepad gamepad, priorGamepad;
        private Pr74ForeignUsageDevice foreign;
        private InputActionAsset asset;

        [SetUp]
        public void Setup()
        {
            Assert.That(InputSystem.TryGetBindingComposite(Composite), Is.Not.Null,
                "Register the production foreign-usage composite before testing its behavior.");
            settings = InputSystem.settings;
            var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(feature, Is.Not.Null);
            priorPlayerUpdates = (bool)feature.Invoke(settings, new object[] { PlayerUpdates });
            priorMode = settings.updateMode;
            priorBackground = settings.backgroundBehavior;
            priorKeyboard = Keyboard.current; priorGamepad = Gamepad.current;
            settingsCaptured = true;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.SetInternalFeatureFlag(PlayerUpdates, true);
            InputSystem.RegisterLayout<Pr74ForeignUsageDevice>(Layout);
            layoutRegistered = true;
            keyboard = InputSystem.AddDevice<Keyboard>();
            gamepad = InputSystem.AddDevice<Gamepad>();
            foreign = (Pr74ForeignUsageDevice)InputSystem.AddDevice(Layout);
            asset = ScriptableObject.CreateInstance<InputActionAsset>();
        }

        [TearDown]
        public void Cleanup()
        {
            if (asset != null) { asset.Disable(); Object.DestroyImmediate(asset); }
            if (foreign != null && foreign.added) InputSystem.RemoveDevice(foreign);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
            if (priorKeyboard != null && priorKeyboard.added) priorKeyboard.MakeCurrent();
            if (priorGamepad != null && priorGamepad.added) priorGamepad.MakeCurrent();
            if (layoutRegistered) InputSystem.RemoveLayout(Layout);
            if (settingsCaptured)
            {
                settings.SetInternalFeatureFlag(PlayerUpdates, priorPlayerUpdates);
                settings.backgroundBehavior = priorBackground;
                settings.updateMode = priorMode;
            }
        }

        private InputAction CreateAction(string name)
        {
            var map = asset.AddActionMap("UI");
            map.devices = new InputDevice[] { keyboard, gamepad, foreign };
            var action = map.AddAction(name, InputActionType.Button);
            action.AddBinding(name == "Submit" ? "<Keyboard>/enter" : "<Keyboard>/escape", groups: "Keyboard&Mouse");
            action.AddBinding(name == "Submit" ? "<Keyboard>/numpadEnter" : "<Keyboard>/backspace", groups: "Keyboard&Mouse");
            action.AddBinding(name == "Submit" ? "<Gamepad>/buttonSouth" : "<Gamepad>/buttonEast", groups: "Gamepad");
            action.AddCompositeBinding(Composite).With("source", "*/{" + name + "}",
                groups: "Keyboard&Mouse;Gamepad;Touch;Joystick;XR");
            return action;
        }

        private void ReleaseAll()
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.QueueStateEvent(gamepad, new GamepadState());
            InputSystem.QueueStateEvent(foreign, new Pr74ForeignUsageState());
            InputSystem.Update();
        }

        [TestCase("Submit", 1u)]
        [TestCase("Cancel", 2u)]
        public void ForeignUsagePerformsAndReturnsMagnitude(string name, uint bit)
        {
            var action = CreateAction(name);
            int performed = 0;
            action.performed += _ => performed++;
            action.Enable(); ReleaseAll();
            InputSystem.QueueStateEvent(foreign, new Pr74ForeignUsageState { buttons = bit });
            InputSystem.Update();
            Assert.That(InputState.currentUpdateType, Is.EqualTo(InputUpdateType.Dynamic));
            Assert.That(performed, Is.EqualTo(1), "A non-keyboard/non-gamepad usage must execute once.");
            Assert.That(action.ReadValue<float>(), Is.EqualTo(1).Within(.001f));
            Assert.That(action.GetControlMagnitude(), Is.EqualTo(1).Within(.001f));
            Assert.That(action.IsPressed(), Is.True);
            ReleaseAll();
            Assert.That(action.GetControlMagnitude(), Is.Zero);
        }

        [TestCase("Submit", Key.Enter, GamepadButton.South)]
        [TestCase("Cancel", Key.Escape, GamepadButton.East)]
        public void RebindingStopsOldKeyboardAndGamepadUsageFromBypassingSlots(
            string name, Key oldKey, GamepadButton oldButton)
        {
            var action = CreateAction(name);
            action.ApplyBindingOverride(0, "<Keyboard>/r");
            action.ApplyBindingOverride(2, "<Gamepad>/buttonNorth");
            int performed = 0;
            action.performed += _ => performed++;
            action.Enable(); ReleaseAll();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(oldKey)); InputSystem.Update();
            AssertFiltered(action, performed, "old keyboard usage");
            ReleaseAll();
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(oldButton)); InputSystem.Update();
            AssertFiltered(action, performed, "old gamepad usage");
            ReleaseAll();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R)); InputSystem.Update();
            Assert.That(performed, Is.EqualTo(1), "The rebound keyboard slot must work.");
            var prompt = new InputBindingResolver().Resolve(action, new InputPromptContext(keyboard, "Keyboard&Mouse"));
            Assert.That(prompt.IsBound, Is.True);
            Assert.That(prompt.Controls[0].ControlPath, Is.EqualTo("r").IgnoreCase);
            ReleaseAll();
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.North)); InputSystem.Update();
            Assert.That(performed, Is.EqualTo(2), "The rebound gamepad slot must work.");
        }

        [TestCase("Submit", Key.Enter, 1u)]
        [TestCase("Cancel", Key.Escape, 2u)]
        public void HeldExcludedControlDoesNotMaskForeignControl(string name, Key oldKey, uint bit)
        {
            var action = CreateAction(name);
            action.ApplyBindingOverride(0, "<Keyboard>/r");
            int performed = 0, canceled = 0;
            action.performed += _ => performed++;
            action.canceled += _ => canceled++;
            action.Enable(); ReleaseAll();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(oldKey)); InputSystem.Update();
            AssertFiltered(action, performed, "held excluded keyboard usage");
            InputSystem.QueueStateEvent(foreign, new Pr74ForeignUsageState { buttons = bit }); InputSystem.Update();
            Assert.That(performed, Is.EqualTo(1));
            Assert.That(action.GetControlMagnitude(), Is.EqualTo(1).Within(.001f));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            Assert.That(performed, Is.EqualTo(1), "Releasing a filtered control must not replay the foreign gesture.");
            Assert.That(canceled, Is.Zero, "The foreign control is still held.");
            ReleaseAll();
            Assert.That(canceled, Is.EqualTo(1));
        }

        private static void AssertFiltered(InputAction action, int performed, string source)
        {
            Assert.That(performed, Is.Zero, source + " must not execute the action");
            Assert.That(action.ReadValue<float>(), Is.Zero, source + " must return zero value");
            Assert.That(action.GetControlMagnitude(), Is.Zero, source + " must return zero magnitude");
            Assert.That(action.IsPressed(), Is.False, source + " must not mark the action pressed");
            Assert.That(action.WasPressedThisFrame(), Is.False, source + " must not create a press edge");
        }
    }
}
#endif
