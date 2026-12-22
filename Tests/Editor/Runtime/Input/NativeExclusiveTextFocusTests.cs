using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // Actual native module and virtual devices; this is not physical-keyboard/OS acceptance.
  public sealed class NativeExclusiveTextFocusTests
  {
    [UnityTest] public IEnumerator FocusedTextOwnsBackWhenUiMapFirst() => Exercise(false, false);
    [UnityTest] public IEnumerator FocusedTextOwnsBackWhenSharedMapFirst() => Exercise(true, false);
    [UnityTest] public IEnumerator FocusedTextOwnsLetterShortcuts() => Exercise(false, true);

    [UnityTearDown]
    public IEnumerator RestoreScenes() => new InputDirectGestureNativeTests().RestoreScenes();

    private static IEnumerator Exercise(bool sharedFirst, bool letters)
    {
      var setup = typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode", BindingFlags.Static | BindingFlags.NonPublic);
      Assert.That(setup, Is.Not.Null);
      setup.Invoke(null, null);
      yield return new EnterPlayMode();
      // EnterPlayMode can reload the domain. Create all captured callbacks only
      // after that boundary so the test runner does not restore a null closure.
      yield return ExerciseInPlayMode(sharedFirst, letters);
    }

    private static IEnumerator ExerciseInPlayMode(bool sharedFirst, bool letters)
    {
      var settings = InputSystem.settings;
      var oldMode = settings.updateMode;
      var oldBackground = settings.backgroundBehavior;
      const string feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(query, Is.Not.Null);
      bool oldUpdates = (bool)query.Invoke(settings, new object[] { feature });
      var oldKeyboard = Keyboard.current;
      var oldEvents = EventSystem.current;
      Keyboard keyboard = null;
      GameObject root = null;
      InputActionAsset authored = null;
      InputService source = null;
      ContextualInputCoordinator coordinator = null;
      NativeUiInputBoundary boundary = null;
      IDisposable observation = null, nativeCancelLease = null;
      IInputContextLease parent = null;
      var nativeOwners = new List<IInputContextLease>();
      var references = new List<InputActionReference>();
      try
      {
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(feature, true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        authored = ScriptableObject.CreateInstance<InputActionAsset>();
        InputActionMap ui, shared;
        if (sharedFirst) { shared = authored.AddActionMap("Shared"); ui = authored.AddActionMap("UI"); }
        else { ui = authored.AddActionMap("UI"); shared = authored.AddActionMap("Shared"); }
        var cancel = ui.AddAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
        var submit = ui.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        var previous = ui.AddAction("Previous", InputActionType.Button, "<Keyboard>/q");
        var next = ui.AddAction("Next", InputActionType.Button, "<Keyboard>/e");
        var extra = ui.AddAction("Extra", InputActionType.Button, "<Keyboard>/r");
        var pause = shared.AddAction("Pause", InputActionType.Button, "<Keyboard>/escape");
        source = new InputService(); source.Initialize(authored);
        source.RuntimeActions.devices = new InputDevice[] { keyboard };
        var runtimeCancel = source.ResolveRuntimeAction(cancel);
        var runtimePause = source.ResolveRuntimeAction(pause);
        int cancelCallbacks = 0, pauseCallbacks = 0, pauseCalls = 0;
        int previousCallbacks = 0, nextCallbacks = 0, extraCallbacks = 0;
        var callbackOrder = new List<string>();
        runtimeCancel.performed += _ => { cancelCallbacks++; callbackOrder.Add("Cancel"); };
        runtimePause.performed += _ => { pauseCallbacks++; callbackOrder.Add("Pause"); };
        source.ResolveRuntimeAction(previous).performed += _ => previousCallbacks++;
        source.ResolveRuntimeAction(next).performed += _ => nextCallbacks++;
        source.ResolveRuntimeAction(extra).performed += _ => extraCallbacks++;
        source.OnPausePressed += () => pauseCalls++;
        source.Enable();
        coordinator = new ContextualInputCoordinator(source);

        root = new GameObject("Native exclusive canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var eventOwner = new GameObject("Native exclusive EventSystem", typeof(EventSystem));
        eventOwner.transform.SetParent(root.transform, false);
        var events = eventOwner.GetComponent<EventSystem>(); EventSystem.current = events;
        var module = eventOwner.AddComponent<InputSystemUIInputModule>();
        module.actionsAsset = source.RuntimeActions;
        InputActionReference Ref(InputAction action)
        { var reference = InputActionReference.Create(source.ResolveRuntimeAction(action)); references.Add(reference); return reference; }
        module.cancel = Ref(cancel); module.submit = Ref(submit);
        var fieldObject = new GameObject("Native TMP field", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(NativeTextCancelProbe));
        fieldObject.transform.SetParent(root.transform, false);
        var fieldRect = (RectTransform)fieldObject.transform; fieldRect.sizeDelta = new Vector2(320, 80);
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(fieldObject.transform, false);
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        Assert.That(text.font, Is.Not.Null, "The native TMP font is a fixture prerequisite.");
        var field = fieldObject.GetComponent<TMP_InputField>();
        field.textViewport = fieldRect; field.textComponent = text; field.targetGraphic = fieldObject.GetComponent<Image>();
        var native = fieldObject.GetComponent<NativeTextCancelProbe>();
        for (int i = 0; i < 3; i++) { Canvas.ForceUpdateCanvases(); yield return null; }
        Assert.That(events.currentInputModule, Is.SameAs(module));
        Assert.That(module.cancel.action, Is.SameAs(runtimeCancel));

        // Positive-control native field focus and Cancel before any contextual claim.
        events.SetSelectedGameObject(fieldObject); field.ActivateInputField();
        for (int i = 0; i < 5 && !field.isFocused; i++) yield return null;
        Assert.That(field.isFocused, Is.True, "The native text control must really own focus.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
        for (int i = 0; i < 3; i++) yield return null;
        Assert.That(cancelCallbacks, Is.EqualTo(1));
        Assert.That(pauseCallbacks, Is.EqualTo(1));
        TestContext.WriteLine("Observed initial callback order: " + string.Join(", ", callbackOrder));
        Assert.That(native.Cancels, Is.EqualTo(1), "The actual native module must deliver Cancel before ownership is installed.");
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        for (int i = 0; i < 3; i++) yield return null;
        int baselinePause = pauseCalls;
        int baselineNative = native.Cancels;

        var watchSource = coordinator as IContextualActionOwnershipWatch;
        Assert.That(watchSource, Is.Not.Null);
        boundary = new NativeUiInputBoundary(events, module, source);
        observation = watchSource.ObserveOwnedAction(cancel, owned =>
        {
          if (owned && nativeCancelLease == null)
            nativeCancelLease = boundary.AcquireNavigationOwnership(NativeUiNavigationOperations.Cancel);
          else if (!owned && nativeCancelLease != null)
          { var previousLease = nativeCancelLease; nativeCancelLease = null; previousLease.Dispose(); }
        });
        int backCalls = 0, previousCalls = 0, nextCalls = 0, extraCalls = 0;
        var owner = new object();
        var backRole = new InputRoleId(Guid.NewGuid());
        var previousRole = new InputRoleId(Guid.NewGuid());
        var nextRole = new InputRoleId(Guid.NewGuid());
        var extraRole = new InputRoleId(Guid.NewGuid());
        InputCommand Command(Action callback) => InputCommand.Create(new InputCommandId(Guid.NewGuid()), owner,
          new InputCommandState(true, true), (target, origin, token) => { callback(); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claims = new[]
        {
          new InputContextClaim(backRole, cancel, Command(() => backCalls++), new[] { new InputActionConflict(pause) }),
          new InputContextClaim(previousRole, previous, Command(() => previousCalls++)),
          new InputContextClaim(nextRole, next, Command(() => nextCalls++)),
          new InputContextClaim(extraRole, extra, Command(() => extraCalls++))
        };
        parent = coordinator.Register(new InputContextSpec(owner, new InputContextId(Guid.NewGuid()), 10, false, false, claims));
        Assert.That(module.cancel, Is.Null, "The contextual Back claim must initially own native Cancel.");
        events.SetSelectedGameObject(fieldObject); field.ActivateInputField();
        for (int i = 0; i < 5 && !field.isFocused; i++) yield return null;
        Assert.That(field.isFocused, Is.True);

        var method = typeof(ContextualInputCoordinator).GetMethod("RegisterNativeExclusive", new[] {
          typeof(object), typeof(InputContextId), typeof(int), typeof(IInputContextLease), typeof(InputRoleId),
          typeof(InputAction), typeof(EventSystem), typeof(GameObject), typeof(IReadOnlyList<InputActionConflict>) });
        Assert.That(method, Is.Not.Null, "Fixture prerequisite: add the typed native-exclusive registration scaffold.");
        IInputContextLease RegisterNative(InputRoleId role, InputAction action, params InputActionConflict[] conflicts)
          => (IInputContextLease)method.Invoke(coordinator, new object[]
            { fieldObject, new InputContextId(Guid.NewGuid()), 100, parent, role, action, events, fieldObject, conflicts });
        nativeOwners.Add(RegisterNative(backRole, cancel, new InputActionConflict(pause)));
        Assert.That(nativeOwners[0], Is.Not.Null, "The scaffold must install an inert native registration for behavioral RED.");
        if (letters)
        {
          nativeOwners.Add(RegisterNative(previousRole, previous));
          nativeOwners.Add(RegisterNative(nextRole, next));
          nativeOwners.Add(RegisterNative(extraRole, extra));
          foreach (var nativeOwner in nativeOwners) Assert.That(nativeOwner, Is.Not.Null);
        }
        for (int i = 0; i < 4; i++) yield return null;
        Assert.That(module.cancel, Is.Not.Null, "A focused native owner yields Cancel to the actual native module.");
        Assert.That(module.cancel.action, Is.SameAs(runtimeCancel));

        if (letters)
        {
          // Virtual keyboard text bypasses the OS/IMGUI queue used by TMP_InputField.
          void ForwardVirtualText(char character)
          {
            if (field.isFocused && events.currentSelectedGameObject == fieldObject)
              field.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
          }

          keyboard.onTextInput += ForwardVirtualText;
          try
          {
            foreach (var item in new[] { (Key.Q, 'q'), (Key.E, 'e'), (Key.R, 'r') })
            {
              InputSystem.QueueStateEvent(keyboard, new KeyboardState(item.Item1));
              InputSystem.QueueTextEvent(keyboard, item.Item2);
              for (int i = 0; i < 2; i++) yield return null;
              InputSystem.QueueStateEvent(keyboard, new KeyboardState());
              for (int i = 0; i < 2; i++) yield return null;
            }
          }
          finally
          {
            keyboard.onTextInput -= ForwardVirtualText;
          }
          Assert.That(previousCallbacks, Is.EqualTo(1));
          Assert.That(nextCallbacks, Is.EqualTo(1));
          Assert.That(extraCallbacks, Is.EqualTo(1));
          Assert.That(field.text, Is.EqualTo("qer"), "The focused native field must receive the queued virtual text.");
          Assert.That(previousCalls, Is.Zero);
          Assert.That(nextCalls, Is.Zero);
          Assert.That(extraCalls, Is.Zero);
        }
        else
        {
          InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
          for (int i = 0; i < 3; i++) yield return null;
          Assert.That(cancelCallbacks, Is.EqualTo(2));
          Assert.That(pauseCallbacks, Is.EqualTo(2));
          Assert.That(native.Cancels, Is.EqualTo(baselineNative + 1), "Native text receives exactly one Cancel.");
          Assert.That(backCalls, Is.Zero, "Focused native ownership must prevent lower contextual Back.");
          Assert.That(pauseCalls, Is.EqualTo(baselinePause), "The same gesture cannot also pause gameplay.");
          nativeOwners[0].Dispose(); nativeOwners.Clear();
          for (int i = 0; i < 2; i++) yield return null;
          Assert.That(backCalls, Is.Zero, "Closing while held cannot replay the gesture.");
          InputSystem.QueueStateEvent(keyboard, new KeyboardState());
          for (int i = 0; i < 3; i++) yield return null;
          InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
          for (int i = 0; i < 3; i++) yield return null;
          Assert.That(backCalls, Is.EqualTo(1), "The view owns the next fresh Back gesture.");
          Assert.That(pauseCalls, Is.EqualTo(baselinePause));
        }
      }
      finally
      {
        foreach (var owner in nativeOwners) owner?.Dispose();
        parent?.Dispose(); observation?.Dispose(); nativeCancelLease?.Dispose(); boundary?.Dispose();
        coordinator?.Dispose(); source?.Dispose();
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        if (oldEvents != null) EventSystem.current = oldEvents;
        if (root != null) Object.Destroy(root);
        foreach (var reference in references) if (reference != null) Object.Destroy(reference);
        if (authored != null) Object.Destroy(authored);
        settings.SetInternalFeatureFlag(feature, oldUpdates);
        settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
      }
    }
  }

  public sealed class NativeTextCancelProbe : MonoBehaviour, ICancelHandler
  {
    public int Cancels;
    public void OnCancel(BaseEventData eventData) => Cancels++;
  }
}
