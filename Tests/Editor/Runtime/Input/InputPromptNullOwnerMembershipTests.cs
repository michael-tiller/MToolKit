using System;
using System.Reflection;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputPromptNullOwnerMembershipTests
  {
    [TestCase(false)]
    [TestCase(true)]
    public void RuntimeBindingNotificationsUseExactMembershipWithoutBackReferences(bool explicitAsset)
    {
      using var fixture = new Fixture(explicitAsset);
      fixture.Runtime.ApplyBindingOverride(0, "<Keyboard>/r");
      fixture.Foreign.ApplyBindingOverride(0, "<Keyboard>/t");
      int changes = 0;
      using var observed = fixture.Prompts.Changed.Subscribe(_ => changes++);
      fixture.Rebinder.RemoveBindingOverride(fixture.Runtime, 0);
      Assert.That(fixture.Runtime.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(changes, Is.GreaterThan(0),
        "The real rebinder's notification for an unwatched runtime member must refresh prompts.");
      changes = 0;
      fixture.Rebinder.RemoveBindingOverride(fixture.Foreign, 0);
      Assert.That(fixture.Foreign.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(changes, Is.Zero, "An unwatched foreign same-GUID action is not owned.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeviceActivityFollowsRuntimeControlsAndIgnoresForeignCollision(bool explicitAsset)
    {
      using var fixture = new Fixture(explicitAsset);
      fixture.Runtime.Enable();
      fixture.Foreign.ApplyBindingOverride(1, "<Gamepad>/buttonEast");
      fixture.Foreign.Enable();
      fixture.PressKeyboard();
      Assert.That(fixture.Runtime.activeControl?.device, Is.SameAs(fixture.Keyboard));
      Assert.That(fixture.Prompts.Context.Device, Is.SameAs(fixture.Keyboard));
      fixture.ReleaseKeyboard();
      Assert.That(fixture.Keyboard.qKey.isPressed, Is.False, "Release the prior source before testing gamepad disambiguation.");
      int changes = 0;
      using var observed = fixture.Prompts.Changed.Subscribe(_ => changes++);
      fixture.PressGamepad(GamepadButton.East);
      Assert.That(fixture.Foreign.activeControl?.device, Is.SameAs(fixture.Gamepad),
        "The foreign action really performed on its independent binding.");
      Assert.That(fixture.Prompts.Context.Device, Is.SameAs(fixture.Keyboard));
      Assert.That(changes, Is.Zero, "Foreign-only activity cannot select the owner's device.");
      fixture.PressGamepad(GamepadButton.South);
      Assert.That(fixture.Runtime.activeControl?.device, Is.SameAs(fixture.Gamepad));
      Assert.That(fixture.Prompts.Context.Device, Is.SameAs(fixture.Gamepad),
        "An actual execution member remains relevant despite its missing map owner pointer.");
      Assert.That(changes, Is.GreaterThan(0));
    }

    private sealed class Fixture : IDisposable
    {
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldPlayerUpdates;
      private readonly Keyboard oldKeyboard;
      private readonly Gamepad oldGamepad;
      private readonly string path;
      private bool created;
      private InputActionAsset authored, foreign;
      private InputService source;
      public InputAction Runtime, Foreign;
      public InputRebinderService Rebinder;
      public InputPromptService Prompts;
      public Keyboard Keyboard;
      public Gamepad Gamepad;

      public Fixture(bool explicitAsset)
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Use an isolated Editor scene.");
        oldMode = settings.updateMode;
        oldBackground = settings.backgroundBehavior;
        oldKeyboard = UnityEngine.InputSystem.Keyboard.current;
        oldGamepad = UnityEngine.InputSystem.Gamepad.current;
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        oldPlayerUpdates = (bool)feature.Invoke(settings, new object[] { PlayerUpdates });
        path = AssetDatabase.GenerateUniqueAssetPath("Assets/__mtoolkit_prompt_owner_test.asset");
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(PlayerUpdates, true);
          Keyboard = InputSystem.AddDevice<Keyboard>();
          Gamepad = InputSystem.AddDevice<Gamepad>();
          authored = ScriptableObject.CreateInstance<InputActionAsset>();
          var action = authored.AddActionMap("UI").AddAction("Next", InputActionType.Button, "<Keyboard>/q");
          action.AddBinding("<Gamepad>/buttonSouth");
          var id = action.id;
          AssetDatabase.CreateAsset(authored, path); created = true;
          ClearOwners(authored);
          EditorUtility.SetDirty(authored);
          AssetDatabase.SaveAssetIfDirty(authored);
          AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
          authored = AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
          Assert.That(authored, Is.Not.Null);
          Assert.That(authored.FindAction(id).actionMap.asset, Is.Null);
          foreign = InputActionAsset.FromJson(authored.ToJson());
          ClearOwners(foreign);
          Foreign = foreign.FindAction(id);
          source = new InputService();
          source.Initialize(authored);
          Runtime = source.RuntimeActions.FindAction(id);
          Assert.That(Runtime, Is.Not.Null);
          Assert.That(Runtime.actionMap.asset, Is.Null, "The runtime instance must exhibit the targeted defect.");
          Assert.That(Foreign.id, Is.EqualTo(Runtime.id));
          Assert.That(source.ResolveRuntimeAction(Foreign), Is.SameAs(Foreign));
          source.RuntimeActions.devices = new InputDevice[] { Keyboard, Gamepad };
          foreign.devices = new InputDevice[] { Keyboard, Gamepad };
          Rebinder = new InputRebinderService(source);
          Prompts = new InputPromptService(actionSource: source, bindingChanges: Rebinder,
            actions: explicitAsset ? source.RuntimeActions : null);
        }
        catch { Dispose(); throw; }
      }

      public void PressKeyboard()
      {
        InputSystem.QueueStateEvent(Keyboard, new KeyboardState(Key.Q));
        InputSystem.Update();
      }
      public void ReleaseKeyboard()
      {
        InputSystem.QueueStateEvent(Keyboard, new KeyboardState());
        InputSystem.Update();
      }
      public void PressGamepad(GamepadButton button)
      {
        InputSystem.QueueStateEvent(Gamepad, new GamepadState().WithButton(button));
        InputSystem.Update();
      }
      private static void ClearOwners(InputActionAsset asset)
      {
        var serialized = new SerializedObject(asset);
        var maps = serialized.FindProperty("m_ActionMaps");
        Assert.That(maps, Is.Not.Null);
        Assert.That(maps.arraySize, Is.GreaterThan(0));
        for (int i = 0; i < maps.arraySize; i++)
        {
          var owner = maps.GetArrayElementAtIndex(i).FindPropertyRelative("m_Asset");
          Assert.That(owner, Is.Not.Null);
          owner.objectReferenceValue = null;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
      }
      public void Dispose()
      {
        try
        {
          try { Prompts?.Dispose(); }
          finally
          {
            try { Rebinder?.Dispose(); }
            finally
            {
              try { source?.Dispose(); }
              finally
              {
                try { if (foreign != null) { foreign.Disable(); Object.DestroyImmediate(foreign); } }
                finally
                {
                  if (created) Assert.That(AssetDatabase.DeleteAsset(path), Is.True, "Delete only this fixture's asset.");
                  else if (authored != null) Object.DestroyImmediate(authored);
                }
              }
            }
          }
        }
        finally
        {
          try
          {
            if (Gamepad != null && Gamepad.added) InputSystem.RemoveDevice(Gamepad);
            if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard);
            if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
            if (oldGamepad != null && oldGamepad.added) oldGamepad.MakeCurrent();
          }
          finally
          {
            settings.SetInternalFeatureFlag(PlayerUpdates, oldPlayerUpdates);
            settings.backgroundBehavior = oldBackground;
            settings.updateMode = oldMode;
          }
        }
      }
    }
  }
}
