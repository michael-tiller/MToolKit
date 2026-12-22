using System;
using System.Reflection;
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
  public sealed class AuthoredPressActivationTests
  {
    [Test]
    public void AuthoredPressProfileResolvesExecutionActionAndInvokesOncePerPhysicalPress()
    {
      const string featureName = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      var previousKeyboard = Keyboard.current;
      var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(feature, Is.Not.Null);
      bool oldPlayerUpdates = (bool)feature.Invoke(settings, new object[] { featureName });
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "InputService requires an isolated scene with no PlayerInput.");
      Keyboard keyboard = null;
      InputActionAsset asset = null;
      InputRoleDefinition role = null;
      InputPressActivation activation = null;
      InputContextProfile profile = null;
      InputActionReference reference = null;
      InputService source = null;
      ContextualInputCoordinator coordinator = null;
      IInputContextLease lease = null;
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(featureName, true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = asset.AddActionMap("UI");
        var authored = map.AddAction("Next", InputActionType.Button, "<Keyboard>/e");
        _ = authored.id;
        reference = InputActionReference.Create(authored);
        role = ScriptableObject.CreateInstance<InputRoleDefinition>();
        var roleObject = new SerializedObject(role);
        roleObject.FindProperty("stableGuid").stringValue = Guid.NewGuid().ToString("D");
        roleObject.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(role.TryGetId(out var roleId), Is.True);
        activation = ScriptableObject.CreateInstance<InputPressActivation>();
        profile = ScriptableObject.CreateInstance<InputContextProfile>();
        var data = new SerializedObject(profile);
        var bindings = data.FindProperty("bindings");
        bindings.arraySize = 1;
        var binding = bindings.GetArrayElementAtIndex(0);
        binding.FindPropertyRelative("stableGestureGuid").stringValue = Guid.NewGuid().ToString("D");
        binding.FindPropertyRelative("role").objectReferenceValue = role;
        binding.FindPropertyRelative("action").objectReferenceValue = reference;
        binding.FindPropertyRelative("activation").objectReferenceValue = activation;
        data.ApplyModifiedPropertiesWithoutUndo();
        source = new InputService();
        source.Initialize(asset);
        source.RuntimeActions.devices = new InputDevice[] { keyboard };
        Assert.That(profile.TryResolve(source, roleId, out var resolved), Is.True);
        Assert.That(resolved.Action, Is.SameAs(source.RuntimeActions.FindAction(authored.id)));
        Assert.That(resolved.Activation, Is.SameAs(activation));
        int performed = 0, invoked = 0;
        resolved.Action.performed += _ => performed++;
        source.Enable();
        coordinator = new ContextualInputCoordinator(source);
        var target = new object();
        var command = InputCommand.Create<object>(new InputCommandId(Guid.NewGuid()), target,
          new InputCommandState(true, true), (actual, origin, cancellation) =>
          {
            Assert.That(actual, Is.SameAs(target));
            invoked++;
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(roleId, resolved.Action, command, resolved.Gesture, resolved.Activation);
        var spec = new InputContextSpec(target, new InputContextId(Guid.NewGuid()), 10, false, true, new[] { claim });
        Assert.DoesNotThrow(() => lease = coordinator.Register(spec), "An authored Press policy must be accepted by the real coordinator.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E)); InputSystem.Update();
        Assert.That(performed, Is.EqualTo(1), "The real runtime action must observe the first press.");
        Assert.That(invoked, Is.EqualTo(1), "Press invokes immediately.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E)); InputSystem.Update();
        Assert.That(invoked, Is.EqualTo(1), "A held control does not invoke again.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
        Assert.That(invoked, Is.EqualTo(1), "Release does not invoke Press.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E)); InputSystem.Update();
        Assert.That(performed, Is.EqualTo(2));
        Assert.That(invoked, Is.EqualTo(2), "A fresh press invokes again.");
      }
      finally
      {
        lease?.Dispose(); coordinator?.Dispose(); source?.Dispose();
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
        settings.SetInternalFeatureFlag(featureName, oldPlayerUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
        if (reference != null) Object.DestroyImmediate(reference);
        if (profile != null) Object.DestroyImmediate(profile);
        if (activation != null) Object.DestroyImmediate(activation);
        if (role != null) Object.DestroyImmediate(role);
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }
  }
}
