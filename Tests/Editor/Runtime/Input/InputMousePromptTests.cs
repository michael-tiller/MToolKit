using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputMousePromptTests
  {
    private InputGlyphCatalog catalog;
    private InputPromptResolver resolver;

    [SetUp]
    public void SetUp()
    {
      catalog = ScriptableObject.CreateInstance<InputGlyphCatalog>();
      resolver = new InputPromptResolver(catalog);
    }

    [TearDown]
    public void TearDown()
    {
      Object.DestroyImmediate(catalog);
    }

    [Test]
    public void StandardMouseButtonsRetainTheirNativeControlPaths()
    {
      string[] paths = { "leftButton", "rightButton", "middleButton", "forwardButton", "backButton" };
      string[] labels = { "LMB", "RMB", "MMB", "EXTRA1", "EXTRA2" };
      var entries = new List<InputGlyphCatalog.Entry>();
      for (int index = 0; index < paths.Length; index++)
        entries.Add(new InputGlyphCatalog.Entry { ControlPath = paths[index], Symbol = "[" + labels[index] + "]" });
      catalog.SetEntries(entries.ToArray());
      for (int index = 0; index < paths.Length; index++)
      {
        using var action = new InputAction("Mouse " + index, binding: "<Mouse>/" + paths[index]);
        Assert.That(resolver.Resolve(action, InputPromptStyle.Glyph), Is.EqualTo("[" + labels[index] + "]"));
        Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Mouse>/" + paths[index]));
      }
    }

    [Test]
    public void UndirectedNativeScrollDoesNotSelectDirectionalDisplayArt()
    {
      catalog.SetEntries(
        new InputGlyphCatalog.Entry { ControlPath = "scroll/up", Symbol = "[UP]" },
        new InputGlyphCatalog.Entry { ControlPath = "scroll/down", Symbol = "[DOWN]" },
        new InputGlyphCatalog.Entry { ControlPath = "scroll/y", Symbol = "[WHEEL]" });
      using var action = new InputAction("Scroll", binding: "<Mouse>/scroll/y");
      Assert.That(resolver.Resolve(action, InputPromptStyle.Glyph), Is.EqualTo("[WHEEL]"));
      Assert.That(InputControlPath.TryGetControlLayout("<Mouse>/scroll/y"), Is.EqualTo("Axis"));
      Assert.That(InputControlPath.TryGetControlLayout("<Mouse>/scroll/up"), Is.EqualTo("Axis"));
      Assert.That(InputControlPath.TryGetControlLayout("<Mouse>/scroll/down"), Is.EqualTo("Axis"));
    }

    [Test]
    public void NativeSubmitKeepsItsEnterGlyphWhenTheMouseIsActive()
    {
      var keyboard = InputSystem.AddDevice<Keyboard>();
      var mouse = InputSystem.AddDevice<Mouse>();
      var gamepad = InputSystem.AddDevice<Gamepad>();
      var native = new DefaultInputActions();
      try
      {
        native.asset.devices = new InputDevice[] { gamepad, mouse, keyboard };
        catalog.SetEntries(
          new InputGlyphCatalog.Entry { ControlPath = "enter", Symbol = "[ENTER]" },
          new InputGlyphCatalog.Entry { ControlPath = "f8", Symbol = "[F8]" });
        var mouseContext = new InputPromptContext(mouse, "Keyboard&Mouse",
          InputGlyphFamily.KeyboardAndMouse, null).WithUnboundBehavior(InputPromptUnboundBehavior.Hide);
        var keyboardContext = new InputPromptContext(keyboard, "Keyboard&Mouse",
          InputGlyphFamily.KeyboardAndMouse, null).WithUnboundBehavior(InputPromptUnboundBehavior.Hide);
        var submit = native.UI.Submit;
        Assert.That(resolver.Resolve(submit, InputPromptStyle.Glyph, keyboardContext), Is.EqualTo("[ENTER]"));
        Assert.That(resolver.Resolve(submit, InputPromptStyle.Glyph, mouseContext), Is.EqualTo("[ENTER]"));

        native.asset.devices = new InputDevice[] { gamepad, mouse };
        Assert.That(resolver.Resolve(submit, InputPromptStyle.Glyph, mouseContext), Is.Empty);

        native.asset.devices = new InputDevice[] { gamepad, mouse, keyboard };
        submit.ApplyBindingOverride(0, "<Keyboard>/f8");
        Assert.That(resolver.Resolve(submit, InputPromptStyle.Glyph, keyboardContext), Is.EqualTo("[F8]"));
        Assert.That(resolver.Resolve(submit, InputPromptStyle.Glyph, mouseContext), Is.EqualTo("[F8]"));
      }
      finally
      {
        Object.DestroyImmediate(native.asset);
        InputSystem.RemoveDevice(gamepad);
        InputSystem.RemoveDevice(mouse);
        InputSystem.RemoveDevice(keyboard);
      }
    }
  }
}
