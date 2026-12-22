using System;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Settings.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Settings
{
  public sealed class InputBindingMigrationRuleTests
  {
    private const string VersionField = "mtoolkitBindingFormatVersion";
    private InputActionAsset current;
    private InputActionAsset legacy;
    private InputAction action;
    private InputAction oldAction;
    private InputAction unrelated;
    private InputRebinderService rebinder;
    private InputSettingsModule module;

    [SetUp]
    public void Setup()
    {
      current = ScriptableObject.CreateInstance<InputActionAsset>();
      var map = current.AddActionMap("Fixture");
      action = map.AddAction("Confirm", InputActionType.Button);
      action.AddBinding("<Keyboard>/enter");
      action.AddBinding("<Keyboard>/numpadEnter");
      action.AddBinding("<Gamepad>/buttonSouth");
      action.AddBinding("*/{Submit}");
      unrelated = map.AddAction("Unrelated", binding: "<Keyboard>/u");
      legacy = InputActionAsset.FromJson(current.ToJson());
      oldAction = legacy.FindAction(action.id);
      oldAction.ChangeBinding(0).WithPath("*/{Submit}");

      // Explicitly inject a typed rule for this synthetic action. This fixture
      // does not assume any Dirigible asset or authored profile is installed.
      var rule = new InputBindingMigrationRule(action.id, action.bindings[0].id,
        new[] { action.bindings[1].id, action.bindings[2].id, action.bindings[3].id });
      rebinder = new InputRebinderService();
      module = new InputSettingsModule(rebinder, settingsController: null, inputActionAsset: current,
        legacyBindingMigrations: new[] { rule });
    }

    [TearDown]
    public void Cleanup()
    {
      module?.OnShutdown();
      rebinder?.Dispose();
      if (legacy != null) Object.DestroyImmediate(legacy);
      if (current != null) Object.DestroyImmediate(current);
    }

    [TestCase("<Keyboard>/r")]
    [TestCase("")]
    public void LegacyAnchorSuppressesOnlyDeclaredNewSlotsAndRoundTrips(string path)
    {
      oldAction.ApplyBindingOverride(0, new InputBinding {
        overridePath = path, overrideInteractions = "press", overrideProcessors = "scale(factor=0.5)" });
      var oldOther = legacy.FindAction(unrelated.id);
      oldOther.ApplyBindingOverride(0, "<Keyboard>/o");
      string savedLegacy = legacy.SaveBindingOverridesAsJson();
      module.LoadBindingOverridesJson(savedLegacy);
      Assert.That(action.bindings[0].overridePath, Is.EqualTo(path));
      Assert.That(action.bindings[0].overrideInteractions, Is.EqualTo("press"));
      Assert.That(action.bindings[0].overrideProcessors, Is.EqualTo("scale(factor=0.5)"));
      for (int i = 1; i <= 3; ++i)
        Assert.That(string.IsNullOrEmpty(action.bindings[i].effectivePath), Is.True, "Only declared new slot " + i + " is suppressed.");
      Assert.That(unrelated.bindings[0].overridePath, Is.EqualTo("<Keyboard>/o"));
      module.Apply();
      string marked = module.BindingOverridesJson.LastValue;
      Assert.That(marked, Does.Contain("\"" + VersionField + "\""));
      current.RemoveAllBindingOverrides();
      current.LoadBindingOverridesFromJson(marked);
      Assert.That(action.bindings[0].overridePath, Is.EqualTo(path));
      Assert.That(string.IsNullOrEmpty(action.bindings[3].effectivePath), Is.True);
      Assert.That(unrelated.bindings[0].overridePath, Is.EqualTo("<Keyboard>/o"));
      module.LoadBindingOverridesJson(marked);
      action.ApplyBindingOverride(0, "<Keyboard>/t");
      module.Cancel();
      Assert.That(action.bindings[0].overridePath, Is.EqualTo(path));
      Assert.That(string.IsNullOrEmpty(action.bindings[3].effectivePath), Is.True);
    }

    [Test]
    public void ExplicitlySavedNewSlotIsNotOverwrittenByLegacyRule()
    {
      oldAction.ApplyBindingOverride(0, "<Keyboard>/r");
      oldAction.ApplyBindingOverride(1, "<Keyboard>/t");
      module.LoadBindingOverridesJson(legacy.SaveBindingOverridesAsJson());
      Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(action.bindings[1].overridePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(string.IsNullOrEmpty(action.bindings[2].effectivePath), Is.True);
      Assert.That(string.IsNullOrEmpty(action.bindings[3].effectivePath), Is.True);
    }

    [Test]
    public void ModernPrimaryOnlyIsDistinctFromIndistinguishableLegacyRaw()
    {
      oldAction.ApplyBindingOverride(0, "<Keyboard>/r");
      action.ApplyBindingOverride(0, "<Keyboard>/r");
      Assert.That(current.SaveBindingOverridesAsJson(), Is.EqualTo(legacy.SaveBindingOverridesAsJson()),
        "Raw Unity override JSON contains no authored-path provenance.");
      module.Apply();
      string marked = module.BindingOverridesJson.LastValue;
      Assert.That(marked, Does.Contain("\"" + VersionField + "\""));
      action.RemoveAllBindingOverrides();
      module.LoadBindingOverridesJson(marked);
      Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(action.bindings[1].effectivePath, Is.EqualTo("<Keyboard>/numpadEnter"));
      Assert.That(action.bindings[2].effectivePath, Is.EqualTo("<Gamepad>/buttonSouth"));
      Assert.That(action.bindings[3].effectivePath, Is.EqualTo("*/{Submit}"));
    }

    [Test]
    public void InvalidOrFutureFormatLeavesExecutionAndBaselineUntouched()
    {
      action.ApplyBindingOverride(0, "<Keyboard>/r");
      module.Apply();
      string baseline = module.BindingOverridesJson.LastValue;
      Assert.That(CaptureException(() => module.LoadBindingOverridesJson("invalid-json")), Is.Not.Null);
      Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(module.BindingOverridesJson.LastValue, Is.EqualTo(baseline));
      Assert.That(CaptureException(() => module.LoadBindingOverridesJson("{\"bindings\":[],\"" + VersionField + "\":999}")), Is.Not.Null);
      Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(module.BindingOverridesJson.LastValue, Is.EqualTo(baseline));
    }

    private static Exception CaptureException(Action operation)
    {
      try { operation(); return null; }
      catch (Exception error) { return error; }
    }
  }
}
