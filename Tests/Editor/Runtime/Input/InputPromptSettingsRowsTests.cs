using System;
using System.Collections.Generic;
using System.Reflection;
using MToolKit.Runtime.Components;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputPromptSettingsRowsTests
  {
    private GameObject root;
    private InputActionAsset asset;
    private InputAction action;
    private RowPrompts prompts;
    private InputActionReference reference;

    [SetUp]
    public void SetUp()
    {
      root = new GameObject("Input prompt settings rows");
      root.SetActive(false);
      asset = ScriptableObject.CreateInstance<InputActionAsset>();
      action = asset.AddActionMap("Player").AddAction("Pause");
      action.AddBinding("<Keyboard>/enter");
      action.AddBinding("<Keyboard>/space");
      action.AddBinding("<Gamepad>/buttonNorth");
      reference = InputActionReference.Create(action);
      prompts = new RowPrompts();
      prompts.Localizer.Value = "Entrée";
    }

    [TearDown]
    public void TearDown()
    {
      foreach (var row in root.GetComponents<MonoBehaviour>())
        Lifecycle(row, "OnDisable");
      Object.DestroyImmediate(root);
      prompts.Dispose();
      Object.DestroyImmediate(reference);
      Object.DestroyImmediate(asset);
    }

    [Test]
    public void ActionRow_LocalizesExplicitSlotsAndRefreshesWithoutUiReconstruction()
    {
      var row = root.AddComponent<KeybindListElement>();
      Configure(row, "TextKeybind", "TextButton", "TextButtonAlt", "TextButtonGamepad");
      ConfigureIcons(row, "IconButton", "IconButtonAlt", "IconButtonGamepad");
      row.Initialize(reference, inputPrompts: prompts);
      Enable(row);
      Assert.That(row.TextButton.text, Is.EqualTo("Entrée"));
      Assert.That(prompts.SelectedBindings, Does.Contain(0));
      Assert.That(prompts.SelectedBindings, Does.Contain(1));
      Assert.That(prompts.SelectedBindings, Does.Contain(2));
      Assert.That(action.enabled, Is.False);
      var sameText = row.TextButton;
      prompts.Localizer.Value = "Enter";
      prompts.Notify();
      Assert.That(row.TextButton, Is.SameAs(sameText));
      Assert.That(row.TextButton.text, Is.EqualTo("Enter"));
      Disable(row);
      prompts.Localizer.Value = "Entrée";
      prompts.Notify();
      Assert.That(row.TextButton.text, Is.EqualTo("Enter"), "Disabled rows release their prompt subscription.");
      Enable(row);
      Assert.That(row.TextButton.text, Is.EqualTo("Entrée"));
    }

    [Test]
    public void GroupedRow_LocalizesSelectedBindingAndReleasesSubscriptions()
    {
      var row = root.AddComponent<BindingComponentElement>();
      Configure(row, "TextComponentName", "TextPrimary", "TextSecondary", "TextGamepad");
      ConfigureIcons(row, "IconPrimary", "IconSecondary", "IconGamepad");
      var component = new CompositeBindingHelper.BindingComponent { Action = action, Name = "Pause", DisplayName = "Pause" };
      for (int index = 0; index < 3; index++)
        component.Slots.Add(new CompositeBindingHelper.BindingSlot
        {
          BindingIndex = index, Binding = action.bindings[index], IsGamepad = index == 2
        });
      row.Initialize(component, inputPrompts: prompts);
      Enable(row);
      Assert.That(row.TextPrimary.text, Is.EqualTo("Entrée"));
      Assert.That(row.TextGamepad.text, Is.EqualTo("North"));
      prompts.Localizer.Value = "Enter";
      prompts.Notify();
      Assert.That(row.TextPrimary.text, Is.EqualTo("Enter"));
      Disable(row);
      prompts.Localizer.Value = "Entrée";
      prompts.Notify();
      Assert.That(row.TextPrimary.text, Is.EqualTo("Enter"));
    }

    [Test]
    public void ExplicitLegacyDisplayOptions_RetainNativeDeviceAndOverrideSemantics()
    {
      var row = root.AddComponent<KeybindListElement>();
      Configure(row, "TextKeybind", "TextButton", "TextButtonAlt", "TextButtonGamepad");
      ConfigureIcons(row, "IconButton", "IconButtonAlt", "IconButtonGamepad");
      const InputBinding.DisplayStringOptions options = InputBinding.DisplayStringOptions.DontOmitDevice
        | InputBinding.DisplayStringOptions.IgnoreBindingOverrides | InputBinding.DisplayStringOptions.DontUseShortDisplayNames;
      Set(row, "DisplayStringOptions", options);
      action.ApplyBindingOverride(0, "<Keyboard>/f");
      row.Initialize(reference, inputPrompts: prompts);
      Assert.That(row.TextButton.text, Is.EqualTo(action.GetBindingDisplayString(0, options)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BindingRows_DisplaySharedGlyphsAndRefreshTheReboundSlot(bool grouped)
    {
      action.ChangeBinding(0).WithInteractions("hold");
      prompts.UseGlyphs = true;
      Component row;
      TMP_Text primary;
      TMP_Text gamepad;
      if (grouped)
      {
        var component = root.AddComponent<BindingComponentElement>();
        Configure(component, "TextComponentName", "TextPrimary", "TextSecondary", "TextGamepad");
        ConfigureIcons(component, "IconPrimary", "IconSecondary", "IconGamepad");
        component.Initialize(CompositeBindingHelper.GetGroupedBindingComponents(action)[0], inputPrompts: prompts);
        row = component;
        primary = component.TextPrimary;
        gamepad = component.TextGamepad;
      }
      else
      {
        var element = root.AddComponent<KeybindListElement>();
        Configure(element, "TextKeybind", "TextButton", "TextButtonAlt", "TextButtonGamepad");
        ConfigureIcons(element, "IconButton", "IconButtonAlt", "IconButtonGamepad");
        element.Initialize(reference, inputPrompts: prompts);
        row = element;
        primary = element.TextButton;
        gamepad = element.TextButtonGamepad;
      }
      Enable(row);
      Assert.That(primary.text, Is.EqualTo("Hold " + RowPrompts.Sprite("enter")));
      Assert.That(gamepad.text, Is.EqualTo(RowPrompts.Sprite("buttonNorth")));

      action.ApplyBindingOverride(0, "<Keyboard>/f");
      prompts.Notify();
      Assert.That(primary.text, Is.EqualTo("Hold " + RowPrompts.Sprite("f")));
      Assert.That(gamepad.text, Is.EqualTo(RowPrompts.Sprite("buttonNorth")));
      Assert.That(action.enabled, Is.False);
    }

    [Test]
    public void BindingRows_PreserveTheServicesExplicitPlatformOverride()
    {
      prompts.Platform = InputGlyphPlatform.MacOS;
      var row = root.AddComponent<KeybindListElement>();
      Configure(row, "TextKeybind", "TextButton", "TextButtonAlt", "TextButtonGamepad");
      ConfigureIcons(row, "IconButton", "IconButtonAlt", "IconButtonGamepad");
      row.Initialize(reference, inputPrompts: prompts);
      Enable(row);
      Assert.That(prompts.SelectedPlatforms, Is.Not.Empty);
      Assert.That(prompts.SelectedPlatforms, Is.All.EqualTo(InputGlyphPlatform.MacOS),
        "The shared binding-row adapter must retain the caller's OS preview context.");
    }

    [Test]
    public void ModifierChordsShareOneNamedRowWithTypedRootAndDirectSlots()
    {
      using var shortcuts = new InputAction("Chop", InputActionType.Button);
      shortcuts.AddCompositeBinding("OneModifier")
        .With("modifier", "<Keyboard>/ctrl").With("binding", "<Keyboard>/c");
      shortcuts.AddCompositeBinding("TwoModifiers")
        .With("modifier1", "<Keyboard>/shift").With("modifier2", "<Keyboard>/alt").With("binding", "<Keyboard>/c");
      shortcuts.AddCompositeBinding("OneModifier")
        .With("modifier", "<Gamepad>/leftShoulder").With("binding", "<Gamepad>/buttonSouth");
      shortcuts.AddBinding("<Gamepad>/buttonWest");

      var components = CompositeBindingHelper.GetGroupedBindingComponents(shortcuts);

      Assert.That(components, Has.Count.EqualTo(1));
      var component = components[0];
      Assert.That(component.DisplayName, Is.EqualTo("Chop"));
      Assert.That(component.Slots.ConvertAll(slot => slot.BindingIndex), Is.EqualTo(new[] { 0, 3, 7, 10 }));
      Assert.That(component.Slots.ConvertAll(slot => slot.IsGamepad), Is.EqualTo(new[] { false, false, true, true }));
    }

    [Test]
    public void ModifierChordCaptureStartsAtTheRootAndResetLeavesOtherSlotsIntact()
    {
      using var chord = new InputAction("Chop", InputActionType.Button);
      chord.AddCompositeBinding("OneModifier").With("modifier", "<Keyboard>/ctrl").With("binding", "<Keyboard>/c");
      chord.AddBinding("<Gamepad>/buttonSouth");
      chord.ApplyBindingOverride(3, "<Gamepad>/buttonEast");
      using var rebinder = new InputRebinderService();
      var row = root.AddComponent<BindingComponentElement>();
      Configure(row, "TextComponentName", "TextPrimary", "TextSecondary", "TextGamepad");
      ConfigureButtons(row, "ButtonPrimary", "ButtonSecondary", "ButtonGamepad");
      row.Initialize(CompositeBindingHelper.GetGroupedBindingComponents(chord)[0], rebinder, prompts);
      row.SetRebindingPermission(true);
      Enable(row);
      row.Start();

      Assert.That(row.ButtonPrimary.interactable, Is.True);
      Assert.That(row.ButtonSecondary.interactable, Is.False);
      Assert.That(row.ButtonGamepad.interactable, Is.True);
      Assert.That(prompts.SelectedBindings, Does.Contain(0), "Presentation resolves the composite root for a complete chord.");
      Assert.That(prompts.SelectedBindings, Has.No.Member(1));
      Assert.That(prompts.SelectedBindings, Has.No.Member(2));
      row.ButtonSecondary.onClick.Invoke();
      Assert.That(rebinder.IsRebinding, Is.False);
      Assert.That(chord.bindings.Count, Is.EqualTo(4), "An empty chord slot cannot add an unmodified binding.");

      var previousKeyboard = Keyboard.current;
      var keyboard = InputSystem.AddDevice<Keyboard>();
      try
      {
        row.ButtonPrimary.onClick.Invoke();
        Assert.That(rebinder.IsRebinding, Is.True);
        CompletePart(rebinder, keyboard.leftShiftKey);
        Assert.That(rebinder.IsRebinding, Is.True, "Capture waits for the trigger after selecting a modifier.");
        Assert.That(chord.bindings[1].effectivePath, Is.EqualTo("<Keyboard>/ctrl"));
        CompletePart(rebinder, keyboard.vKey);
        Assert.That(rebinder.IsRebinding, Is.False);
        Assert.That(chord.bindings[1].effectivePath, Is.EqualTo("<Keyboard>/leftShift").IgnoreCase);
        Assert.That(chord.bindings[2].effectivePath, Is.EqualTo("<Keyboard>/v").IgnoreCase);

        row.ResetSlotToDefault(0);
        Assert.That(chord.bindings[1].overridePath, Is.Null);
        Assert.That(chord.bindings[2].overridePath, Is.Null);
        Assert.That(chord.bindings[3].overridePath, Is.EqualTo("<Gamepad>/buttonEast"));
      }
      finally
      {
        rebinder.CancelRebinding();
        InputSystem.RemoveDevice(keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
      }
    }

    [Test]
    public void DirectionalCompositeKeepsItsIndependentNamedRoles()
    {
      using var move = new InputAction("Move", InputActionType.Value);
      move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
        .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");

      var components = CompositeBindingHelper.GetGroupedBindingComponents(move);

      Assert.That(components.ConvertAll(component => component.DisplayName), Is.EqualTo(new[] { "Up", "Down", "Left", "Right" }));
      Assert.That(components.ConvertAll(component => component.Slots[0].BindingIndex), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    }

    private void ConfigureButtons(Component row, params string[] properties)
    {
      foreach (string property in properties)
      {
        var child = new GameObject(property, typeof(RectTransform), typeof(Image), typeof(Button));
        child.transform.SetParent(root.transform, false);
        var button = child.GetComponent<Button>();
        button.targetGraphic = child.GetComponent<Image>();
        Set(row, property, button);
      }
    }

    private static void CompletePart(InputRebinderService rebinder, InputControl control)
    {
      var operation = (InputActionRebindingExtensions.RebindingOperation)typeof(InputRebinderService)
        .GetField("currentRebindingOperation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(rebinder);
      Assert.That(operation, Is.Not.Null);
      operation.AddCandidate(control, score: 1f, magnitude: 1f);
      operation.Complete();
    }

    private void Configure(Component row, params string[] properties)
    {
      foreach (string property in properties)
      {
        var child = new GameObject(property, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        child.transform.SetParent(root.transform, false);
        Set(row, property, child.GetComponent<TextMeshProUGUI>());
      }
    }

    private void ConfigureIcons(Component row, params string[] properties)
    {
      foreach (string property in properties)
      {
        var child = new GameObject(property, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        child.transform.SetParent(root.transform, false);
        Set(row, property, child.GetComponent<Image>());
      }
    }

    private static void Set(object target, string name, object value)
      => target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance).SetValue(target, value);

    private void Enable(Component row)
    {
      root.SetActive(true);
      // Ordinary MonoBehaviours do not consistently receive runtime lifecycle events in
      // synchronous EditMode tests. Exercise the actual methods, as the audio UI tests do.
      // Normalize a possible automatic callback before simulating this enable exactly once.
      Lifecycle(row, "OnDisable");
      Lifecycle(row, "OnEnable");
    }

    private void Disable(Component row)
    {
      root.SetActive(false);
      Lifecycle(row, "OnDisable");
    }

    private static void Lifecycle(Component row, string method)
      => row.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(row, null);

    private sealed class RowPrompts : IInputPromptService, IDisposable
    {
      private readonly Subject<Unit> changed = new();
      public readonly KeyName Localizer = new();
      public readonly List<int> SelectedBindings = new();
      public readonly List<InputGlyphPlatform?> SelectedPlatforms = new();
      public InputGlyphPlatform? Platform;
      public bool UseGlyphs;
      public Observable<Unit> Changed => changed;
      // Row tests exercise localization/slot/lifecycle projection, independently of
      // whichever real controller happens to be connected to the test host.
      public InputPromptContext Context => new InputPromptContext(familyOverride: InputGlyphFamily.Generic).WithPlatform(Platform);
      public void Notify() => changed.OnNext(Unit.Default);
      public string Resolve(InputAction action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
      {
        if (context?.BindingIndex != null) SelectedBindings.Add(context.Value.BindingIndex.Value);
        SelectedPlatforms.Add(context?.PlatformOverride);
        if (UseGlyphs && style == InputPromptStyle.Glyph && context?.BindingIndex is int slot)
        {
          string path = action.bindings[slot].effectivePath;
          return Sprite(path.Substring(path.LastIndexOf('/') + 1));
        }
        return new InputPromptResolver(localizer: Localizer).Resolve(action, style, context ?? Context);
      }
      internal static string Sprite(string name) => "<sprite=\"SettingsRowFixtures\" name=\"" + name + "\">";
      public string ResolveReference(InputActionReference input, InputPromptStyle style = InputPromptStyle.Auto,
        InputPromptContext? context = null) => Resolve(input?.action, style, context);
      public string ResolvePath(string path, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
        => new InputPromptResolver(localizer: Localizer).ResolvePath(path, style, context ?? Context);
      public string Localize(string key, string fallback, params object[] arguments) => fallback;
      public string Compose(string key, string fallback, params InputPromptArgument[] arguments) => fallback;
      public IDisposable Bind(TMP_Text text, Func<string> render) => Disposable.Empty;
      public void Dispose() => changed.Dispose();
    }

    private sealed class KeyName : IInputPromptLocalizer
    {
      public string Value;
      public string GetName(string key, string fallback) => key == "input.key.enter" ? Value : fallback;
    }
  }
}
