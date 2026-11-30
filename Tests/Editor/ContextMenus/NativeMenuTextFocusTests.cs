using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MToolKit.ContextMenus;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Presentation;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenuIsolation
{
  public sealed class NativeMenuTextFocusTests
  {
    [UnityTearDown]
    public IEnumerator RestoreScenes() => MenuIsolatedSceneFixture.Restore();

    [UnityTest]
    public IEnumerator FocusedMenuTextReceivesKeysBeforeContextualCommands()
    {
      MenuIsolatedSceneFixture.Prepare();
      yield return new EnterPlayMode();
      yield return Exercise();
    }

    private static IEnumerator Exercise()
    {
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      const string feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      bool oldUpdates = (bool)query.Invoke(settings, new object[] { feature });
      var oldKeyboard = Keyboard.current;
      var oldEvents = EventSystem.current;
      var activeInputField = typeof(InputService).GetField("activeInstance", BindingFlags.Static | BindingFlags.NonPublic);
      Assert.That(activeInputField, Is.Not.Null);
      var oldActiveInput = activeInputField.GetValue(null);
      var owned = new List<Object>();
      Keyboard keyboard = null;
      InputService source = null;
      ContextualInputCoordinator coordinator = null;
      NativeUiInputBoundary boundary = null;
      NativeTextFocusViewInstaller installer = null;
      ContextMenuHostService host = null;
      IDisposable watch = null, cancelLease = null;
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(feature, true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        var asset = ScriptableObject.CreateInstance<InputActionAsset>(); owned.Add(asset);
        var ui = asset.AddActionMap("UI");
        var submit = ui.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        var back = ui.AddAction("Back", InputActionType.Button, "<Keyboard>/escape");
        var auxiliary = ui.AddAction("Auxiliary", InputActionType.Button, "<Keyboard>/q");
        source = new InputService(); source.Initialize(asset);
        source.RuntimeActions.devices = new InputDevice[] { keyboard };
        source.RuntimeActions.FindActionMap("UI", true).Enable();
        Assert.That(activeInputField.GetValue(null), Is.SameAs(oldActiveInput), "The test must not replace the bootstrap input owner.");
        coordinator = new ContextualInputCoordinator(source);
        installer = new NativeTextFocusViewInstaller(coordinator);

        var eventObject = new GameObject("menu native event system", typeof(EventSystem)); owned.Add(eventObject);
        var events = eventObject.GetComponent<EventSystem>(); EventSystem.current = events;
        var module = eventObject.AddComponent<InputSystemUIInputModule>();
        var submitRef = InputActionReference.Create(submit); owned.Add(submitRef);
        var backRef = InputActionReference.Create(back); owned.Add(backRef);
        module.submit = submitRef; module.cancel = backRef;
        boundary = new NativeUiInputBoundary(events, module, source);
        watch = ((IContextualActionOwnershipWatch)coordinator).ObserveOwnedAction(back, claimed =>
        {
          if (claimed) cancelLease ??= boundary.AcquireNavigationOwnership(NativeUiNavigationOperations.Cancel);
          else { cancelLease?.Dispose(); cancelLease = null; }
        });

        var roleProfile = ScriptableObject.CreateInstance<InputContextProfile>(); owned.Add(roleProfile);
        var press = ScriptableObject.CreateInstance<InputPressActivation>(); owned.Add(press);
        var data = new SerializedObject(roleProfile); var bindings = data.FindProperty("bindings"); bindings.arraySize = 3;
        void Bind(int index, InputRoleId roleId, InputAction action)
        {
          var role = ScriptableObject.CreateInstance<InputRoleDefinition>(); owned.Add(role);
          var roleData = new SerializedObject(role); roleData.FindProperty("stableGuid").stringValue = roleId.Value.ToString("D"); roleData.ApplyModifiedPropertiesWithoutUndo();
          var reference = InputActionReference.Create(action); owned.Add(reference);
          var binding = bindings.GetArrayElementAtIndex(index);
          binding.FindPropertyRelative("stableGestureGuid").stringValue = Guid.NewGuid().ToString("D");
          binding.FindPropertyRelative("role").objectReferenceValue = role;
          binding.FindPropertyRelative("action").objectReferenceValue = reference;
          binding.FindPropertyRelative("activation").objectReferenceValue = press;
        }
        Bind(0, InputStandardRoles.Submit, submit); Bind(1, InputStandardRoles.Back, back); Bind(2, InputStandardRoles.Auxiliary, auxiliary);
        data.ApplyModifiedPropertiesWithoutUndo();

        var canvasObject = new GameObject("menu native canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster)); owned.Add(canvasObject);
        var canvas = canvasObject.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var prefab = new GameObject("menu native presenter", typeof(RectTransform), typeof(ListMenuPresenter)); owned.Add(prefab);
        var fieldObject = new GameObject("field", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(MenuNativeTextProbe));
        fieldObject.transform.SetParent(prefab.transform, false);
        var rect = (RectTransform)fieldObject.transform; rect.sizeDelta = new Vector2(320, 80);
        var textObject = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI)); textObject.transform.SetParent(fieldObject.transform, false);
        var text = textObject.GetComponent<TextMeshProUGUI>(); text.font = TMP_Settings.defaultFontAsset;
        Assert.That(text.font, Is.Not.Null, "TMP fixture requires the installed default font.");
        var fieldTemplate = fieldObject.GetComponent<TMP_InputField>();
        fieldTemplate.textViewport = rect; fieldTemplate.textComponent = text; fieldTemplate.targetGraphic = fieldObject.GetComponent<Image>();
        var controlObject = Object.Instantiate(fieldObject, canvas.transform, false);
        var controlField = controlObject.GetComponent<TMP_InputField>();
        for (int i = 0; i < 4; i++) yield return null;
        Assert.That(events.currentInputModule, Is.SameAs(module));
        events.SetSelectedGameObject(controlObject); controlField.ActivateInputField();
        for (int i = 0; i < 5 && !controlField.isFocused; i++) yield return null;
        Assert.That(controlField.isFocused, Is.True, "The positive-control TMP field must acquire focus.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q));
        for (int i = 0; i < 3; i++) yield return null;
        // Headless batch does not deliver OS IMGUI text events. Feed TMP's real
        // text processor while the virtual keyboard exercises Input System routing.
        controlField.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Q, character = 'q' });
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(controlField.text, Is.EqualTo("q"), "The native field must accept the virtual keyboard before opening a menu.");
        var controlProbe = controlObject.GetComponent<MenuNativeTextProbe>();
        Assert.That(module.cancel, Is.Not.Null, "The positive-control native Cancel action must be attached.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape)); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(controlProbe.Cancels, Is.EqualTo(1), "The real native module must deliver Cancel before opening the menu.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); for (int i = 0; i < 3; i++) yield return null;
        events.SetSelectedGameObject(null); Object.Destroy(controlObject); for (int i = 0; i < 3; i++) yield return null;
        var profile = ScriptableObject.CreateInstance<MenuProfile>(); owned.Add(profile);
        profile.PresenterPrefab = prefab; profile.ContextInputProfile = roleProfile;
        var config = ScriptableObject.CreateInstance<MenuHostConfig>(); owned.Add(config); config.DefaultProfile = profile;
        int primary = 0, secondary = 0;
        var aux = new MenuAction("aux", new MenuLabel("Aux"), new MenuCommandBehavior(_ => secondary++, MenuActionOutcome.Keep));
        var leaf = new MenuAction("leaf", new MenuLabel("Leaf"), new MenuCommandBehavior(_ => primary++, MenuActionOutcome.Keep), secondaryActions: new[] { aux });
        host = new ContextMenuHostService(config, actions: source, focusInstaller: installer, coordinator: coordinator);
        host.OpenAsync(new MenuOpenRequest(new[] { leaf }, new MenuContext(), canvas, Vector2.zero)).GetAwaiter().GetResult();
        Assert.That(host.IsOpen, Is.True);
        var field = host.Presenter.Root.GetComponentInChildren<TMP_InputField>(true);
        var probe = field.GetComponent<MenuNativeTextProbe>();
        for (int i = 0; i < 4; i++) yield return null;
        Assert.That(events.currentInputModule, Is.SameAs(module));

        events.SetSelectedGameObject(field.gameObject); field.ActivateInputField();
        for (int i = 0; i < 5 && !field.isFocused; i++) yield return null;
        Assert.That(field.isFocused, Is.True, "The actual TMP field must acquire focus.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q));
        for (int i = 0; i < 3; i++) yield return null;
        field.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Q, character = 'q' });
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(secondary, Is.Zero, "Typing must not invoke the contextual auxiliary command.");
        Assert.That(primary, Is.Zero);
        Assert.That(field.text, Is.EqualTo("q"), "The focused menu field must accept the same virtual input as the positive control.");
        Assert.That(events.sendNavigationEvents, Is.True, "Focused native text must receive native navigation after the neutral fence.");
        var independentCapture = boundary.AcquireNavigationOwnership();
        Assert.That(events.sendNavigationEvents, Is.False, "Independent capture must remain exclusive even while text has focus.");
        independentCapture.Dispose();
        for (int i = 0; i < 4; i++) yield return null;
        Assert.That(events.sendNavigationEvents, Is.True, "Text focus resumes only after independent capture is released and rearmed.");

        Assert.That(module.cancel, Is.Not.Null, "Text focus must yield the native Cancel action before its delivery is checked.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape)); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(probe.Cancels, Is.EqualTo(1), "Focused field must receive native Cancel exactly once.");
        Assert.That(host.IsOpen, Is.True); Assert.That(primary, Is.Zero);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); for (int i = 0; i < 4; i++) yield return null;
        events.SetSelectedGameObject(field.gameObject); field.ActivateInputField(); for (int i = 0; i < 4; i++) yield return null;
        Assert.That(field.isFocused, Is.True);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter)); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(probe.Submits, Is.EqualTo(1), "Focused field must receive native Submit exactly once.");
        Assert.That(primary, Is.Zero); Assert.That(host.IsOpen, Is.True);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState()); for (int i = 0; i < 4; i++) yield return null;
        events.SetSelectedGameObject(null); for (int i = 0; i < 4; i++) yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q)); for (int i = 0; i < 3; i++) yield return null;
        Assert.That(secondary, Is.EqualTo(1), "The menu receives a fresh shortcut after focus leaves the field.");
      }
      finally
      {
        host?.Dispose(); watch?.Dispose(); cancelLease?.Dispose(); boundary?.Dispose(); installer?.Dispose(); coordinator?.Dispose(); source?.Dispose();
        bool preservedActiveInput = ReferenceEquals(activeInputField.GetValue(null), oldActiveInput);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        if (oldEvents != null) EventSystem.current = oldEvents;
        foreach (var item in owned) if (item != null) Object.Destroy(item);
        settings.SetInternalFeatureFlag(feature, oldUpdates); settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
        Assert.That(preservedActiveInput, Is.True, "The test must preserve the bootstrap input owner.");
      }
    }
  }

  /// <summary>Test-only scene lease tied to the exact saved fixture state across domain reloads.</summary>
  internal static class MenuIsolatedSceneFixture
  {
    private const string SceneKey = "MToolKit.Tests.DirectGesture.PreviousScenes";
    private const string OwnerKey = "MToolKit.Tests.MenuIsolation.OwnedSceneSnapshot";
    private static Type FixtureType => Type.GetType("MToolKit.Tests.Editor.Runtime.Input.InputDirectGestureNativeTests, MToolKit.Tests.Editor", true);

    public static void Prepare()
    {
      var preflight = Type.GetType("MToolKit.Tests.Editor.Runtime.Input.PlayerPrefsIsolationPreflight, MToolKit.Tests.Editor", true);
      preflight.GetMethod("Require", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
      if (!string.IsNullOrEmpty(SessionState.GetString(OwnerKey, string.Empty)) ||
          !string.IsNullOrEmpty(SessionState.GetString(SceneKey, string.Empty)))
        throw new InvalidOperationException("An existing scene fixture lease must be preserved.");
      var setup = FixtureType.GetMethod("PrepareEmptyPlayMode", BindingFlags.Static | BindingFlags.NonPublic);
      if (setup == null) throw new InvalidOperationException("The shared isolated scene setup is unavailable.");
      setup.Invoke(null, null);
      var snapshot = SessionState.GetString(SceneKey, string.Empty);
      if (string.IsNullOrEmpty(snapshot)) throw new InvalidOperationException("The scene fixture did not record its snapshot.");
      SessionState.SetString(OwnerKey, snapshot);
    }

    public static IEnumerator Restore()
    {
      var owned = SessionState.GetString(OwnerKey, string.Empty);
      if (string.IsNullOrEmpty(owned)) yield break;
      if (!string.Equals(owned, SessionState.GetString(SceneKey, string.Empty), StringComparison.Ordinal))
        throw new InvalidOperationException("The owned scene snapshot changed; preserve it for recovery.");
      var fixture = Activator.CreateInstance(FixtureType);
      var restore = (IEnumerator)FixtureType.GetMethod("RestoreScenes").Invoke(fixture, null);
      while (restore.MoveNext()) yield return restore.Current;
      SessionState.EraseString(OwnerKey);
    }
  }

  public sealed class MenuIsolatedSceneFixtureTests
  {
    private const string SceneKey = "MToolKit.Tests.DirectGesture.PreviousScenes";
    private const string OwnerKey = "MToolKit.Tests.MenuIsolation.OwnedSceneSnapshot";

    [TestCase(false)]
    [TestCase(true)]
    public void RestorePreservesUnownedOrChangedSceneSnapshot(bool changedOwner)
    {
      Assert.That(SessionState.GetString(SceneKey, string.Empty), Is.Empty, "An existing scene fixture must be preserved.");
      Assert.That(SessionState.GetString(OwnerKey, string.Empty), Is.Empty, "An existing menu fixture must be preserved.");
      string foreign = "foreign-" + Guid.NewGuid().ToString("N");
      string owner = "owner-" + Guid.NewGuid().ToString("N");
      SessionState.SetString(SceneKey, foreign);
      if (changedOwner) SessionState.SetString(OwnerKey, owner);
      try
      {
        var restore = MenuIsolatedSceneFixture.Restore();
        if (changedOwner) Assert.Throws<InvalidOperationException>(() => restore.MoveNext());
        else Assert.That(restore.MoveNext(), Is.False);
        Assert.That(SessionState.GetString(SceneKey, string.Empty), Is.EqualTo(foreign));
        if (changedOwner) Assert.That(SessionState.GetString(OwnerKey, string.Empty), Is.EqualTo(owner));
      }
      finally
      {
        if (SessionState.GetString(SceneKey, string.Empty) == foreign) SessionState.EraseString(SceneKey);
        if (SessionState.GetString(OwnerKey, string.Empty) == owner) SessionState.EraseString(OwnerKey);
      }
    }
  }

  public sealed class MenuNativeTextProbe : MonoBehaviour, ICancelHandler, ISubmitHandler
  {
    public int Cancels, Submits;
    public void OnCancel(BaseEventData eventData) => Cancels++;
    public void OnSubmit(BaseEventData eventData) => Submits++;
  }
}
