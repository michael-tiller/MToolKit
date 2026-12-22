using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [Test]
    public void CommandStripSwitchesPairedLabelWithoutAddingASecondSlot()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var owner = new object();
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var paired = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var gesture = new InputGestureId(Guid.NewGuid());
      int defaultCalls = 0;
      int restoreCalls = 0;
      InputCommand Command(string label, Action callback, bool visible = true, bool enabled = true)
        => InputCommand.Create<object>(NewCommand(), owner, new InputCommandState(visible, enabled, label),
          (_, __, ___) => { callback?.Invoke(); return UniTask.FromResult(InputInvocationResult.Invoked); });
      var claims = new[]
      {
        new InputContextClaim(new InputRoleId(tap), fixture.HighAction, Command("Default", () => defaultCalls++), gesture, paired),
        new InputContextClaim(new InputRoleId(hold), fixture.HighAction, Command("Restore all", () => restoreCalls++), gesture, paired)
      };
      using var lease = fixture.Register(new InputContextSpec(owner, NewContext(), 10, false, true, claims,
        directCommands: new[] { Command("Apply", null, enabled: false), Command("Back", null), Command("Hidden", null, visible: false) }));
      using var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts, style: InputPromptStyle.Glyph);
      var footer = new GameObject("Settings command strip", typeof(RectTransform), typeof(TextMeshProUGUI));
      try
      {
        var display = footer.GetComponent<TMP_Text>();
        footer.AddComponent<InputCommandStrip>().Configure(actions);
        string TapGlyph() => actions.Current.Single(command => command.Role?.Value == tap).Prompt;
        Assert.That(TapGlyph(), Is.Not.Empty);
        Assert.That(display.text, Does.Contain("Default").And.Contain(TapGlyph()).And.Contain("Apply").And.Contain("Back"));
        Assert.That(display.text, Does.Not.Contain("Restore all").And.Not.Contain("Hidden"));
        Assert.That(display.text, Does.Contain("<alpha="), "Unavailable commands keep a visible, muted label.");

        scheduler.SynchronizeAfterSetup();
        fixture.PressAt(scheduler.Now);
        scheduler.AdvanceBy(0.3);
        Assert.That(display.text, Does.Contain("Restore all").And.Not.Contain("Default"));
        Assert.That(restoreCalls, Is.Zero);
        scheduler.AdvanceBy(0.25);
        Assert.That(restoreCalls, Is.EqualTo(1));
        Assert.That(display.text, Does.Contain("Restore all"));
        fixture.ReleaseAt(scheduler.Now);
        Assert.That(display.text, Does.Contain("Default").And.Not.Contain("Restore all"));
        Assert.That(defaultCalls, Is.Zero);

        var oldGlyph = TapGlyph();
        fixture.HighRuntime.ApplyBindingOverride(0, "<Keyboard>/r");
        InputSystem.Update();
        Assert.That(TapGlyph(), Is.Not.EqualTo(oldGlyph));
        Assert.That(display.text, Does.Contain(TapGlyph()));

        actions.Dispose();
        Assert.That(display.text, Is.Empty);
      }
      finally { Object.DestroyImmediate(footer); }
    }
  }
}
