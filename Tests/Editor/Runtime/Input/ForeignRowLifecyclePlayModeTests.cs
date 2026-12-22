using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using MToolKit.Runtime.Components;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class ForeignRowLifecyclePlayModeTests
  {
    private const string SceneKey = "MToolKit.ForeignRowLifecyclePlayModeTests.Scenes";
    [Serializable] private sealed class SavedScene { public string path; public bool loaded; public bool active; }
    [Serializable] private sealed class SavedScenes { public SavedScene[] scenes; public string startScene; }

    [UnityTest]
    public IEnumerator RealLifecycleRetiresAndRestoresExactForeignActionSubscription()
    {
      PrepareEmptyPlayMode();
      yield return new EnterPlayMode();
      Assert.That(Application.isPlaying, Is.True);
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "The fixture must not alter another PlayerInput.");
      var previousKeyboard = Keyboard.current;
      Keyboard keyboard = null;
      InputActionAsset owned = null, foreign = null;
      InputRebinderService rebinder = null;
      InputPromptService prompts = null;
      GameObject root = null;
      try
      {
        keyboard = InputSystem.AddDevice<Keyboard>();
        owned = ScriptableObject.CreateInstance<InputActionAsset>();
        var original = owned.AddActionMap("UI").AddAction("Next", InputActionType.Button, "<Keyboard>/q");
        _ = original.id;
        foreign = InputActionAsset.FromJson(owned.ToJson());
        var foreignAction = foreign.FindAction(original.id);
        Assert.That(foreignAction, Is.Not.Null);
        Assert.That(foreignAction.id, Is.EqualTo(original.id));
        Assert.That(foreignAction, Is.Not.SameAs(original));
        rebinder = new InputRebinderService();
        var localizer = new CountingLocalizer();
        prompts = new InputPromptService(actions: owned, localizer: localizer);
        root = new GameObject("Foreign row lifecycle fixture");
        var row = root.AddComponent<BindingComponentElement>();
        AddButton(root, row, "ButtonPrimary");
        AddButton(root, row, "ButtonSecondary");
        AddButton(root, row, "ButtonGamepad");
        var text = new GameObject("TextPrimary", typeof(RectTransform), typeof(TextMeshProUGUI));
        text.transform.SetParent(root.transform, false);
        SetBacking(row, "TextPrimary", text.GetComponent<TextMeshProUGUI>());
        var component = new CompositeBindingHelper.BindingComponent { Action = foreignAction, Name = "Next", DisplayName = "Next" };
        component.Slots.Add(new CompositeBindingHelper.BindingSlot { BindingIndex = 0, Binding = foreignAction.bindings[0] });
        row.Initialize(component, rebinder, prompts);
        var field = typeof(BindingComponentElement).GetField("bindingDisplaySubscription", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null);
        Assert.That(field.GetValue(row), Is.Not.Null, "The enabled row actually attached its foreign binding observer.");
        Assert.That(row.TextPrimary.text, Does.StartWith("localized-"));
        row.TextPrimary.text = "unchanged";
        rebinder.OnBindingChanged.OnNext((original, 0, "<Keyboard>/q"));
        Assert.That(row.TextPrimary.text, Is.EqualTo("unchanged"), "An unrelated same-GUID action must not refresh the row.");
        int before = localizer.Calls;
        rebinder.OnBindingChanged.OnNext((foreignAction, 0, "<Keyboard>/q"));
        int refreshCalls = localizer.Calls - before;
        Assert.That(refreshCalls, Is.GreaterThan(0), "A matching notification invokes the injected localizer.");
        Assert.That(row.TextPrimary.text, Does.StartWith("localized-"));
        root.SetActive(false);
        Assert.That(field.GetValue(row), Is.Null, "Actual Unity OnDisable retired the subscription.");
        row.TextPrimary.text = "disabled";
        before = localizer.Calls;
        rebinder.OnBindingChanged.OnNext((foreignAction, 0, "<Keyboard>/q"));
        Assert.That(localizer.Calls, Is.EqualTo(before));
        Assert.That(row.TextPrimary.text, Is.EqualTo("disabled"));
        root.SetActive(true);
        Assert.That(field.GetValue(row), Is.Not.Null, "Actual Unity OnEnable attached a new subscription.");
        Assert.That(row.TextPrimary.text, Does.StartWith("localized-"));
        before = localizer.Calls;
        rebinder.OnBindingChanged.OnNext((foreignAction, 0, "<Keyboard>/q"));
        Assert.That(localizer.Calls - before, Is.EqualTo(refreshCalls));
        root.SetActive(false);
        Assert.That(field.GetValue(row), Is.Null);
        root.SetActive(true);
        Assert.That(field.GetValue(row), Is.Not.Null);
        before = localizer.Calls;
        rebinder.OnBindingChanged.OnNext((foreignAction, 0, "<Keyboard>/q"));
        Assert.That(localizer.Calls - before, Is.EqualTo(refreshCalls), "Repeated transitions do not accumulate subscriptions.");
      }
      finally
      {
        if (root != null) Object.DestroyImmediate(root);
        prompts?.Dispose();
        rebinder?.Dispose();
        if (foreign != null) Object.DestroyImmediate(foreign);
        if (owned != null) Object.DestroyImmediate(owned);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
      }
    }

    [UnityTest]
    public IEnumerator DestroyedRealRowCancelsItsCaptureThroughUnityLifecycle()
    {
      PrepareEmptyPlayMode();
      yield return new EnterPlayMode();
      Assert.That(Application.isPlaying, Is.True);
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
      var oldKeyboard = Keyboard.current;
      Keyboard keyboard = null;
      InputActionAsset asset = null;
      InputRebinderService rebinder = null;
      BindingComponentElement row = null;
      GameObject root = null;
      IDisposable completion = null;
      try
      {
        keyboard = InputSystem.AddDevice<Keyboard>();
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        var action = asset.AddActionMap("UI").AddAction("Next", InputActionType.Button, "<Keyboard>/q");
        asset.devices = new InputDevice[] { keyboard };
        rebinder = new InputRebinderService();
        root = new GameObject("Scoped row capture lifecycle");
        row = root.AddComponent<BindingComponentElement>();
        AddButton(root, row, "ButtonPrimary");
        AddButton(root, row, "ButtonSecondary");
        AddButton(root, row, "ButtonGamepad");
        var component = new CompositeBindingHelper.BindingComponent { Action = action, Name = "Next", DisplayName = "Next" };
        component.Slots.Add(new CompositeBindingHelper.BindingSlot { BindingIndex = 0, Binding = action.bindings[0] });
        row.Initialize(component, rebinder);
        var start = typeof(BindingComponentElement).GetMethod("PerformInteractiveRebind", BindingFlags.Instance | BindingFlags.NonPublic);
        var captureField = typeof(BindingComponentElement).GetField("rebindingCapture", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(start, Is.Not.Null);
        Assert.That(captureField, Is.Not.Null);
        int cancelled = 0;
        completion = rebinder.OnRebindingCompleted.Subscribe(value => { if (!value.completed) cancelled++; });
        start.Invoke(row, new object[] { action, 0 });
        Assert.That(rebinder.IsRebinding, Is.True, "The real row must have started its capture.");
        Assert.That(captureField.GetValue(row), Is.Not.Null, "The row must retain its own generation before destruction.");
        Object.Destroy(root);
        yield return null;
        Assert.That(root == null, Is.True, "Unity must actually destroy the row and deliver its lifecycle.");
        Assert.That(rebinder.IsRebinding, Is.False, "Row lifecycle retires the owned capture.");
        Assert.That(cancelled, Is.EqualTo(1));
        Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      }
      finally
      {
        // If a failing lifecycle left a capture behind, detach the dead row's UI
        // callback before retiring it so cleanup cannot mask the first assertion.
        if (!ReferenceEquals(row, null) && rebinder != null && rebinder.IsRebinding)
        {
          const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
          var capture = typeof(BindingComponentElement).GetField("rebindingCapture", flags)?.GetValue(row) as IInputRebindingCapture;
          var handler = typeof(BindingComponentElement).GetField("rebindingCompleted", flags)?.GetValue(row) as Action<bool>;
          if (capture != null && handler != null) capture.Completed -= handler;
          rebinder.CancelRebinding();
        }
        completion?.Dispose();
        if (root != null) Object.DestroyImmediate(root);
        rebinder?.Dispose();
        if (asset != null) Object.DestroyImmediate(asset);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
      }
    }
    private static void SetBacking(object target, string property, object value)
    {
      var field = target.GetType().GetField("<" + property + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(field, Is.Not.Null);
      field.SetValue(target, value);
    }
    private static void AddButton(GameObject root, BindingComponentElement row, string name)
    {
      var button = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
      button.GetComponent<Button>().targetGraphic = button.GetComponent<Image>();
      button.transform.SetParent(root.transform, false);
      SetBacking(row, name, button.GetComponent<Button>());
    }
    private sealed class CountingLocalizer : IInputPromptLocalizer
    {
      internal int Calls;
      public string GetName(string key, string fallback) { Calls++; return "localized-" + fallback; }
    }
    private static void PrepareEmptyPlayMode()
    {
      if (Application.isPlaying || !string.IsNullOrEmpty(SessionState.GetString(SceneKey, string.Empty)))
        throw new InvalidOperationException("The lifecycle test needs an unused EditMode fixture.");
      for (int i = 0; i < SceneManager.sceneCount; i++)
        if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Preserve unsaved scenes.");
      var saved = new SavedScenes
      {
        scenes = EditorSceneManager.GetSceneManagerSetup().Select(value => new SavedScene
          { path = value.path, loaded = value.isLoaded, active = value.isActive }).ToArray(),
        startScene = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene)
      };
      SessionState.SetString(SceneKey, JsonUtility.ToJson(saved));
      EditorSceneManager.playModeStartScene = null;
      EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
    }
    [UnityTearDown]
    public IEnumerator RestoreScenes()
    {
      var saved = SessionState.GetString(SceneKey, string.Empty);
      if (string.IsNullOrEmpty(saved)) yield break;
      try { if (Application.isPlaying) yield return new ExitPlayMode(); }
      finally
      {
        var state = JsonUtility.FromJson<SavedScenes>(saved);
        if (state.scenes != null && state.scenes.Length != 0)
          EditorSceneManager.RestoreSceneManagerSetup(state.scenes.Select(value => new SceneSetup
            { path = value.path, isLoaded = value.loaded, isActive = value.active }).ToArray());
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(state.startScene) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(state.startScene);
        SessionState.EraseString(SceneKey);
      }
    }
  }
}
