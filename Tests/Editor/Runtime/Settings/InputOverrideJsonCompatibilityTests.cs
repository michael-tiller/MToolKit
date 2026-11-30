using MToolKit.Runtime.Input;
using MToolKit.Runtime.Settings.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Settings
{
  public sealed class InputOverrideJsonCompatibilityTests
  {
    private const string VersionField = "mtoolkitBindingFormatVersion";

    [Test]
    public void UnityRawLoaderAcceptsTopLevelVersionAndRetainsOverrideIdentity()
    {
      var source = ScriptableObject.CreateInstance<InputActionAsset>();
      InputActionAsset clone = null;
      try
      {
        var action = source.AddActionMap("Fixture").AddAction("Confirm", InputActionType.Button);
        action.AddBinding("<Keyboard>/enter");
        action.AddBinding("<Keyboard>/numpadEnter");
        var bindingId = action.bindings[0].id;
        action.ApplyBindingOverride(0, new InputBinding {
          overridePath = "<Keyboard>/r", overrideInteractions = "press", overrideProcessors = "scale(factor=0.5)" });
        string raw = source.SaveBindingOverridesAsJson();
        Assert.That(raw, Is.Not.Empty);
        int close = raw.LastIndexOf('}');
        Assert.That(close, Is.GreaterThanOrEqualTo(0));
        string marked = raw.Insert(close, ",\"" + VersionField + "\":1");
        clone = InputActionAsset.FromJson(source.ToJson());
        clone.LoadBindingOverridesFromJson(marked);
        var loaded = clone.FindAction(action.id);
        Assert.That(loaded.bindings[0].id, Is.EqualTo(bindingId));
        Assert.That(loaded.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
        Assert.That(loaded.bindings[0].overrideInteractions, Is.EqualTo("press"));
        Assert.That(loaded.bindings[0].overrideProcessors, Is.EqualTo("scale(factor=0.5)"));
        Assert.That(loaded.bindings[1].overridePath, Is.Null);
      }
      finally
      {
        if (clone != null) Object.DestroyImmediate(clone);
        Object.DestroyImmediate(source);
      }
    }

    [Test]
    public void EmptyResetRemainsEmptyAndModernNonemptyApplyCarriesVersion()
    {
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      var rebinder = new InputRebinderService();
      InputSettingsModule module = null;
      try
      {
        var action = asset.AddActionMap("Fixture").AddAction("Confirm", binding: "<Keyboard>/enter");
        module = new InputSettingsModule(rebinder, inputActionAsset: asset);
        module.Apply();
        Assert.That(module.BindingOverridesJson.Value, Is.Empty);
        Assert.That(module.BindingOverridesJson.LastValue, Is.Empty);
        action.ApplyBindingOverride(0, "<Keyboard>/r");
        module.Apply();
        string current = module.BindingOverridesJson.LastValue;
        Assert.That(current, Does.Contain("\"" + VersionField + "\""),
          "Every new nonempty persisted value must identify the current format.");
        action.RemoveAllBindingOverrides();
        asset.LoadBindingOverridesFromJson(current);
        Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));
        module.RevertToDefaultSettings();
        Assert.That(action.bindings[0].overridePath, Is.Null);
        Assert.That(module.BindingOverridesJson.Value, Is.Empty);
        Assert.That(module.BindingOverridesJson.LastValue, Is.Empty);
        Assert.That(asset.SaveBindingOverridesAsJson(), Is.Empty);
      }
      finally
      {
        module?.OnShutdown();
        rebinder.Dispose();
        Object.DestroyImmediate(asset);
      }
    }
  }
}
