using System;
using System.Collections.Generic;
using System.Linq;
using MToolKit.ContextMenus;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Presentation;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenus
{
  public sealed class ContextualMenuGlyphTests
  {
    [Test]
    public void HintsUseContextualRuntimeRolesAndRefreshAfterRebinding()
    {
      using var fixture = new Fixture(includeAuxiliary: true, explicitHints: false);
      Assert.That(fixture.CenterHint, Is.EqualTo("<Keyboard>/space"), "Center must use contextual Submit, not legacy Submit.");
      Assert.That(fixture.HintFor("Aux"), Is.EqualTo("<Keyboard>/q"), "Secondary must use contextual Auxiliary.");
      Assert.That(fixture.HintFor("Close"), Is.EqualTo("<Keyboard>/escape"), "Footer must use contextual Back.");
      Assert.That(fixture.BackControlCount, Is.EqualTo(1), "The presenter must not duplicate its Back/Close control.");
      fixture.Runtime(fixture.SharedSubmit).ApplyBindingOverride("<Keyboard>/z");
      fixture.Prompts.Notify();
      Assert.That(fixture.CenterHint, Is.EqualTo("<Keyboard>/z"), "An active prompt must follow the rebound execution action.");
      Assert.That(fixture.SharedSubmit.bindings[0].overridePath, Is.Null, "Prompt resolution must not mutate authored bindings.");
      Assert.That(fixture.Prompts.AllGlyphOnly, Is.True);
    }

    [Test]
    public void ExplicitActionHintsOverrideContextualRoles()
    {
      using var fixture = new Fixture(includeAuxiliary: true, explicitHints: true);
      Assert.That(fixture.CenterHint, Is.EqualTo("<Keyboard>/x"));
      Assert.That(fixture.HintFor("Aux"), Is.EqualTo("<Keyboard>/y"));
    }

    [Test]
    public void MissingContextualRoleDoesNotExposeLegacyHint()
    {
      using var fixture = new Fixture(includeAuxiliary: false, explicitHints: false);
      Assert.That(fixture.HintFor("Aux"), Is.Empty, "An inactive legacy Auxiliary binding must not be displayed.");
    }

    private sealed class PathPromptService : IInputPromptService, IDisposable
    {
      private readonly Subject<Unit> changed = new();
      public bool AllGlyphOnly { get; private set; } = true;
      public Observable<Unit> Changed => changed;
      public InputPromptContext Context => default;
      public string Resolve(InputAction action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
      { AllGlyphOnly &= style == InputPromptStyle.Glyph; return action == null || action.bindings.Count == 0 ? string.Empty : action.bindings[0].effectivePath; }
      public string ResolveReference(InputActionReference action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
        => throw new AssertionException("The execution action must be resolved before displaying its hint.");
      public string ResolvePath(string path, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null) => path;
      public string Localize(string key, string fallback, params object[] arguments) => fallback;
      public string Compose(string key, string fallback, params InputPromptArgument[] arguments) => fallback;
      public IDisposable Bind(TMP_Text text, Func<string> render)
      { text.text = render(); return changed.Subscribe(_ => { if (text != null) text.text = render(); }); }
      public void Notify() => changed.OnNext(Unit.Default);
      public void Dispose() => changed.Dispose();
    }

    private sealed class Fixture : IDisposable
    {
      private readonly List<Object> objects = new();
      private readonly Keyboard previousKeyboard = Keyboard.current;
      private readonly Keyboard keyboard;
      private readonly InputService source;
      private readonly ContextualInputCoordinator coordinator;
      private readonly ContextMenuHostService host;
      public InputAction SharedSubmit { get; }
      public PathPromptService Prompts { get; } = new();
      public string CenterHint => host.Presenter.Root.GetComponentInChildren<MenuCenterWidget>(true).BindingHint.text;
      public int BackControlCount => Widgets().Count(widget => widget.Label != null &&
        (widget.Label.text == "Back" || widget.Label.text == "Close") && widget.gameObject.activeInHierarchy);
      public string HintFor(string label)
      {
        var widget = Widgets().First(item => item.Label != null && item.Label.text == label && item.gameObject.activeInHierarchy);
        return widget.BindingHint != null && widget.BindingHint.gameObject.activeSelf ? widget.BindingHint.text : string.Empty;
      }
      private IEnumerable<MenuActionWidget> Widgets() => host.Presenter.Root.GetComponentsInChildren<MenuActionWidget>(true);
      public InputAction Runtime(InputAction authored) => source.ResolveRuntimeAction(authored);

      public Fixture(bool includeAuxiliary, bool explicitHints)
      {
        keyboard = InputSystem.AddDevice<Keyboard>();
        var asset = Own(ScriptableObject.CreateInstance<InputActionAsset>());
        var map = asset.AddActionMap("UI");
        InputAction Add(string name, string key) => map.AddAction(name, InputActionType.Button, "<Keyboard>/" + key);
        SharedSubmit = Add("Shared Submit", "space");
        var sharedBack = Add("Shared Back", "escape");
        var sharedAuxiliary = Add("Shared Auxiliary", "q");
        var legacySubmit = Add("Legacy Submit", "enter");
        var legacyBack = Add("Legacy Back", "backspace");
        var legacyAuxiliary = Add("Legacy Auxiliary", "r");
        var explicitSubmit = Add("Explicit Submit", "x");
        var explicitAuxiliary = Add("Explicit Auxiliary", "y");
        InputActionReference Ref(InputAction action) => Own(InputActionReference.Create(action));
        var activation = Own(ScriptableObject.CreateInstance<InputPressActivation>());
        var inputProfile = Own(ScriptableObject.CreateInstance<InputContextProfile>());
        var data = new SerializedObject(inputProfile); var bindings = data.FindProperty("bindings");
        bindings.arraySize = includeAuxiliary ? 3 : 2;
        void Bind(int index, InputRoleId id, InputAction action)
        {
          var role = Own(ScriptableObject.CreateInstance<InputRoleDefinition>());
          var roleData = new SerializedObject(role); roleData.FindProperty("stableGuid").stringValue = id.Value.ToString("D");
          roleData.ApplyModifiedPropertiesWithoutUndo();
          var binding = bindings.GetArrayElementAtIndex(index);
          binding.FindPropertyRelative("stableGestureGuid").stringValue = Guid.NewGuid().ToString("D");
          binding.FindPropertyRelative("role").objectReferenceValue = role;
          binding.FindPropertyRelative("action").objectReferenceValue = Ref(action);
          binding.FindPropertyRelative("activation").objectReferenceValue = activation;
        }
        Bind(0, InputStandardRoles.Submit, SharedSubmit); Bind(1, InputStandardRoles.Back, sharedBack);
        if (includeAuxiliary) Bind(2, InputStandardRoles.Auxiliary, sharedAuxiliary);
        data.ApplyModifiedPropertiesWithoutUndo();
        source = new InputService(); source.Initialize(asset); source.RuntimeActions.devices = new InputDevice[] { keyboard };
        coordinator = new ContextualInputCoordinator(source);
        var menuProfile = Own(ScriptableObject.CreateInstance<MenuProfile>());
        menuProfile.ContextInputProfile = inputProfile;
        menuProfile.InputBindings.Configure(submit: Ref(legacySubmit), back: Ref(legacyBack), secondary: new[] { Ref(legacyAuxiliary) });
        var prefab = Own(new GameObject("context glyph presenter", typeof(RectTransform), typeof(RadialMenuPresenter)));
        menuProfile.PresenterPrefab = prefab;
        var config = Own(ScriptableObject.CreateInstance<MenuHostConfig>()); config.DefaultProfile = menuProfile;
        var canvasObject = Own(new GameObject("context glyph canvas", typeof(RectTransform), typeof(Canvas)));
        var canvas = canvasObject.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
        ((RectTransform)canvas.transform).sizeDelta = new Vector2(1200, 900);
        var aux = new MenuAction("aux", new MenuLabel("Aux"), new MenuCommandBehavior(_ => { }, MenuActionOutcome.Keep),
          bindingHint: explicitHints ? Ref(explicitAuxiliary) : null);
        var owner = new MenuAction("owner", new MenuLabel("Owner"), new MenuCommandBehavior(_ => { }, MenuActionOutcome.Keep),
          secondaryActions: new[] { aux }, bindingHint: explicitHints ? Ref(explicitSubmit) : null);
        host = new ContextMenuHostService(config, actions: source, prompts: Prompts, coordinator: coordinator);
        host.OpenAsync(new MenuOpenRequest(new[] { owner }, new MenuContext(), canvas, Vector2.zero)).GetAwaiter().GetResult();
        Assert.That(host.IsOpen, Is.True);
      }

      private T Own<T>(T value) where T : Object { objects.Add(value); return value; }
      public void Dispose()
      {
        host?.Dispose(); coordinator?.Dispose(); source?.Dispose(); Prompts.Dispose();
        for (int i = objects.Count - 1; i >= 0; i--) if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
      }
    }
  }
}
