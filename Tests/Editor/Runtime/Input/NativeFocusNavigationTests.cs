using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Services;
using MToolKit.Runtime.Navigation.Views;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VContainer;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class NativeFocusNavigationTests
  {
    [UnityTest]
    public IEnumerator PushInstallsFocusBeforeShowAndRetiresWithView()
    {
      var prepare = typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode", BindingFlags.NonPublic | BindingFlags.Static);
      Assert.That(prepare, Is.Not.Null);
      prepare.Invoke(null, null);
      yield return new EnterPlayMode();
      yield return ExerciseInPlayMode().ToCoroutine();
    }

    [UnityTest]
    public IEnumerator ViewWithAuthoredCanvasGroupCanOpenAndClose()
    {
      var prepare = typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode", BindingFlags.NonPublic | BindingFlags.Static);
      Assert.That(prepare, Is.Not.Null);
      prepare.Invoke(null, null);
      yield return new EnterPlayMode();
      yield return ExerciseAuthoredGroup().ToCoroutine();
    }

    [UnityTest]
    public IEnumerator NavigationRecoversDisabledSelectionWithoutChangingScreenOwner()
    {
      var prepare = typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode",
        BindingFlags.NonPublic | BindingFlags.Static);
      Assert.That(prepare, Is.Not.Null);
      prepare.Invoke(null, null);
      yield return new EnterPlayMode();
      yield return ExerciseSameOwnerRecovery().ToCoroutine();
    }

    private static async UniTask ExerciseSameOwnerRecovery()
    {
      using var fixture = new FocusEndpoint();
      var prefab = fixture.CreatePrefab<NativeFocusNavigationProbeView>("Focus recovery view");
      fixture.AddButton(prefab.transform, "Selected");
      fixture.AddButton(prefab.transform, "Replacement");
      var view = await fixture.Navigation.PushAsync(ECanvasType.Popup, prefab);
      await fixture.AfterDispatch();
      var first = view.transform.Find("Selected").GetComponent<Button>();
      var replacement = view.transform.Find("Replacement").gameObject;
      fixture.Events.SetSelectedGameObject(first.gameObject);
      first.enabled = false;
      int movements = 0;
      fixture.Move.performed += _ => movements++;

      await fixture.Press(fixture.Keyboard, new KeyboardState(Key.DownArrow));

      Assert.That(movements, Is.GreaterThan(0), "The actual native Move action received the arrow key.");
      Assert.That(view.CanReceiveScreenInput, Is.True, "It is still the same navigation owner.");
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(replacement),
        "Keyboard navigation recovers from a disabled selection within the same screen.");
    }

    [UnityTest]
    public IEnumerator SameCanvasChildModalCoversAndRestoresSelfDestructParent()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseNestedModal().ToCoroutine();
    }

    private static async UniTask ExerciseNestedModal()
    {
      using var fixture = new FocusEndpoint();
      var parentPrefab = fixture.CreatePrefab<ModalView>("Parent modal");
      fixture.AddButton(parentPrefab.transform, "First parent choice");
      fixture.AddButton(parentPrefab.transform, "Remembered parent choice");
      var childPrefab = fixture.CreatePrefab<ModalView>("Child modal");
      fixture.AddButton(childPrefab.transform, "Child choice");

      var parent = await fixture.Navigation.PushAsync(ECanvasType.Popup, parentPrefab);
      await fixture.AfterDispatch();
      Assert.That(parent.SelfDestruct, Is.True);
      Assert.That(parent.CanReceiveScreenInput, Is.True);
      var remembered = parent.transform.Find("Remembered parent choice").gameObject;
      fixture.Events.SetSelectedGameObject(remembered);
      await fixture.AfterDispatch();

      var child = await fixture.Navigation.PushAsync(ECanvasType.Popup, childPrefab);
      await fixture.AfterDispatch();
      Assert.That(parent != null, Is.True, "Covering a self-destruct modal must not retire it.");
      Assert.That(parent.CanReceiveScreenInput, Is.False);
      Assert.That(child.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Navigation.TryPeek(ECanvasType.Popup, out var top) && top == child, Is.True);
      fixture.Events.SetSelectedGameObject(child.transform.Find("Child choice").gameObject);

      await fixture.Navigation.PopAsync(ECanvasType.Popup);
      await fixture.AfterDispatch();
      Assert.That(child == null, Is.True, "Popping retires the actual child.");
      Assert.That(parent.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Navigation.TryPeek(ECanvasType.Popup, out top) && top == parent, Is.True);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(remembered));
    }

    [UnityTest]
    public IEnumerator PointerRemainsDirectAndNavigationRecoversAfterNativeDispatch()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseFocusLifecycle().ToCoroutine();
    }

    private static async UniTask ExerciseFocusLifecycle()
    {
      using var fixture = new FocusEndpoint();
      var prefab = fixture.CreatePrefab<NativeFocusLifecycleProbeView>("Selection lifecycle view");
      var rows = new GameObject("Rows", typeof(RectTransform)).transform;
      rows.SetParent(prefab.transform, false);
      fixture.AddButton(rows, "Original row");
      var pointerOnly = fixture.AddButton(prefab.transform, "Direct pointer choice", navigable: false);
      var pointerRect = (RectTransform)pointerOnly.transform;
      pointerRect.anchorMin = pointerRect.anchorMax = new Vector2(.5f, .5f);
      pointerRect.sizeDelta = new Vector2(200, 100);

      var view = await fixture.Navigation.PushAsync(ECanvasType.Popup, prefab);
      await fixture.AfterDispatch();
      var original = view.transform.Find("Rows/Original row").GetComponent<Button>();
      var direct = view.transform.Find("Direct pointer choice").GetComponent<Button>();
      int directInvocations = 0, navigationInvocations = 0;
      direct.onClick.AddListener(() => directInvocations++);
      original.onClick.AddListener(() => navigationInvocations++);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.Null);

      await fixture.Click(direct);
      Assert.That(directInvocations, Is.EqualTo(1));
      Assert.That(fixture.Events.currentSelectedGameObject, Is.Null, "A pointer-only action must not trigger focus recovery.");

      await fixture.Press(fixture.Keyboard, new KeyboardState(Key.Enter));
      Assert.That(navigationInvocations, Is.Zero, "Submit cannot activate a replacement selected during that press.");

      await fixture.Click(direct);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.Null, "Return to pointer intent with no navigable selection.");
      await fixture.Press(fixture.Keyboard, new KeyboardState(Key.DownArrow));
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(original.gameObject));
      Assert.That(navigationInvocations, Is.Zero);

      await fixture.Click(direct);
      Object.Destroy(original.gameObject);
      var replacement = fixture.AddButton(view.transform.Find("Rows"), "Replacement row");
      replacement.onClick.AddListener(() => navigationInvocations++);
      view.PreferredReplacement = replacement;
      view.NotifyNavigationTargetsChanged();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.currentSelectedGameObject, Is.Null, "Rebuilding in pointer mode leaves selection empty.");

      await fixture.Press(fixture.Gamepad, new GamepadState { leftStick = Vector2.down });
      Assert.That(view.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(replacement.gameObject));
      Assert.That(navigationInvocations, Is.Zero);
      await fixture.Press(fixture.Gamepad, new GamepadState().WithButton(GamepadButton.South));
      Assert.That(navigationInvocations, Is.EqualTo(1));
    }


    [UnityTest]
    public IEnumerator ProcessedStickNeutralRearmsAfterSingleEscapeRelease()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseProcessedStickRearm().ToCoroutine();
    }

    private static async UniTask ExerciseProcessedStickRearm()
    {
      using var fixture = new FocusEndpoint(useProcessedStickComposite: true);
      var idle = new GamepadState
      {
        leftStick = new Vector2(.0033f, -.0051f),
        rightStick = new Vector2(-.196f, .049f)
      };
      var otherIdle = new GamepadState { leftStick = new Vector2(-.24f, 0f) };
      Vector2 lastMove = Vector2.one;
      fixture.Move.performed += context => lastMove = context.ReadValue<Vector2>();

      // Static drift precedes boundary attachment. No subsequent stick change is
      // required to determine neutrality. Same-direction devices do not add together.
      InputSystem.QueueStateEvent(fixture.Gamepad, idle);
      InputSystem.QueueStateEvent(fixture.SecondGamepad, otherIdle);
      InputSystem.Update();
      Assert.That(fixture.Gamepad.rightStick.left.EvaluateMagnitude(), Is.GreaterThan(.0001f));
      Assert.That(lastMove, Is.EqualTo(Vector2.zero), "The authored composite filters the measured drift.");
      using var boundary = fixture.CreateBoundary();
      var settings = fixture.CreatePrefab<NativeFocusLifecycleProbeView>("Settings");
      fixture.AddButton(settings.transform, "Autosave interval");
      var parent = await fixture.Navigation.PushAsync(ECanvasType.Popup, settings);
      await fixture.AfterDispatch();
      fixture.Events.SetSelectedGameObject(parent.transform.Find("Autosave interval").gameObject);

      var rightBinding = fixture.Move.GetBindingIndexForControl(fixture.Keyboard.rightArrowKey);
      fixture.Move.ApplyBindingOverride(rightBinding, "<Keyboard>/d");
      await fixture.Press(fixture.Keyboard, new KeyboardState(Key.D));

      using var contextCancel = boundary.AcquireNavigationOwnership(NativeUiNavigationOperations.Cancel);
      Assert.That(fixture.Module.cancel, Is.Null);
      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.Escape));
      InputSystem.Update();
      var popup = fixture.CreatePrefab<ModalView>("Unsaved changes");
      fixture.AddButton(popup.transform, "No");
      await fixture.Navigation.PushAsync(ECanvasType.Popup, popup);
      contextCancel.Dispose();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "Held Escape stays fenced during the owner change.");

      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
      InputSystem.Update();
      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Module.cancel, Is.Not.Null);
      Assert.That(fixture.Events.sendNavigationEvents, Is.True,
        "One Escape release must rearm without a further stick or keyboard event.");

      var intended = new Vector2(.45f, .25f);
      InputSystem.QueueStateEvent(fixture.SecondGamepad, new GamepadState());
      InputSystem.QueueStateEvent(fixture.Gamepad, new GamepadState { rightStick = intended });
      InputSystem.Update();
      Assert.That(lastMove.magnitude, Is.GreaterThan(.25f));
      var stick = fixture.Gamepad.rightStick;
      var direction = new Vector2(stick.right.ReadValue() - stick.left.ReadValue(),
        stick.up.ReadValue() - stick.down.ReadValue());
      Assert.That(Vector2.Angle(lastMove, direction), Is.LessThan(2f));
      using (boundary.AcquireNavigationOwnership()) { }
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "A real stick direction remains fenced.");

      InputSystem.QueueStateEvent(fixture.Gamepad, idle);
      InputSystem.Update();
      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True, "A processed stick release rearms on its own.");

      InputSystem.QueueStateEvent(fixture.Gamepad, new GamepadState { rightStick = Vector2.right * .7f });
      InputSystem.QueueStateEvent(fixture.SecondGamepad, new GamepadState { leftStick = Vector2.left * .7f });
      InputSystem.Update();
      Assert.That(lastMove, Is.EqualTo(Vector2.zero), "Opposing sticks cancel in the native composite.");
      using (boundary.AcquireNavigationOwnership()) { }
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "Opposing physical sticks still count as held.");
      InputSystem.QueueStateEvent(fixture.Gamepad, idle);
      InputSystem.QueueStateEvent(fixture.SecondGamepad, otherIdle);
      InputSystem.Update();
      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True);

      var dpad = idle;
      InputSystem.QueueStateEvent(fixture.Gamepad, dpad.WithButton(GamepadButton.DpadUp));
      InputSystem.Update();
      using (boundary.AcquireNavigationOwnership()) { }
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "D-pad movement still requires release.");
      InputSystem.QueueStateEvent(fixture.Gamepad, idle);
      InputSystem.Update();
      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True);

      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.UpArrow, Key.DownArrow));
      InputSystem.Update();
      Assert.That(lastMove, Is.EqualTo(Vector2.zero));
      using (boundary.AcquireNavigationOwnership()) { }
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "Opposite physical keys still count as held.");

      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
      InputSystem.Update();
      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True);
    }

    [UnityTest]
    public IEnumerator HeldCancelCanOpenPopupAndRearmOnReleaseWithoutAnotherInput()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseHeldCancelPopup(changeOtherBinding: false).ToCoroutine();
    }

    [UnityTest]
    public IEnumerator ChangingAnotherNavigationReferenceDoesNotLoseTheHeldCancelRelease()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseHeldCancelPopup(changeOtherBinding: true).ToCoroutine();
    }


    [UnityTest]
    public IEnumerator RemovingSubmitKeepsTheHeldMoveReleaseWatched()
    {
      PrepareFocusPlayMode();
      yield return new EnterPlayMode();
      yield return ExerciseHeldMoveWhenSubmitChanges().ToCoroutine();
    }

    private static async UniTask ExerciseHeldMoveWhenSubmitChanges()
    {
      using var fixture = new FocusEndpoint();
      using var boundary = fixture.CreateBoundary();
      var settings = await fixture.Navigation.PushAsync(ECanvasType.Popup,
        fixture.CreatePrefab<NativeFocusNavigationProbeView>("Settings"));
      await fixture.AfterDispatch();
      Assert.That(settings.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Events.sendNavigationEvents, Is.True);

      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.UpArrow));
      InputSystem.Update();
      Assert.That(fixture.Keyboard.upArrowKey.isPressed, Is.True);
      var popup = await fixture.Navigation.PushAsync(ECanvasType.Popup,
        fixture.CreatePrefab<ModalView>("Unsaved changes"));
      Assert.That(popup.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Events.sendNavigationEvents, Is.False);

      fixture.Module.submit = null;
      boundary.NotifyEndpointStateChanged();
      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
      InputSystem.Update();
      Assert.That(fixture.Keyboard.upArrowKey.isPressed, Is.False);

      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True,
        "Removing a later Submit registration must not lose the held Up release on the same keyboard.");
    }

    private static async UniTask ExerciseHeldCancelPopup(bool changeOtherBinding)
    {
      using var fixture = new FocusEndpoint();
      using var boundary = fixture.CreateBoundary();
      var settingsPrefab = fixture.CreatePrefab<NativeFocusNavigationProbeView>("Settings");
      fixture.AddButton(settingsPrefab.transform, "Autosave interval");
      var popupPrefab = fixture.CreatePrefab<ModalView>("Unsaved changes");
      fixture.AddButton(popupPrefab.transform, "No");
      var settings = await fixture.Navigation.PushAsync(ECanvasType.Popup, settingsPrefab);
      await fixture.AfterDispatch();
      fixture.Events.SetSelectedGameObject(settings.transform.Find("Autosave interval").gameObject);
      Assert.That(fixture.Events.sendNavigationEvents, Is.True);

      var move = fixture.Module.move;
      var submit = fixture.Module.submit;
      var cancel = fixture.Module.cancel;
      if (changeOtherBinding)
      {
        // Register Escape first so the monitor for a later same-device control
        // cannot be removed by just deleting the first matching monitor.
        fixture.Module.move = null;
        fixture.Module.submit = null;
      }
      using var cancelLease = boundary.AcquireNavigationOwnership(NativeUiNavigationOperations.Cancel);
      Assert.That(fixture.Module.cancel, Is.Null, "Settings consumes Cancel through its hold command.");
      if (changeOtherBinding)
      {
        fixture.Module.move = move;
        fixture.Module.submit = submit;
      }

      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.Escape));
      InputSystem.Update();
      Assert.That(fixture.Keyboard.escapeKey.isPressed, Is.True);
      var popup = await fixture.Navigation.PushAsync(ECanvasType.Popup, popupPrefab);
      Assert.That(popup.CanReceiveScreenInput, Is.True);
      Assert.That(fixture.Events.sendNavigationEvents, Is.False, "The opening hold cannot leak into the popup.");

      if (changeOtherBinding)
      {
        // Rebuilding one module reference must remove its own monitor, not an
        // earlier registration on the same keyboard.
        fixture.Module.submit = null;
        boundary.NotifyEndpointStateChanged();
      }
      cancelLease.Dispose();
      var no = popup.transform.Find("No").gameObject;
      var probe = no.AddComponent<NativePopupCancelProbe>();
      fixture.Events.SetSelectedGameObject(no);
      InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
      InputSystem.Update();
      Assert.That(fixture.Keyboard.escapeKey.isPressed, Is.False);

      await fixture.AfterDispatch();
      await fixture.AfterDispatch();
      Assert.That(fixture.Events.sendNavigationEvents, Is.True,
        "Physical neutral must rearm native navigation before another control is touched.");
      Assert.That(fixture.Module.cancel, Is.SameAs(cancel));
      Assert.That(probe.Cancels, Is.Zero);

      await fixture.Press(fixture.Keyboard, new KeyboardState(Key.Escape));
      Assert.That(probe.Cancels, Is.EqualTo(1), "The first fresh Cancel must reach the popup once.");
    }

    private static void PrepareFocusPlayMode() =>
      typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode", BindingFlags.NonPublic | BindingFlags.Static)
        .Invoke(null, null);

    private sealed class FocusEndpoint : IDisposable
    {
      private readonly GameObject canvas;
      private readonly GameObject endpoint;
      private readonly InputActionAsset bindings;
      private readonly InputService inputSource;
      private readonly InputActionMap nativeMap;
      private readonly IObjectResolver container;
      private readonly List<InputActionReference> references = new();
      private readonly InputSettings.UpdateMode updateMode;
      private readonly InputSettings.BackgroundBehavior backgroundBehavior;
      private readonly InputSettings.EditorInputBehaviorInPlayMode editorInputBehavior;
      private readonly bool playerUpdates;
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";

      public Keyboard Keyboard { get; }
      public Gamepad Gamepad { get; }
      public Gamepad SecondGamepad { get; }
      private Mouse Mouse { get; }
      public EventSystem Events { get; }
      public InputSystemUIInputModule Module { get; }
      public INavigationService Navigation { get; }
      public InputAction Move { get; }

      public FocusEndpoint(bool useProcessedStickComposite = false)
      {
        var settings = InputSystem.settings;
        updateMode = settings.updateMode;
        backgroundBehavior = settings.backgroundBehavior;
        editorInputBehavior = settings.editorInputBehaviorInPlayMode;
        var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        playerUpdates = (bool)query.Invoke(settings, new object[] { PlayerUpdates });
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        // The batch editor has no focused Game View. Route owned virtual devices
        // to the game rather than the editor's keyboard and pointer path.
        settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        settings.SetInternalFeatureFlag(PlayerUpdates, true);

        Keyboard = InputSystem.AddDevice<Keyboard>();
        Gamepad = InputSystem.AddDevice<Gamepad>();
        if (useProcessedStickComposite) SecondGamepad = InputSystem.AddDevice<Gamepad>();
        Mouse = InputSystem.AddDevice<Mouse>();
        canvas = new GameObject("Focus canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        endpoint = new GameObject("Focus endpoint", typeof(EventSystem));
        endpoint.SetActive(false);
        Events = endpoint.GetComponent<EventSystem>();
        bindings = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = bindings.AddActionMap("UI");
        var move = map.AddAction("Navigate", InputActionType.PassThrough, expectedControlLayout: "Vector2");
        move.AddCompositeBinding("2DVector")
          .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
          .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
        if (useProcessedStickComposite)
        {
          move.AddCompositeBinding("2DVector(mode=2)", processors: "stickDeadzone(min=0.22)")
            .With("Up", "<Gamepad>/leftStick/up").With("Up", "<Gamepad>/rightStick/up")
            .With("Down", "<Gamepad>/leftStick/down").With("Down", "<Gamepad>/rightStick/down")
            .With("Left", "<Gamepad>/leftStick/left").With("Left", "<Gamepad>/rightStick/left")
            .With("Right", "<Gamepad>/leftStick/right").With("Right", "<Gamepad>/rightStick/right");
          move.AddBinding("<Gamepad>/dpad");
        }
        else move.AddBinding("<Gamepad>/leftStick");
        map.AddAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
        var submit = map.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        submit.AddBinding("<Gamepad>/buttonSouth");
        map.AddAction("Point", InputActionType.PassThrough, expectedControlLayout: "Vector2")
          .AddBinding("<Mouse>/position");
        map.AddAction("Click", InputActionType.PassThrough, expectedControlLayout: "Button")
          .AddBinding("<Mouse>/leftButton");
        inputSource = InputService.CreateScoped();
        inputSource.Initialize(bindings);
        nativeMap = inputSource.RuntimeActions.FindActionMap("UI", true);
        nativeMap.devices = SecondGamepad != null
          ? new InputDevice[] { Keyboard, Gamepad, SecondGamepad, Mouse }
          : new InputDevice[] { Keyboard, Gamepad, Mouse };
        nativeMap.Enable();
        Move = nativeMap.FindAction("Navigate", true);
        var module = Module = endpoint.AddComponent<InputSystemUIInputModule>();
        module.deselectOnBackgroundClick = true;
        module.actionsAsset = inputSource.RuntimeActions;
        module.move = Reference(Move);
        module.submit = Reference(nativeMap.FindAction("Submit", true));
        module.cancel = Reference(nativeMap.FindAction("Cancel", true));
        module.point = Reference(nativeMap.FindAction("Point", true));
        module.leftClick = Reference(nativeMap.FindAction("Click", true));
        endpoint.SetActive(true);
        EventSystem.current = Events;

        var builder = new ContainerBuilder();
        var canvases = new Dictionary<ECanvasType, Transform> { [ECanvasType.Popup] = canvas.transform };
        builder.Register<INavigationService>(resolver => new NavigationService(resolver, canvases), Lifetime.Singleton);
        container = builder.Build();
        Navigation = container.Resolve<INavigationService>();
      }

      public NativeUiInputBoundary CreateBoundary() => new(Events, Module, inputSource);

      private InputActionReference Reference(InputAction action)
      {
        var reference = InputActionReference.Create(action);
        references.Add(reference);
        return reference;
      }

      public T CreatePrefab<T>(string name) where T : View
      {
        var prefab = new GameObject(name, typeof(RectTransform));
        prefab.SetActive(false);
        prefab.transform.SetParent(canvas.transform, false);
        return prefab.AddComponent<T>();
      }

      public Button AddButton(Transform parent, string name, bool navigable = true)
      {
        var instance = navigable
          ? new GameObject(name, typeof(RectTransform), typeof(Button))
          : new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        instance.transform.SetParent(parent, false);
        var button = instance.GetComponent<Button>();
        if (!navigable) button.targetGraphic = instance.GetComponent<Image>();
        button.navigation = new UnityEngine.UI.Navigation
        {
          mode = navigable ? UnityEngine.UI.Navigation.Mode.Explicit : UnityEngine.UI.Navigation.Mode.None
        };
        return button;
      }

      public async UniTask AfterDispatch()
      {
        await UniTask.NextFrame(PlayerLoopTiming.LastPostLateUpdate);
        Canvas.ForceUpdateCanvases();
      }

      public async UniTask Press<T>(InputDevice device, T state) where T : struct, IInputStateTypeInfo
      {
        Dispatch(device, state);
        InputSystem.QueueStateEvent(device, default(T));
        InputSystem.Update();
        await AfterDispatch();
      }

      public async UniTask Click(Button button)
      {
        var rect = (RectTransform)button.transform;
        var position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        Dispatch(Mouse, new MouseState { position = position });
        Dispatch(Mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
        Dispatch(Mouse, new MouseState { position = position });
        await AfterDispatch();
      }

      private void Dispatch<T>(InputDevice device, T state) where T : struct, IInputStateTypeInfo
      {
        Assert.That(EventSystem.current, Is.SameAs(Events));
        Assert.That(Events.currentInputModule, Is.SameAs(Module));
        Assert.That(Module.move.action, Is.SameAs(Move));
        Assert.That(Move.enabled, Is.True, "The owned runtime map must drive the endpoint.");
        InputSystem.QueueStateEvent(device, state);
        InputSystem.Update();
        Module.Process();
        Canvas.ForceUpdateCanvases();
      }

      public void Dispose()
      {
        container.Dispose();
        endpoint.SetActive(false);
        nativeMap.Disable();
        inputSource.Dispose();
        InputSystem.RemoveDevice(Mouse);
        if (SecondGamepad != null) InputSystem.RemoveDevice(SecondGamepad);
        InputSystem.RemoveDevice(Gamepad);
        InputSystem.RemoveDevice(Keyboard);
        Object.Destroy(endpoint);
        Object.Destroy(canvas);
        foreach (var reference in references) Object.Destroy(reference);
        Object.Destroy(bindings);
        var settings = InputSystem.settings;
        settings.SetInternalFeatureFlag(PlayerUpdates, playerUpdates);
        settings.editorInputBehaviorInPlayMode = editorInputBehavior;
        settings.backgroundBehavior = backgroundBehavior;
        settings.updateMode = updateMode;
      }
    }

    private static async UniTask ExerciseAuthoredGroup()
    {
      var main = new GameObject("language canvas");
      var overlay = new GameObject("overlay canvas");
      var language = new GameObject("language view").AddComponent<NativeFocusNavigationProbeView>();
      var covering = new GameObject("covering view").AddComponent<NativeFocusNavigationProbeView>();
      language.gameObject.SetActive(false);
      covering.gameObject.SetActive(false);
      var group = language.gameObject.AddComponent<CanvasGroup>();
      group.alpha = .75f;
      group.interactable = false;
      var canvases = new Dictionary<ECanvasType, Transform>
      {
        [ECanvasType.Main] = main.transform,
        [ECanvasType.Overlay] = overlay.transform
      };
      var builder = new ContainerBuilder();
      builder.Register<INavigationService>(resolver => new NavigationService(resolver, canvases), Lifetime.Singleton);
      using var container = builder.Build();
      try
      {
        var service = container.Resolve<INavigationService>();
        var view = await service.PushAsync(ECanvasType.Main, language);
        var gate = view.GetComponent<CanvasGroup>();
        Assert.That(view.GetComponents<CanvasGroup>(), Has.Length.EqualTo(1));
        Assert.That(gate.alpha, Is.EqualTo(.75f));
        Assert.That(gate.interactable, Is.False);
        Assert.That(gate.blocksRaycasts, Is.True);
        Assert.That(view.CanReceiveScreenInput, Is.True);

        await service.PushAsync(ECanvasType.Overlay, covering);
        Assert.That(view.CanReceiveScreenInput, Is.False);
        Assert.That(gate.blocksRaycasts, Is.False);

        await service.PopAsync(ECanvasType.Overlay);
        Assert.That(view.CanReceiveScreenInput, Is.True);
        Assert.That(gate.interactable, Is.False);
        Assert.That(gate.blocksRaycasts, Is.True);
        await service.PopAsync(ECanvasType.Main);
        Assert.That(service.TryPeek(ECanvasType.Main, out _), Is.False);
      }
      finally
      {
        Object.Destroy(language.gameObject);
        Object.Destroy(covering.gameObject);
        Object.Destroy(main);
        Object.Destroy(overlay);
      }
    }

    private static async UniTask ExerciseInPlayMode()
    {
      var canvas = new GameObject("focus install canvas");
      var prefab = new GameObject("focus install view").AddComponent<NativeFocusNavigationProbeView>();
      prefab.gameObject.SetActive(false);
      var probe = new NativeFocusNavigationProbeInstaller();
      NativeFocusNavigationProbeView.Probe = probe;
      var builder = new ContainerBuilder();
      var canvases = new Dictionary<ECanvasType, Transform> { [ECanvasType.Main] = canvas.transform };
      builder.RegisterInstance(probe).As<INativeFocusViewInstaller>();
      builder.Register<INavigationService>(resolver => new NavigationService(resolver, canvases), Lifetime.Singleton);
      using var container = builder.Build();
      try
      {
        var service = (NavigationService)container.Resolve<INavigationService>();
        var view = await service.PushAsync(ECanvasType.Main, prefab);
        Assert.That(probe.InstallCalls, Is.EqualTo(1), "The actual navigation path must install the new view.");
        Assert.That(view.InstalledBeforeShow, Is.True, "Focus relays must exist before Show can select a field.");
        Assert.That(probe.Disposals, Is.Zero);
        Object.Destroy(view.gameObject);
        await UniTask.Yield();
        Assert.That(probe.Disposals, Is.EqualTo(1), "Destroying the view retires its installation exactly once.");
      }
      finally
      {
        NativeFocusNavigationProbeView.Probe = null;
        if (prefab != null) Object.Destroy(prefab.gameObject);
        if (canvas != null) Object.Destroy(canvas);
      }
    }

    [UnityTearDown]
    public IEnumerator RestoreScenes() => new InputDirectGestureNativeTests().RestoreScenes();
  }

  public sealed class NativePopupCancelProbe : MonoBehaviour, ICancelHandler
  {
    public int Cancels { get; private set; }
    public void OnCancel(BaseEventData eventData) => Cancels++;
  }

  public sealed class NativeFocusNavigationProbeView : View
  {
    public static NativeFocusNavigationProbeInstaller Probe;
    public bool InstalledBeforeShow { get; private set; }
    public override void Show()
    {
      InstalledBeforeShow = Probe != null && Probe.InstallCalls == 1;
      base.Show();
    }
  }


  public sealed class NativeFocusLifecycleProbeView : View
  {
    public Selectable PreferredReplacement { get; set; }

    public override Selectable FindNavigationRecoveryTarget(GameObject previousSelection)
      => PreferredReplacement;
  }

  public sealed class NativeFocusNavigationProbeInstaller : INativeFocusViewInstaller
  {
    public int InstallCalls { get; private set; }
    public int Disposals { get; private set; }
    public IDisposable Install(Transform root)
    {
      Assert.That(root, Is.Not.Null);
      InstallCalls++;
      return new Scope(this);
    }
    private sealed class Scope : IDisposable
    {
      private NativeFocusNavigationProbeInstaller owner;
      public Scope(NativeFocusNavigationProbeInstaller owner) => this.owner = owner;
      public void Dispose() { if (owner == null) return; owner.Disposals++; owner = null; }
    }
  }
}
