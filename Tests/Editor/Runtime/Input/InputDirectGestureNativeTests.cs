using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // Virtual devices and the native module exercise integration, not physical-device acceptance.
  public sealed class InputDirectGestureNativeTests
  {
    private const string SceneKey = "MToolKit.Tests.DirectGesture.PreviousScenes";
    [Serializable] private sealed class SavedScenes { public SavedScene[] scenes; public string startScene; }
    [Serializable] private sealed class SavedScene { public string path; public bool loaded, active; }

    [UnityTest] public IEnumerator MouseClickRequiresNativeConfirmation() => Exercise(false, false);
    [UnityTest] public IEnumerator MouseActionResetUpIsNotAReleaseCommit() => Exercise(false, true);
    [UnityTest] public IEnumerator TouchClickRequiresNativeConfirmation() => Exercise(true, false);
    [UnityTest] public IEnumerator TouchCancelledUpIsNotAReleaseCommit() => Exercise(true, true);

    private static IEnumerator Exercise(bool touch, bool cancelSecond)
    {
      PlayerPrefsIsolationPreflight.Require();
      PrepareEmptyPlayMode();
      yield return new EnterPlayMode();
      // The transition may reload the domain. Allocate the captured callbacks
      // and their fixture state only after entering PlayMode.
      yield return ExerciseInPlayMode(touch, cancelSecond);
    }

    private static IEnumerator ExerciseInPlayMode(bool touch, bool cancelSecond)
    {
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      const string feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(query, Is.Not.Null);
      bool oldUpdates = (bool)query.Invoke(settings, new object[] { feature });
      var oldMouse = Mouse.current;
      var oldTouchscreen = Touchscreen.current;
      var oldEvents = EventSystem.current;
      var activeInputField = typeof(InputService).GetField("activeInstance", BindingFlags.Static | BindingFlags.NonPublic);
      Assert.That(activeInputField, Is.Not.Null, "SETUP: locate the process-wide input owner before creating a fixture source.");
      var oldActiveInput = activeInputField.GetValue(null);
      Mouse mouse = null;
      Touchscreen touchscreen = null;
      GameObject root = null;
      InputActionAsset asset = null;
      InputService source = null;
      ContextualInputCoordinator coordinator = null;
      IInputContextLease lease = null;
      InputReleaseCommitActivation activation = null;
      InputPromptService prompts = null;
      ResolvedInputActionSet resolved = null;
      MouseTrace mouseTrace = null;
      var references = new List<InputActionReference>();
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(feature, true);
        mouse = InputSystem.AddDevice<Mouse>();
        touchscreen = InputSystem.AddDevice<Touchscreen>();
        mouseTrace = new MouseTrace(mouse);
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = asset.AddActionMap("UI");
        var point = map.AddAction("Point", InputActionType.PassThrough, expectedControlLayout: "Vector2");
        point.AddBinding("<Mouse>/position"); point.AddBinding("<Touchscreen>/touch*/position");
        var click = map.AddAction("Click", InputActionType.PassThrough, expectedControlLayout: "Button");
        click.AddBinding("<Mouse>/leftButton"); click.AddBinding("<Touchscreen>/touch*/press");
        var action = map.AddAction("Command", InputActionType.Button, "<Keyboard>/z");
        source = new InputService(); source.Initialize(asset);
        source.RuntimeActions.devices = new InputDevice[] { mouse, touchscreen };
        // The test owns this execution clone. Enabling only its map avoids replacing
        // InputService's process-wide active owner in the isolated PlayMode host.
        source.RuntimeActions.FindActionMap("UI", true).Enable();
        Assert.That(activeInputField.GetValue(null), Is.SameAs(oldActiveInput),
          "SETUP: enabling the owned clone must not replace an existing input owner.");
        var runtimePoint = source.ResolveRuntimeAction(point);
        var runtimeClick = source.ResolveRuntimeAction(click);
        int mousePressCallbacks = 0;
        int mouseReleaseCallbacks = 0;
        runtimeClick.performed += context =>
        {
          if (context.control.device == mouse)
          {
            var value = context.ReadValue<float>();
            mouseTrace.Mark("click callback value=" + value);
            if (value > 0.5f) mousePressCallbacks++;
            else mouseReleaseCallbacks++;
          }
        };
        coordinator = new ContextualInputCoordinator(source);
        var id = new InputCommandId(Guid.NewGuid());
        var target = new DirectGestureTarget();
        activation = ScriptableObject.CreateInstance<InputReleaseCommitActivation>();
        var command = InputCommand.Create(id, target, new InputCommandState(true, true),
          (actual, origin, token) =>
          {
            actual.Calls++; actual.LastOrigin = origin;
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, command,
          new InputGestureId(Guid.NewGuid()), activation);
        lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()), 10, false, true, new[] { claim }));
        if (cancelSecond)
        {
          prompts = new InputPromptService(actionSource: source, actions: source.RuntimeActions);
          resolved = new ResolvedInputActionSet(coordinator, lease, prompts);
        }

        root = new GameObject("Direct gesture canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var eventOwner = new GameObject("Direct gesture EventSystem", typeof(EventSystem));
        eventOwner.transform.SetParent(root.transform, false);
        var events = eventOwner.GetComponent<EventSystem>();
        EventSystem.current = events;
        var module = eventOwner.AddComponent<InputSystemUIInputModule>();
        module.actionsAsset = source.RuntimeActions;
        var pointRef = InputActionReference.Create(runtimePoint); references.Add(pointRef); module.point = pointRef;
        var clickRef = InputActionReference.Create(runtimeClick); references.Add(clickRef); module.leftClick = clickRef;
        var button = new GameObject("Direct target", typeof(RectTransform), typeof(Image), typeof(DirectNativeProbe), typeof(InputDirectGestureAdapter));
        button.transform.SetParent(root.transform, false);
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(200, 100);
        var probe = button.GetComponent<DirectNativeProbe>();
        button.GetComponent<InputDirectGestureAdapter>().Configure(new InputDirectGestureRouter(coordinator), lease, id);
        for (int i = 0; i < 3; i++) { Canvas.ForceUpdateCanvases(); yield return null; }
        Assert.That(events.currentInputModule, Is.SameAs(module));
        Assert.That(EventSystem.current, Is.SameAs(events), "SETUP: the owned EventSystem must be current.");
        Assert.That(module.point.action, Is.SameAs(runtimePoint), "SETUP: native pointing must use the execution clone.");
        Assert.That(module.leftClick.action, Is.SameAs(runtimeClick), "SETUP: native click must use the execution clone.");
        var position = new Vector2(Screen.width / 2f, Screen.height / 2f);
        var hits = new List<RaycastResult>();
        events.RaycastAll(new PointerEventData(events) { position = position }, hits);
        Assert.That(hits.Count, Is.GreaterThan(0), "SETUP: the actual native raycast must hit a target.");
        Assert.That(hits[0].gameObject, Is.SameAs(button), "SETUP: the owned direct target must be the first hit.");
        if (touch)
        {
          InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 1, position = position, phase = UnityEngine.InputSystem.TouchPhase.Began });
          InputSystem.Update();
          for (int i = 0; i < 2; i++) yield return null;
          Assert.That(probe.Downs, Is.EqualTo(1), "SETUP: the native module must deliver the touch down.");
          Assert.That(probe.DownDevice, Is.SameAs(touchscreen), "SETUP: the touch down must come from the owned touchscreen.");
          Assert.That(target.Calls, Is.Zero, "A release-commit command cannot invoke on touch down.");
          InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 1, position = position, phase = UnityEngine.InputSystem.TouchPhase.Ended });
          InputSystem.Update();
        }
        else
        {
          InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
          InputSystem.Update();
          for (int i = 0; i < 2; i++) yield return null;
          InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
          mouseTrace.Mark("queued press");
          // Input System updates are explicit: batch-mode frame yields alone do
          // not guarantee the queued virtual state has been consumed.
          InputSystem.Update();
          mouseTrace.Mark("manual update returned");
          Assert.That(mouse.leftButton.isPressed, Is.True, "SETUP: the owned mouse must accept the queued press.\n" + mouseTrace.Dump());
          Assert.That(mousePressCallbacks, Is.EqualTo(1), "SETUP: the execution clone must receive the owned mouse press.\n" + mouseTrace.Dump());
          mouseTrace.BeginHeldObservation();
          for (int i = 0; i < 2; i++)
          {
            yield return null;
            mouseTrace.Mark("resumed " + i + " downs=" + probe.Downs + " ups=" + probe.Ups + " clicks=" + probe.Clicks);
          }
          // Unity keeps distinct Editor and Dynamic state buffers. The coroutine
          // resumes in Editor updates, so observe held state in player updates.
          Assert.That(mouseTrace.DynamicHeldFrames, Is.GreaterThanOrEqualTo(2), "SETUP: the owned mouse must remain pressed across player frames.\n" + mouseTrace.Dump());
          Assert.That(mouseTrace.DynamicReleasedSamples, Is.Zero, "SETUP: no player update may see an early mouse release.\n" + mouseTrace.Dump());
          Assert.That(probe.Downs, Is.EqualTo(1), "SETUP: the native module must deliver the mouse down.\n" + mouseTrace.Dump());
          Assert.That(probe.DownDevice, Is.SameAs(mouse), "SETUP: the down must come from the owned mouse.");
          Assert.That(probe.DownButton, Is.EqualTo(PointerEventData.InputButton.Left), "SETUP: the native down must be the left button.");
          Assert.That(target.Calls, Is.Zero, "A release-commit command cannot invoke on mouse down.");
          int releasesBefore = mouseReleaseCallbacks;
          InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
          mouseTrace.EndHeldObservation();
          InputSystem.Update();
          Assert.That(InputState.currentUpdateType, Is.EqualTo(InputUpdateType.Dynamic), "SETUP: inspect release in the player input buffer.");
          Assert.That(mouse.leftButton.isPressed, Is.False, "SETUP: the owned mouse must accept the queued release.");
          Assert.That(mouseReleaseCallbacks, Is.EqualTo(releasesBefore + 1), "SETUP: the execution clone must receive the owned mouse release.");
        }
        for (int i = 0; i < 3; i++) yield return null;
        Assert.That(probe.Downs, Is.EqualTo(1), "The real EventSystem must dispatch the initial down.");
        Assert.That(probe.Ups, Is.EqualTo(1), "The real EventSystem must dispatch the initial up.");
        Assert.That(probe.Clicks, Is.EqualTo(1), "The native module must confirm the initial click.");
        int afterConfirmedClick = target.Calls;
        Assert.That(afterConfirmedClick, Is.EqualTo(1), "The confirmed initial native click invokes exactly once.");
        if (cancelSecond)
        {
          if (touch)
          {
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 2, position = position, phase = UnityEngine.InputSystem.TouchPhase.Began });
            InputSystem.Update();
            for (int i = 0; i < 2; i++) yield return null;
            Assert.That(probe.Downs, Is.EqualTo(2), "SETUP: the second contact must reach the native target.");
            Assert.That(resolved.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Pressed));
            InputSystem.QueueStateEvent(touchscreen, new TouchState { touchId = 2, position = position, phase = UnityEngine.InputSystem.TouchPhase.Canceled });
            InputSystem.Update();
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(probe.Downs, Is.EqualTo(2), "The cancellation scenario must begin on the native target.");
            Assert.That(probe.Ups, Is.EqualTo(2), "The native module must actually send the cancellation up.");
            Assert.That(probe.Clicks, Is.EqualTo(2), "SETUP: Unity emits a native click after this cancelled contact.");
            Assert.That(resolved.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Cancelled));
            Assert.That(resolved.Current.Single().ActivationState.Cancellation, Is.EqualTo(InputActivationCancellationReason.ExplicitCancel));
          }
          else
          {
            int pressesBefore = mousePressCallbacks;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            InputSystem.Update();
            Assert.That(mouse.leftButton.isPressed, Is.True, "SETUP: the second owned mouse press must be held in the player input buffer.");
            Assert.That(mousePressCallbacks, Is.EqualTo(pressesBefore + 1), "SETUP: the execution action must receive the second press.");
            for (int i = 0; i < 2; i++) yield return null;
            Assert.That(probe.Downs, Is.EqualTo(2), "SETUP: the native target must receive the second press before reset.");
            Assert.That(probe.DownDevice, Is.SameAs(mouse), "SETUP: the second native down must use the owned mouse.");
            Assert.That(target.Calls, Is.EqualTo(1), "The second press alone cannot invoke the command.");
            Assert.That(resolved.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Pressed), "SETUP: the second native down must own an active resolved gesture.");
            int resetsBefore = mouseTrace.DeviceResets;
            InputSystem.ResetDevice(mouse);
            Assert.That(mouseTrace.DeviceResets, Is.EqualTo(resetsBefore + 1), "SETUP: the owned device must report a real reset.");
            Assert.That(resolved.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Cancelled), "The active resolved gesture must cancel on device reset.");
            Assert.That(resolved.Current.Single().ActivationState.Cancellation, Is.EqualTo(InputActivationCancellationReason.DeviceLost), "The cancellation must identify the device interruption.");
            Assert.That(target.Calls, Is.EqualTo(1), "Device reset cannot commit the held command.");
            // Unity may emit a native up and even a click on a reset. Neither
            // is proof of a trusted physical release; check the command result.
            for (int i = 0; i < 3; i++) yield return null;
          }
          Assert.That(target.Calls, Is.EqualTo(1), "Cancellation cannot invoke another command, even if native UI emits a click.");
        }
        // Retire the isolated source before the behavioral assertion so a reported
        // RED also proves that the fixture preserved the prior process owner.
        resolved?.Dispose(); resolved = null; prompts?.Dispose(); prompts = null;
        lease.Dispose(); lease = null;
        coordinator.Dispose(); coordinator = null;
        source.Dispose(); source = null;
        Assert.That(activeInputField.GetValue(null), Is.SameAs(oldActiveInput),
          "SETUP: disposing the owned clone must preserve the prior input owner.");
        Assert.That(afterConfirmedClick, Is.EqualTo(1), "The confirmed native click invokes the resolved target exactly once.");
        Assert.That(target.LastOrigin, Is.EqualTo(touch ? InputCommandOrigin.Touch : InputCommandOrigin.Pointer));
      }
      finally
      {
        mouseTrace?.Dispose();
        resolved?.Dispose(); prompts?.Dispose();
        lease?.Dispose(); coordinator?.Dispose(); source?.Dispose();
        if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
        if (touchscreen != null && touchscreen.added) InputSystem.RemoveDevice(touchscreen);
        if (oldMouse != null && oldMouse.added) oldMouse.MakeCurrent();
        if (oldTouchscreen != null && oldTouchscreen.added) oldTouchscreen.MakeCurrent();
        if (oldEvents != null) EventSystem.current = oldEvents;
        if (root != null) Object.Destroy(root);
        foreach (var reference in references) if (reference != null) Object.Destroy(reference);
        if (activation != null) Object.Destroy(activation);
        if (asset != null) Object.Destroy(asset);
        settings.SetInternalFeatureFlag(feature, oldUpdates);
        settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
      }
    }

    private static void PrepareEmptyPlayMode()
    {
      if (Application.isPlaying || !string.IsNullOrEmpty(SessionState.GetString(SceneKey, string.Empty)))
        throw new InvalidOperationException("The native direct-gesture test needs an unused EditMode fixture.");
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

    private sealed class MouseTrace : IDisposable
    {
      private readonly Mouse mouse;
      private readonly StringBuilder entries = new StringBuilder();
      private readonly HashSet<int> dynamicHeldFrames = new HashSet<int>();
      private int count;
      private bool observingHeld;
      public int DynamicHeldFrames => dynamicHeldFrames.Count;
      public int DynamicReleasedSamples { get; private set; }
      public int DeviceResets { get; private set; }

      public MouseTrace(Mouse mouse)
      {
        this.mouse = mouse;
        InputSystem.onBeforeUpdate += BeforeUpdate;
        InputSystem.onAfterUpdate += AfterUpdate;
        InputSystem.onDeviceChange += DeviceChanged;
        InputSystem.onEvent += EventReceived;
        Mark("trace installed; background=" + InputSystem.settings.backgroundBehavior +
          " editorBehavior=" + InputSystem.settings.editorInputBehaviorInPlayMode +
          " updateMode=" + InputSystem.settings.updateMode + " runInBackground=" + Application.runInBackground);
      }

      public void Mark(string name)
      {
        if (count++ >= 160) return;
        entries.Append(name).Append(" frame=").Append(Time.frameCount)
          .Append(" update=").Append(InputState.currentUpdateType)
          .Append(" focused=").Append(Application.isFocused)
          .Append(" added=").Append(mouse.added)
          .Append(" enabled=").Append(mouse.enabled)
          .Append(" pressed=").Append(mouse.leftButton.isPressed).AppendLine();
      }

      public string Dump() => entries.ToString();
      public void BeginHeldObservation() => observingHeld = true;
      public void EndHeldObservation() => observingHeld = false;
      private void BeforeUpdate() => Mark("before update");
      private void AfterUpdate()
      {
        if (observingHeld && InputState.currentUpdateType == InputUpdateType.Dynamic)
        {
          if (mouse.leftButton.isPressed) dynamicHeldFrames.Add(Time.frameCount);
          else DynamicReleasedSamples++;
        }
        Mark("after update");
      }
      private void DeviceChanged(InputDevice device, InputDeviceChange change)
      {
        if (device != mouse) return;
        if (change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset) DeviceResets++;
        Mark("owned device change=" + change);
      }
      private void EventReceived(InputEventPtr inputEvent, InputDevice device)
      {
        if (device == mouse) Mark("owned input event=" + inputEvent.type);
      }
      public void Dispose()
      {
        InputSystem.onEvent -= EventReceived;
        InputSystem.onDeviceChange -= DeviceChanged;
        InputSystem.onAfterUpdate -= AfterUpdate;
        InputSystem.onBeforeUpdate -= BeforeUpdate;
      }
    }

    private sealed class DirectGestureTarget { public int Calls; public InputCommandOrigin LastOrigin; }
  }

  public sealed class DirectNativeProbe : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
  {
    public int Downs, Ups, Clicks;
    public InputDevice DownDevice;
    public PointerEventData.InputButton DownButton;
    public void OnPointerDown(PointerEventData data)
    {
      Downs++;
      DownButton = data.button;
      DownDevice = (data as ExtendedPointerEventData)?.device;
    }
    public void OnPointerUp(PointerEventData data) => Ups++;
    public void OnPointerClick(PointerEventData data) => Clicks++;
  }
}
