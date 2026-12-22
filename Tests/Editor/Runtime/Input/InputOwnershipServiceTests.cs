using System.Reflection;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputOwnershipServiceTests
  {
    [Test]
    public void TrackedPhysicalControlSurvivesNestedOwnershipAndDeviceLossUntilNeutral()
    {
      const string featureName = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      var oldMouse = Mouse.current;
      var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(feature, Is.Not.Null);
      bool oldUpdates = (bool)feature.Invoke(settings, new object[] { featureName });
      Mouse mouse = null;
      var ownership = new InputOwnershipService();
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(featureName, true);
        mouse = InputSystem.AddDevice<Mouse>();
        var control = mouse.rightButton;
        var first = ownership.TrackGameplayControl(control);
        var second = ownership.TrackGameplayControl(control);
        Assert.That(ownership.IsGameplayControlEligible(control), Is.True);
        var outer = ownership.AcquireModal();
        InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right)); InputSystem.Update();
        Assert.That(control.isPressed, Is.True);
        var inner = ownership.AcquireModal();
        first.Dispose(); first.Dispose();
        outer.Dispose();
        Assert.That(ownership.IsGameplayControlEligible(control), Is.False);
        inner.Dispose();
        Assert.That(ownership.IsGameplayControlEligible(control), Is.False);
        InputSystem.RemoveDevice(mouse);
        Assert.That(ownership.IsGameplayControlEligible(control), Is.False);
        InputSystem.AddDevice(mouse);
        InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right)); InputSystem.Update();
        Assert.That(ownership.IsGameplayControlEligible(control), Is.False);
        InputSystem.QueueStateEvent(mouse, new MouseState()); InputSystem.Update();
        Assert.That(ownership.IsGameplayControlEligible(control), Is.True);
        second.Dispose(); second.Dispose();
        Assert.That(ownership.IsGameplayControlEligible(control), Is.False);
      }
      finally
      {
        ownership.Dispose();
        if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
        if (oldMouse != null && oldMouse.added) oldMouse.MakeCurrent();
        settings.SetInternalFeatureFlag(featureName, oldUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
      }
    }

    [Test]
    public void DisconnectedHeldDeviceDoesNotBlockOtherDeviceAndRequiresNeutralAfterReconnect()
    {
      const string featureName = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      var oldKeyboard = Keyboard.current;
      var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(feature, Is.Not.Null);
      bool oldUpdates = (bool)feature.Invoke(settings, new object[] { featureName });
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
      Keyboard first = null, second = null;
      InputActionAsset authored = null;
      InputService input = null;
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(featureName, true);
        first = InputSystem.AddDevice<Keyboard>();
        second = InputSystem.AddDevice<Keyboard>();
        authored = ScriptableObject.CreateInstance<InputActionAsset>();
        var action = authored.AddActionMap("Player").AddAction("Confirm", InputActionType.Button, "<Keyboard>/q");
        input = new InputService();
        input.Initialize(authored);
        input.RuntimeActions.devices = new InputDevice[] { first, second };
        var runtime = input.ResolveRuntimeAction(action);
        int calls = 0;
        runtime.performed += _ => calls++;
        input.Enable();
        input.Ownership.TrackGameplayAction(runtime);
        InputSystem.QueueStateEvent(first, new KeyboardState(Key.Q)); InputSystem.Update();
        Assert.That(calls, Is.EqualTo(1), "The first real execution action must perform.");
        var modal = input.Ownership.AcquireModal();
        Assert.That(runtime.enabled, Is.False);
        modal.Dispose();
        Assert.That(runtime.enabled, Is.False, "Held input remains fenced after the modal closes.");

        InputSystem.RemoveDevice(first);
        Assert.That(runtime.enabled, Is.True, "An absent device must not block the other device forever.");
        InputSystem.QueueStateEvent(second, new KeyboardState(Key.Q)); InputSystem.Update();
        Assert.That(calls, Is.EqualTo(2), "The remaining device can invoke the same action.");
        InputSystem.QueueStateEvent(second, new KeyboardState()); InputSystem.Update();

        InputSystem.AddDevice(first);
        input.RuntimeActions.devices = new InputDevice[] { first, second };
        InputSystem.QueueStateEvent(first, new KeyboardState(Key.Q)); InputSystem.Update();
        Assert.That(calls, Is.EqualTo(2), "Reconnect while still held cannot replay the old gesture.");
        InputSystem.QueueStateEvent(first, new KeyboardState()); InputSystem.Update();
        InputSystem.QueueStateEvent(first, new KeyboardState(Key.Q)); InputSystem.Update();
        Assert.That(calls, Is.EqualTo(3), "A real neutral edge followed by a fresh press rearms input.");
      }
      finally
      {
        input?.Dispose();
        if (first != null && first.added) InputSystem.RemoveDevice(first);
        if (second != null && second.added) InputSystem.RemoveDevice(second);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        settings.SetInternalFeatureFlag(featureName, oldUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
        if (authored != null) Object.DestroyImmediate(authored);
      }
    }
  }
}
