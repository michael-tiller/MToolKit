// Exercises the actual initializer with an isolated asset and settings transaction.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Components;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Settings;
using MToolKit.Runtime.Settings.Input;
using MToolKit.Runtime.Settings.Interfaces;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using TMPro;
using UnityEngine.UI;
using VContainer;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class InputSettingsInitializerExecutionIdentityTests
  {
    [UnityTest]
    public IEnumerator OwnedAuthoredSourceUsesExecutionRowsSettingsRebinderAndTransaction()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      var row = fixture.Row();
      Assert.That(fixture.Action(row), Is.SameAs(fixture.RuntimeNext),
        "The authored action resolves to the execution clone before building rows.");
      Assert.That(fixture.RowRebinder(row), Is.SameAs(fixture.SettingsRebinder),
        "The row uses the existing settings transaction's rebinder.");
      var context = new InputPromptContext(bindingGroup: "Keyboard&Mouse");
      string before = fixture.SharedPrompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context);
      int promptChanges = 0;
      using var changed = fixture.SharedPrompts.Changed.Subscribe(_ => promptChanges++);
      fixture.CompleteCandidate(fixture.SettingsRebinder, fixture.RuntimeNext, fixture.Keyboard.tKey);
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(fixture.AuthoredNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.ForeignNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.Settings.InputSettings.BindingOverridesJson.Value, Does.Contain(fixture.RuntimeNext.bindings[0].id.ToString()));
      Assert.That(promptChanges, Is.GreaterThan(0));
      Assert.That(fixture.SharedPrompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context), Is.Not.EqualTo(before));
      fixture.Settings.InputSettings.Apply();
      fixture.CompleteCandidate(fixture.SettingsRebinder, fixture.RuntimeNext, fixture.Keyboard.yKey);
      fixture.Settings.InputSettings.Cancel();
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"), "Cancel restores the applied transaction.");
    }

    [UnityTest]
    public IEnumerator ForeignSameGuidRetainsOwnActionAndLiveRowDisplay()
    {
      using var fixture = new Fixture();
      Assert.That(fixture.ForeignNext.id, Is.EqualTo(fixture.AuthoredNext.id));
      Assert.That(fixture.Input.ResolveRuntimeAction(fixture.ForeignNext), Is.SameAs(fixture.ForeignNext));
      yield return fixture.Configure(fixture.Foreign).ToCoroutine();
      var row = fixture.Row();
      Assert.That(fixture.Action(row), Is.SameAs(fixture.ForeignNext));
      var foreignRebinder = fixture.RowRebinder(row);
      Assert.That(foreignRebinder, Is.Not.Null);

      var prompts = fixture.RowPrompts(row);
      Assert.That(prompts, Is.SameAs(fixture.SharedPrompts), "Foreign rows retain the injected presentation configuration.");
      string before = row.TextPrimary.text;
      Assert.That(before, Does.StartWith("localized-"), "The configured localizer renders the foreign binding.");
      Assert.That(before, Is.Not.Empty, "The actual foreign row renders before rebinding.");
      string draft = fixture.Settings.InputSettings.BindingOverridesJson.Value;
      fixture.CompleteCandidate(foreignRebinder, fixture.ForeignNext, fixture.Keyboard.tKey);
      Assert.That(fixture.ForeignNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.Settings.InputSettings.BindingOverridesJson.Value, Is.EqualTo(draft));
      Assert.That(row.TextPrimary.text, Is.Not.EqualTo(before), "The visible foreign row refreshes after rebinding.");
      Assert.That(row.TextPrimary.text, Does.StartWith("localized-"), "Rebinding retains the configured localizer.");
    }

    [UnityTest]
    public IEnumerator InitializerDisposalDoesNotCancelAnotherOwnerOrDisposeSettingsRebinder()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      Assert.That(fixture.RowRebinder(fixture.Row()), Is.SameAs(fixture.SettingsRebinder));
      Assert.That(fixture.SettingsRebinder.StartInteractiveRebinding(fixture.RuntimeNext, 0), Is.True);
      fixture.DestroyInitializer();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True,
        "An unrelated settings-owned capture must survive view disposal.");
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.tKey);
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(fixture.Settings.InputSettings.BindingOverridesJson.Value, Does.Contain(fixture.RuntimeNext.bindings[0].id.ToString()));
    }

    private sealed class FixtureLocalizer : IInputPromptLocalizer
    {
      public int Calls { get; private set; }
      public string GetName(string key, string fallback) { Calls++; return "localized-" + fallback; }
    }

    private sealed class Fixture : IDisposable
    {
      private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
      private static readonly Type InitializerType = typeof(InputSettingsInitializer);
      private static readonly FieldInfo ComponentField = typeof(BindingComponentElement).GetField("bindingComponent", Private);
      private static readonly FieldInfo RebinderField = typeof(BindingComponentElement).GetField("rebinderService", Private);
      private static readonly FieldInfo PromptsField = typeof(BindingComponentElement).GetField("prompts", Private);
      private static readonly FieldInfo OperationField = typeof(InputRebinderService).GetField("currentRebindingOperation", Private);
      private readonly GameObject root;
      private readonly Transform container;
      private readonly BindingComponentElement componentPrefab;
      private readonly KeybindListElement keybindPrefab;
      private readonly IObjectResolver resolver;
      private InputSettingsInitializer initializer;
      private readonly Keyboard oldKeyboard;
      public readonly Keyboard Keyboard;
      public readonly InputActionAsset Authored, Foreign;
      public readonly InputAction AuthoredNext, ForeignNext, RuntimeNext;
      public readonly InputService Input;
      public readonly InputRebinderService SettingsRebinder;
      public readonly SettingsSystem Settings;
      public readonly InputPromptService SharedPrompts;
      public readonly FixtureLocalizer Localizer = new FixtureLocalizer();

      public Fixture()
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "The package fixture must not alter a live PlayerInput.");
        Assert.That(ComponentField, Is.Not.Null);
        Assert.That(RebinderField, Is.Not.Null);
        Assert.That(PromptsField, Is.Not.Null);
        Assert.That(OperationField, Is.Not.Null);
        oldKeyboard = UnityEngine.InputSystem.Keyboard.current;
        try
        {
        Keyboard = InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        Authored = ScriptableObject.CreateInstance<InputActionAsset>();
        AuthoredNext = Authored.AddActionMap("UI").AddAction("Next", InputActionType.Button, "<Keyboard>/q", groups: "Keyboard&Mouse");
        AuthoredNext.AddBinding("<Keyboard>/pageDown", groups: "Keyboard&Mouse");
        AuthoredNext.AddBinding("<Gamepad>/rightShoulder", groups: "Gamepad");
        _ = AuthoredNext.id;
        Foreign = InputActionAsset.FromJson(Authored.ToJson());
        ForeignNext = Foreign.FindAction(AuthoredNext.id);
        Assert.That(ForeignNext, Is.Not.Null);
        Input = new InputService();
        Input.Initialize(Authored);
        Input.RuntimeActions.devices = new InputDevice[] { Keyboard };
        Foreign.devices = new InputDevice[] { Keyboard };
        RuntimeNext = Input.ResolveRuntimeAction(AuthoredNext);
        SettingsRebinder = new InputRebinderService(Input);
        Settings = new SettingsSystem(SettingsRebinder, null, Input.RuntimeActions);
        SharedPrompts = new InputPromptService(actionSource: Input, bindingChanges: SettingsRebinder, actions: Input.RuntimeActions, localizer: Localizer);
        var builder = new ContainerBuilder();
        builder.RegisterInstance(Input).As<IInputActionSource>();
        builder.RegisterInstance(Settings).As<ISettingsSystem>();
        builder.RegisterInstance(SharedPrompts).As<IInputPromptService>();
        resolver = builder.Build();
        root = new GameObject("Owned InputSettingsInitializer fixture");
        container = new GameObject("Rows").transform;
        container.SetParent(root.transform, false);
        var componentTemplate = new GameObject("Component template");
        componentTemplate.SetActive(false);
        componentTemplate.transform.SetParent(root.transform, false);
        componentPrefab = componentTemplate.AddComponent<BindingComponentElement>();
        AddTemplateControls(componentTemplate, componentPrefab);
        var keybindTemplate = new GameObject("Keybind template");
        keybindTemplate.SetActive(false);
        keybindTemplate.transform.SetParent(root.transform, false);
        keybindPrefab = keybindTemplate.AddComponent<KeybindListElement>();
        initializer = root.AddComponent<InputSettingsInitializer>();
        Set("keybindContainer", container);
        Set("bindingComponentElementPrefab", componentPrefab);
        Set("keybindListElementPrefab", keybindPrefab);
        resolver.Inject(initializer);
        }
        catch { Dispose(); throw; }
      }

      public UniTask Configure(InputActionAsset configured)
      {
        Set("inputActionAsset", configured);
        return initializer.ConfigureAsync();
      }
      public BindingComponentElement Row()
      {
        var rows = container.GetComponentsInChildren<BindingComponentElement>(true);
        Assert.That(rows.Length, Is.EqualTo(1), "The synthetic UI asset contains one ordinary row.");
        return rows[0];
      }
      public InputAction Action(BindingComponentElement row)
        => ((CompositeBindingHelper.BindingComponent)ComponentField.GetValue(row)).Action;
      public InputRebinderService RowRebinder(BindingComponentElement row) => (InputRebinderService)RebinderField.GetValue(row);
      public IInputPromptService RowPrompts(BindingComponentElement row) => (IInputPromptService)PromptsField.GetValue(row);
      public void DestroyInitializer()
      {
        if (initializer != null) Object.DestroyImmediate(initializer);
        initializer = null;
      }
      public void CompleteCandidate(InputRebinderService rebinder, InputAction action, UnityEngine.InputSystem.Controls.KeyControl key)
      {
        Assert.That(rebinder.StartInteractiveRebinding(action, 0), Is.True);
        CompleteCurrent(rebinder, key);
      }
      public void CompleteCurrent(InputRebinderService rebinder, UnityEngine.InputSystem.Controls.KeyControl key)
      {
        var operation = (InputActionRebindingExtensions.RebindingOperation)OperationField.GetValue(rebinder);
        Assert.That(operation, Is.Not.Null);
        // Real Unity rebinding candidate path, as in InputBindingTransactionTests; this is not a physical-device test.
        operation.AddCandidate(key, score: 1f, magnitude: 1f);
        operation.Complete();
        Assert.That(rebinder.IsRebinding, Is.False);
      }
      private static void AddTemplateControls(GameObject template, BindingComponentElement component)
      {
        void AddButton(string property)
        {
          var control = new GameObject(property, typeof(RectTransform), typeof(Image), typeof(Button));
          control.GetComponent<Button>().targetGraphic = control.GetComponent<Image>();
          control.transform.SetParent(template.transform, false);
          var field = typeof(BindingComponentElement).GetField("<" + property + ">k__BackingField", Private);
          Assert.That(field, Is.Not.Null);
          field.SetValue(component, control.GetComponent<Button>());
        }
        AddButton("ButtonPrimary"); AddButton("ButtonSecondary"); AddButton("ButtonGamepad");
        var text = new GameObject("Primary text", typeof(RectTransform), typeof(TextMeshProUGUI));
        text.transform.SetParent(template.transform, false);
        var textField = typeof(BindingComponentElement).GetField("<TextPrimary>k__BackingField", Private);
        Assert.That(textField, Is.Not.Null);
        textField.SetValue(component, text.GetComponent<TextMeshProUGUI>());
      }
      private void Set(string name, object value)
      {
        var field = InitializerType.GetField(name, Private);
        Assert.That(field, Is.Not.Null, "Missing actual initializer field " + name);
        field.SetValue(initializer, value);
      }
      public void Dispose()
      {
        var failures = new List<Exception>();
        void Cleanup(System.Action action) { try { action(); } catch (Exception error) { failures.Add(error); } }
        Cleanup(() => { if (root != null) Object.DestroyImmediate(root); });
        Cleanup(() => resolver?.Dispose());
        Cleanup(() => SharedPrompts?.Dispose());
        Cleanup(() => Settings?.Dispose());
        Cleanup(() => SettingsRebinder?.Dispose());
        Cleanup(() => Input?.Dispose());
        Cleanup(() => { if (Foreign != null) Object.DestroyImmediate(Foreign); });
        Cleanup(() => { if (Authored != null) Object.DestroyImmediate(Authored); });
        Cleanup(() => { if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard); });
        Cleanup(() => { if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent(); });
        if (failures.Count > 0) throw new AggregateException("Initializer fixture cleanup failed.", failures);
      }
    }
  }
}
