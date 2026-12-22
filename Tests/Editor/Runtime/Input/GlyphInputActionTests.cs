using System;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [Test]
    public void GlyphInputActionUsesLiveBindingAndPreservesTheNativeButton()
    {
      RequireNoDirectPolicyInputOwner();
      using var fixture = new Fixture();
      using var action = new InputAction("Toggle", InputActionType.Button, "<Keyboard>/e");
      action.AddBinding("<Gamepad>/buttonSouth");
      action.Enable();
      using var prompts = new InputPromptService();
      var previousGamepad = Gamepad.current;
      var gamepad = InputSystem.AddDevice<Gamepad>();
      var root = new GameObject("Native glyph action");
      Action unregister = null;
      try
      {
        var events = AddDirectPolicyEventSystem(root, out unregister);
        var view = CreateGlyphActionView(root.transform, "Toggle", out var label);
        var style = InputPromptStyle.GlyphAndName;
        prompts.SetContext(new InputPromptContext(fixture.TestKeyboard));
        view.BindNative(prompts, action, "Toggle", style: style);
        var original = prompts.Resolve(action, style);
        Assert.That(original, Is.Not.Empty);
        Assert.That(label.text, Does.Contain("Toggle").And.Contain(original));

        action.ApplyBindingOverride(0, "<Keyboard>/r");
        InputSystem.Update();
        var rebound = prompts.Resolve(action, style);
        Assert.That(rebound, Is.Not.EqualTo(original));
        Assert.That(label.text, Does.Contain(rebound));

        prompts.SetContext(new InputPromptContext(gamepad));
        var controllerPrompt = prompts.Resolve(action, style);
        Assert.That(controllerPrompt, Is.Not.EqualTo(rebound));
        Assert.That(label.text, Does.Contain("Toggle").And.Contain(controllerPrompt));

        int nativeClicks = 0;
        int shortcuts = 0;
        view.Button.onClick.AddListener(() => nativeClicks++);
        action.performed += _ => shortcuts++;
        var click = new PointerEventData(events) { button = PointerEventData.InputButton.Left };
        view.Button.OnPointerClick(click);
        Assert.That(nativeClicks, Is.EqualTo(1));
        Assert.That(shortcuts, Is.Zero, "The native button must not synthesize another input action.");

        view.SetAvailability(true, false);
        view.Button.OnPointerClick(click);
        Assert.That(nativeClicks, Is.EqualTo(1), "An unavailable command cannot be clicked.");
        view.SetAvailability(false, false);
        view.SetAvailability(true, true);
        view.Button.OnPointerClick(click);
        Assert.That(nativeClicks, Is.EqualTo(2));
        view.Clear();
        prompts.SetContext(new InputPromptContext(fixture.TestKeyboard));
        Assert.That(label.text, Is.Empty, "Retired views clear their prompt and stop following binding changes.");
      }
      finally
      {
        unregister?.Invoke();
        Object.DestroyImmediate(root);
        if (gamepad.added) InputSystem.RemoveDevice(gamepad);
        if (previousGamepad != null && previousGamepad.added) previousGamepad.MakeCurrent();
      }
    }

    [Test]
    public void NativeGlyphInputActionShowsAlternateOutsidePrimaryHold()
    {
      RequireNoDirectPolicyInputOwner();
      using var fixture = new Fixture();
      using var submit = new InputAction("Submit", InputActionType.Button, "<Keyboard>/enter");
      using var cancel = new InputAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
      using var third = new InputAction("Third", InputActionType.Button, "<Keyboard>/z");
      submit.Enable();
      cancel.Enable();
      third.Enable();
      using var prompts = new InputPromptService();
      prompts.SetContext(new InputPromptContext(fixture.TestKeyboard));
      const InputPromptStyle style = InputPromptStyle.GlyphAndName;
      const string caption = "No";
      var root = new GameObject("Native glyph action with alternate");
      Action unregister = null;
      try
      {
        var events = AddDirectPolicyEventSystem(root, out unregister);
        var view = CreateGlyphActionView(root.transform, caption, out var label);
        void AssertPrompt(string expected, string reason = null)
        {
          Assert.That(label.text, Does.StartWith(caption + " "));
          Assert.That(label.text.Substring(caption.Length).TrimStart(), Is.EqualTo(expected), reason);
        }
        view.BindNative(prompts, submit, caption, style: style, showHold: true, alternateAction: cancel);

        var primary = prompts.Resolve(submit, style);
        var alternate = prompts.Resolve(cancel, style);
        var thirdGlyph = prompts.Resolve(third, style);
        Assert.That(primary, Is.Not.Empty.And.Not.EqualTo(alternate));
        Assert.That(alternate, Is.Not.Empty);
        Assert.That(thirdGlyph, Is.Not.Empty.And.Not.EqualTo(primary).And.Not.EqualTo(alternate));
        var heldGlyph = $"<link=\"InputActionGlyph\">{primary}</link>";
        AssertPrompt($"{heldGlyph} {alternate}");

        events.SetSelectedGameObject(view.Button.gameObject);
        view.BindNative(prompts, submit, caption, style: style, showHold: true, alternateAction: cancel, thirdAction: third);
        Assert.That(events.currentSelectedGameObject, Is.SameAs(view.Button.gameObject));
        AssertPrompt($"{heldGlyph} {alternate} {thirdGlyph}");

        cancel.ApplyBindingOverride(0, "<Keyboard>/tab");
        InputSystem.Update();
        var rebound = prompts.Resolve(cancel, style);
        Assert.That(rebound, Is.Not.EqualTo(alternate));
        AssertPrompt($"{heldGlyph} {rebound} {thirdGlyph}");

        third.ApplyBindingOverride(0, "<Keyboard>/tab");
        InputSystem.Update();
        AssertPrompt($"{heldGlyph} {rebound}", "The last two glyphs can resolve to the same key.");

        cancel.ApplyBindingOverride(0, "<Keyboard>/enter");
        third.ApplyBindingOverride(0, "<Keyboard>/enter");
        InputSystem.Update();
        AssertPrompt(heldGlyph, "One physical binding is displayed once.");

        view.Clear();
        Assert.That(events.currentSelectedGameObject, Is.Null, "An explicit clear still retires the button.");
      }
      finally
      {
        unregister?.Invoke();
        Object.DestroyImmediate(root);
      }
    }

    [Test]
    public void GlyphInputActionStripUsesAuthoredOrderAndUpdatesItsButtons()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var scope = new object();
      var context = NewContext();
      var save = NewCommand();
      var back = NewCommand();
      InputCommand Direct(InputCommandId id, string caption, bool enabled)
        => InputCommand.Create(id, scope, new InputCommandState(true, enabled, caption),
          (_, __, ___) => UniTask.FromResult(InputInvocationResult.Invoked));
      InputContextSpec Spec(bool canSave) => new InputContextSpec(scope, context, 10, false, true,
        Array.Empty<InputContextClaim>(), directCommands: new[] { Direct(save, "Save", canSave), Direct(back, "Back", true) });
      using var lease = fixture.Register(Spec(true));
      using var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var root = new GameObject("Glyph action strip", typeof(RectTransform));
      try
      {
        var strip = root.AddComponent<GlyphInputActionStrip>();
        var first = CreateGlyphActionView(root.transform, "First", out var firstLabel);
        var second = CreateGlyphActionView(root.transform, "Second", out var secondLabel);
        strip.SetActions(new[] { first, second });
        strip.Bind(actions, lease, new InputDirectGestureRouter(fixture.Router), new[] { back, save });

        Assert.That(firstLabel.text, Does.Contain("Back"));
        Assert.That(secondLabel.text, Does.Contain("Save"));
        Assert.That(second.Button.interactable, Is.True);

        Assert.That(lease.TryReplace(Spec(false), out var error), Is.True, error);
        Assert.That(firstLabel.text, Does.Contain("Back"));
        Assert.That(first.Button.interactable, Is.True);
        Assert.That(secondLabel.text, Does.Contain("Save"));
        Assert.That(second.Button.interactable, Is.False);

        Assert.That(lease.TryReplace(Spec(true), out error), Is.True, error);
        Assert.That(second.Button.interactable, Is.True);
      }
      finally { Object.DestroyImmediate(root); }
    }

    [Test]
    public void GlyphInputActionReenabledAfterOwnerRetiresClearsItsBinding()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var target = new object();
      var id = NewCommand();
      var command = InputCommand.Create(id, target, new InputCommandState(true, true, "Go Back"),
        (_, __, ___) => UniTask.FromResult(InputInvocationResult.Invoked));
      using var lease = fixture.Register(new InputContextSpec(target, NewContext(), 10, false, true,
        Array.Empty<InputContextClaim>(), directCommands: new[] { command }));
      var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var root = new GameObject("Retired glyph action");
      try
      {
        var view = CreateGlyphActionView(root.transform, "Go Back", out var label);
        view.Bind(actions, id, new InputDirectGestureRouter(fixture.Router), lease);
        view.gameObject.SetActive(false);
        actions.Dispose();
        view.gameObject.SetActive(true);
        Assert.That(view.Button.interactable, Is.False);
        Assert.That(label.text, Is.Empty);
      }
      finally
      {
        actions.Dispose();
        Object.DestroyImmediate(root);
      }
    }

    [Test]
    public void GlyphInputActionWithPointerShortcutInvokesOnlyOnce()
    {
      RequireNoDirectPolicyInputOwner();
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var previousMouse = Mouse.current;
      var mouse = InputSystem.AddDevice<Mouse>();
      var root = new GameObject("Glyph action with a mouse shortcut");
      Action unregister = null;
      try
      {
        var events = AddDirectPolicyEventSystem(root, out unregister);
        fixture.ExecutionSource.RuntimeActions.devices = new InputDevice[] { fixture.TestKeyboard, mouse };
        var shortcut = fixture.ExecutionSource.ResolveRuntimeAction(fixture.HighAction);
        shortcut.Disable();
        shortcut.AddBinding("<Mouse>/leftButton");
        shortcut.Enable();
        var target = new object();
        int calls = 0;
        var id = NewCommand();
        var command = InputCommand.Create(id, target, new InputCommandState(true, true, "Use"),
          (_, __, ___) =>
          {
            calls++;
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(fixture.Role, shortcut, command);
        using var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, true, claim));
        using var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        var view = CreateGlyphActionView(root.transform, "Use", out _);
        view.Bind(actions, id, new InputDirectGestureRouter(fixture.Router), lease);
        var pointer = new ExtendedPointerEventData(events)
        {
          button = PointerEventData.InputButton.Left,
          pointerId = mouse.deviceId,
          device = mouse
        };

        InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
        InputSystem.Update();
        Assert.That(calls, Is.EqualTo(1), "The physical shortcut already ran through the coordinator.");
        ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
        InputSystem.QueueStateEvent(mouse, new MouseState());
        InputSystem.Update();
        ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        Assert.That(calls, Is.EqualTo(1), "The pointer click must not invoke the exact same shortcut again.");
      }
      finally
      {
        unregister?.Invoke();
        Object.DestroyImmediate(root);
        if (mouse.added) InputSystem.RemoveDevice(mouse);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
      }
    }

    [Test]
    public void GlyphInputActionRoutesPointerHoldThroughTheScopedCommandExactlyOnce()
    {
      RequireNoDirectPolicyInputOwner();
      var scheduler = new DirectPolicyScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var previousMouse = Mouse.current;
      var mouse = InputSystem.AddDevice<Mouse>();
      var root = new GameObject("Held glyph action");
      Action unregister = null;
      try
      {
        var events = AddDirectPolicyEventSystem(root, out unregister);
        var scope = new object();
        int calls = 0;
        var id = NewCommand();
        var command = InputCommand.Create(id, scope, new InputCommandState(true, true, "Go Back"),
          (_, origin, __) =>
          {
            Assert.That(origin, Is.EqualTo(InputCommandOrigin.Pointer));
            calls++;
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(fixture.Role, fixture.HighAction, command,
          new InputGestureId(Guid.NewGuid()), CreateHoldOnly(assets));
        using var lease = fixture.Register(fixture.Spec(scope, NewContext(), 10, false, true, claim));
        using var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts);
        var view = CreateGlyphActionView(root.transform, "Go Back", out _);
        view.Bind(actions, id, new InputDirectGestureRouter(fixture.Router), lease);
        var pointer = new ExtendedPointerEventData(events)
        {
          button = PointerEventData.InputButton.Left,
          pointerId = mouse.deviceId,
          device = mouse
        };

        void SetMouse(bool pressed)
        {
          var state = pressed ? new MouseState().WithButton(MouseButton.Left) : new MouseState();
          InputSystem.QueueStateEvent(mouse, state, scheduler.Now);
          InputSystem.Update();
          Assert.That(mouse.leftButton.isPressed, Is.EqualTo(pressed));
        }

        void ReleaseAndClick()
        {
          SetMouse(false);
          ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
          ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }

        scheduler.SynchronizeToInputClock();
        SetMouse(true);
        Assert.That(ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerDownHandler), Is.True);
        scheduler.AdvanceBy(.2);
        Assert.That(calls, Is.Zero);
        ReleaseAndClick();
        scheduler.AdvanceBy(1);
        Assert.That(calls, Is.Zero, "A tap or a synthesized stock-button click cannot complete the hold.");

        SetMouse(true);
        ExecuteEvents.Execute(view.Button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
        scheduler.AdvanceBy(.51);
        Assert.That(calls, Is.EqualTo(1));
        ReleaseAndClick();
        Assert.That(calls, Is.EqualTo(1));
      }
      finally
      {
        unregister?.Invoke();
        Object.DestroyImmediate(root);
        if (mouse.added) InputSystem.RemoveDevice(mouse);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
      }
    }

    private static GlyphInputAction CreateGlyphActionView(Transform parent, string name, out TMP_Text label)
    {
      var item = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
      item.transform.SetParent(parent, false);
      var text = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
      text.transform.SetParent(item.transform, false);
      label = text.GetComponent<TMP_Text>();
      return item.AddComponent<GlyphInputAction>();
    }
  }
}
