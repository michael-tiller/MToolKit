using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Bootstrapper = MToolKit.Runtime.Bootstrapper.Bootstrapper;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // Actual MonoBehaviour lifecycle in an isolated PlayMode scene; not production startup evidence.
  public sealed class BootstrapperTeardownPlayModeTests
  {
    private const string SceneKey = "MToolKit.Tests.BootstrapperTeardown.PreviousScenes";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [Serializable] private sealed class SavedScenes { public SavedScene[] scenes; public string startScene; }
    [Serializable] private sealed class SavedScene { public string path; public bool loaded, active; }

    [UnityTest]
    public IEnumerator DestroyingActiveBootstrapperRetiresItsActionAndExactObserver()
    {
      PrepareEmptyPlayMode();
      yield return new EnterPlayMode();
      GameObject host = null;
      InputActionAsset authored = null;
      try
      {
        BootstrapperLifecycleProbe.EnabledCount = 0;
        BootstrapperLifecycleProbe.DestroyedCount = 0;
        authored = ScriptableObject.CreateInstance<InputActionAsset>();
        var action = authored.AddActionMap("UI").AddAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
        _ = action.id;
        host = new GameObject("active isolated bootstrap teardown");
        host.AddComponent<BootstrapperLifecycleProbe>();
        var component = host.AddComponent<Bootstrapper>();
        // Disable only the Bootstrapper before the first frame so its unrelated
        // Start cannot initiate localization, preload, or scene transitions.
        // The host remains active for the real Unity OnDestroy lifecycle below.
        component.enabled = false;
        Assert.That(component.enabled, Is.False, "The bootstrap startup must remain disabled.");
        Assert.That(host.activeInHierarchy, Is.True, "The lifecycle probe host must remain active.");
        Assert.That(BootstrapperLifecycleProbe.EnabledCount, Is.EqualTo(1), "Unity must actually deliver OnEnable to the probe.");
        typeof(Bootstrapper).GetField("inputActionAsset", Private).SetValue(component, authored);
        var initialize = typeof(Bootstrapper).GetMethod("InitializeInputSystem", Private);
        Assert.That(initialize, Is.Not.Null); initialize.Invoke(component, null);
        Assert.That(typeof(Bootstrapper).GetField("anyKeyAction", Private).GetValue(component), Is.SameAs(action),
          "The synthetic asset stays foreign to any pre-existing project execution source.");
        Assert.That(action.enabled, Is.True, "The component must really own the action before destruction.");
        var observation = typeof(Bootstrapper).GetField("inputSourceObservation", Private).GetValue(component);
        Assert.That(observation, Is.Not.Null, "The component must have a scoped source observer.");
        var active = observation.GetType().GetProperty("Active", Private);
        Assert.That(active, Is.Not.Null); Assert.That((bool)active.GetValue(observation), Is.True);
        Object.Destroy(host);
        yield return null;
        Assert.That(BootstrapperLifecycleProbe.DestroyedCount, Is.EqualTo(1), "Unity must actually deliver OnDestroy on this active GameObject.");
        Assert.That((bool)active.GetValue(observation), Is.False, "The exact source observer must be retired by real destruction.");
        Assert.That(action.enabled, Is.False, "Real component destruction must retire its standalone action lease.");
      }
      finally
      {
        if (host != null) Object.Destroy(host);
        if (authored != null) { authored.Disable(); Object.Destroy(authored); }
      }
    }

    [UnityTest]
    public IEnumerator DestroyingLiveComponentRetiresOnlyItsLeaseAndKeepsNewDesiredState()
    {
      PrepareEmptyPlayMode();
      yield return new EnterPlayMode();
      var authored = ScriptableObject.CreateInstance<InputActionAsset>();
      using var source = new InputService();
      GameObject host = null;
      try
      {
        var action = authored.AddActionMap("UI").AddAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
        _ = action.id;
        source.Initialize(authored);
        var runtime = source.RuntimeActions.FindAction("UI/AnyKey", true);
        host = new GameObject("active bootstrap teardown");
        var component = host.AddComponent<Bootstrapper>();
        component.enabled = false;
        typeof(Bootstrapper).GetField("inputActionAsset", Private).SetValue(component, authored);
        typeof(Bootstrapper).GetMethod("InitializeInputWithSource", Private).Invoke(component, new object[] { source });
        Assert.That(runtime.enabled, Is.True, "The component lease enables its execution action.");
        source.Ownership.SetDesiredAction(runtime, true);
        Object.Destroy(host);
        yield return null;
        Assert.That(runtime.enabled, Is.True, "A newer independent desired state survives real component destruction.");
        source.Ownership.SetDesiredAction(runtime, false);
        Assert.That(runtime.enabled, Is.False,
          "Real destruction must have retired the component lease, allowing the independent state to change.");
      }
      finally
      {
        if (host != null) Object.Destroy(host);
        source.Dispose();
        Object.Destroy(authored);
      }
    }

    private static void PrepareEmptyPlayMode()
    {
      if (Application.isPlaying || !string.IsNullOrEmpty(SessionState.GetString(SceneKey, string.Empty)))
        throw new InvalidOperationException("The teardown test requires an unused EditMode fixture.");
      for (int i = 0; i < SceneManager.sceneCount; i++)
        if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Preserve unsaved scenes.");
      var state = new SavedScenes
      {
        scenes = EditorSceneManager.GetSceneManagerSetup().Select(value => new SavedScene
          { path = value.path, loaded = value.isLoaded, active = value.isActive }).ToArray(),
        startScene = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene)
      };
      SessionState.SetString(SceneKey, JsonUtility.ToJson(state));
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

  public sealed class BootstrapperLifecycleProbe : MonoBehaviour
  {
    public static int EnabledCount, DestroyedCount;
    private void OnEnable() => EnabledCount++;
    private void OnDestroy() => DestroyedCount++;
  }
}
