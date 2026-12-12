// Behavioral tests against the existing rebinder and settings transaction.
using System;
using System.Collections.Generic;
using System.Reflection;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Settings.Input;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Settings
{
  public sealed class AtomicCompositeCaptureTests
  {
    [Test]
    public void CancelAfterFirstCompositePartRestoresWholeAppliedTransaction()
    {
      using var fixture = new Fixture();
      fixture.Move.ApplyBindingOverride(1, new InputBinding
      {
        overridePath = "<Keyboard>/f1", overrideInteractions = "press", overrideProcessors = "scale(factor=2)"
      });
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.Move, 1, "<Keyboard>/f1"));
      fixture.Settings.Apply();
      var before = fixture.Paths();
      var originalOverrides = fixture.OverrideState();
      var beforeJson = fixture.Settings.BindingOverridesJson.Value;
      int changes = 0;
      using var observer = fixture.Rebinder.OnBindingChanged.Subscribe(_ => changes++);
      Assert.That(fixture.Rebinder.StartInteractiveRebinding(fixture.Move, 0), Is.True);
      fixture.CompletePart(fixture.Keyboard.upArrowKey);
      Assert.That(fixture.Rebinder.IsRebinding, Is.True, "The remaining composite parts are still being captured.");
      CollectionAssert.AreEqual(before, fixture.Paths(), "An unfinished composite must not mutate execution bindings.");
      CollectionAssert.AreEqual(originalOverrides, fixture.OverrideState(), "All override fields and binding IDs remain unchanged.");
      Assert.That(fixture.Settings.BindingOverridesJson.Value, Is.EqualTo(beforeJson));
      Assert.That(changes, Is.Zero, "No partial binding event may escape the transaction.");
      fixture.Rebinder.CancelRebinding();
      Assert.That(fixture.Rebinder.IsRebinding, Is.False);
      CollectionAssert.AreEqual(before, fixture.Paths());
      CollectionAssert.AreEqual(originalOverrides, fixture.OverrideState());
      Assert.That(fixture.Settings.BindingOverridesJson.Value, Is.EqualTo(beforeJson));
      Assert.That(changes, Is.Zero);
    }

    [Test]
    public void RejectedLaterCompositePartRollsBackEarlierPartsAndDoesNotPersist()
    {
      using var fixture = new Fixture();
      fixture.Settings.Apply();
      var before = fixture.Paths();
      var originalOverrides = fixture.OverrideState();
      var beforeJson = fixture.Settings.BindingOverridesJson.Value;
      bool? completed = null;
      int changes = 0;
      using var completedObserver = fixture.Rebinder.OnRebindingCompleted.Subscribe(result => completed = result.completed);
      using var changeObserver = fixture.Rebinder.OnBindingChanged.Subscribe(_ => changes++);
      Assert.That(fixture.Rebinder.StartInteractiveRebinding(fixture.Move, 0), Is.True);
      fixture.CompletePart(fixture.Keyboard.upArrowKey);
      fixture.CompletePart(fixture.Keyboard.qKey); // UI/Other already uses Q; same context.
      Assert.That(completed, Is.False, "The later real interactive candidate must be rejected as a conflict.");
      Assert.That(fixture.Rebinder.IsRebinding, Is.False);
      CollectionAssert.AreEqual(before, fixture.Paths(), "Rejecting any part rolls back the whole composite.");
      CollectionAssert.AreEqual(originalOverrides, fixture.OverrideState());
      Assert.That(fixture.Settings.BindingOverridesJson.Value, Is.EqualTo(beforeJson));
      Assert.That(changes, Is.Zero);
    }

    [Test]
    public void CompletedCompositePublishesOnlyCoherentFinalStateAndUsesExistingStore()
    {
      using var fixture = new Fixture();
      var before = fixture.Paths();
      var originalIds = fixture.BindingIds();
      var expected = new[] { "<Keyboard>/upArrow", "<Keyboard>/downArrow", "<Keyboard>/leftArrow", "<Keyboard>/rightArrow" };
      var observed = new List<string[]>();
      using var observer = fixture.Rebinder.OnBindingChanged.Subscribe(_ => observed.Add(fixture.Paths()));
      Assert.That(fixture.Rebinder.StartInteractiveRebinding(fixture.Move, 0), Is.True);
      fixture.CompletePart(fixture.Keyboard.upArrowKey);
      fixture.CompletePart(fixture.Keyboard.downArrowKey);
      fixture.CompletePart(fixture.Keyboard.leftArrowKey);
      fixture.CompletePart(fixture.Keyboard.rightArrowKey);
      Assert.That(fixture.Rebinder.IsRebinding, Is.False);
      CollectionAssert.AreEqual(expected, fixture.Paths());
      CollectionAssert.AreEqual(originalIds, fixture.BindingIds(), "Rebinding must preserve every authored binding ID.");
      Assert.That(observed, Is.Not.Empty, "The committed edit must notify existing prompt and settings consumers.");
      foreach (var snapshot in observed)
        CollectionAssert.AreEqual(expected, snapshot, "Every binding observer sees the entire committed composite.");
      fixture.Settings.Apply();
      var appliedJson = fixture.Settings.BindingOverridesJson.LastValue;
      Assert.That(appliedJson, Is.Not.Empty);
      fixture.Move.ApplyBindingOverride(1, "<Keyboard>/f2");
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.Move, 1, "<Keyboard>/f2"));
      fixture.Settings.Cancel();
      CollectionAssert.AreEqual(expected, fixture.Paths(), "Settings Cancel returns to the applied composite.");
      fixture.Settings.LoadBindingOverridesJson(appliedJson);
      CollectionAssert.AreEqual(expected, fixture.Paths(), "Persistence reload uses the existing store.");
      Assert.That(before, Is.Not.EqualTo(expected));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void SettingsAcceptsAnExistingShortcutPartAlongsideTheDefaultOverlaps(int bindingIndex)
    {
      using var fixture = new Fixture();
      var chop = fixture.AddShortcut("Chop", "<Keyboard>/ctrl", "<Keyboard>/c");
      fixture.AddShortcut("Terrain", "<Keyboard>/ctrl", "<Keyboard>/t");
      var cancel = fixture.AddButton("CancelTool", "<Keyboard>/c");
      var ctrl = fixture.AddButton("UseControl", "<Keyboard>/ctrl");
      using var optIn = fixture.Rebinder.RegisterShortcutConflictPolicy(new ShortcutPolicy(chop, cancel, ctrl));
      var bindingBefore = chop.bindings[bindingIndex];
      bool? completed = null;
      using var observer = fixture.Rebinder.OnRebindingCompleted.Subscribe(result => completed = result.completed);

      Assert.That(fixture.Settings.StartInteractiveRebinding(chop, bindingIndex), Is.True);
      fixture.CompletePart(bindingIndex == 1 ? fixture.Keyboard.ctrlKey : fixture.Keyboard.cKey);

      Assert.That(completed, Is.True, "An authored shortcut must keep working alongside a plain trigger, a plain modifier and another chord.");
      Assert.That(chop.bindings[bindingIndex].effectivePath, Is.EqualTo(bindingBefore.effectivePath).IgnoreCase);
      Assert.That(chop.bindings[bindingIndex].id, Is.EqualTo(bindingBefore.id));
    }

    [Test]
    public void SettingsRejectsAnIdenticalShortcutAndReportsTheCompetingAction()
    {
      using var fixture = new Fixture();
      var chop = fixture.AddShortcut("Chop", "<Keyboard>/ctrl", "<Keyboard>/c");
      var attack = fixture.AddButton("Attack", "<Keyboard>/t");
      var terrain = fixture.AddShortcut("Terrain", "<Keyboard>/leftCtrl", "<Keyboard>/t");
      using var optIn = fixture.Rebinder.RegisterShortcutConflictPolicy(new ShortcutPolicy(chop, attack, null));
      InputAction conflict = null;
      bool? completed = null;
      using var conflicts = fixture.Rebinder.OnBindingConflictFound.Subscribe(value => conflict = value.conflictingAction);
      using var observer = fixture.Rebinder.OnRebindingCompleted.Subscribe(result => completed = result.completed);

      Assert.That(fixture.Settings.StartInteractiveRebinding(chop, 2), Is.True);
      fixture.CompletePart(fixture.Keyboard.tKey);

      Assert.That(completed, Is.False);
      Assert.That(conflict, Is.SameAs(terrain), "The complete shortcut occupies Ctrl+T. The plain T action can coexist.");
      Assert.That(chop.bindings[2].effectivePath, Is.EqualTo("<Keyboard>/c"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AtomicShortcutCaptureChecksOnlyTheFinalModifierAndTriggerPair(bool duplicate)
    {
      using var fixture = new Fixture();
      var shortcut = fixture.AddShortcut("Chop", "<Keyboard>/ctrl", "<Keyboard>/c");
      fixture.AddShortcut("OldTrigger", "<Keyboard>/alt", "<Keyboard>/c");
      fixture.AddShortcut("OldModifier", "<Keyboard>/ctrl", "<Keyboard>/t");
      if (duplicate) fixture.AddShortcut("SameShortcut", "<Keyboard>/alt", "<Keyboard>/t");
      bool? completed = null;
      using var observer = fixture.Rebinder.OnRebindingCompleted.Subscribe(result => completed = result.completed);

      Assert.That(fixture.Settings.StartInteractiveRebinding(shortcut, 0), Is.True);
      fixture.CompletePart(fixture.Keyboard.altKey);
      Assert.That(fixture.Rebinder.IsRebinding, Is.True, "The previous trigger must not prevent capturing a new chord.");
      Assert.That(shortcut.bindings[1].effectivePath, Is.EqualTo("<Keyboard>/ctrl"));
      fixture.CompletePart(fixture.Keyboard.tKey);

      Assert.That(completed, Is.EqualTo(!duplicate));
      Assert.That(shortcut.bindings[1].effectivePath, Is.EqualTo(duplicate ? "<Keyboard>/ctrl" : "<Keyboard>/alt").IgnoreCase);
      Assert.That(shortcut.bindings[2].effectivePath, Is.EqualTo(duplicate ? "<Keyboard>/c" : "<Keyboard>/t").IgnoreCase);
    }

    [Test]
    public void IndependentHotkeysStillConflictWithOtherIndependentHotkeys()
    {
      using var fixture = new Fixture();
      var cancel = fixture.AddButton("Cancel", "<Keyboard>/c");
      var attack = fixture.AddButton("Attack", "<Keyboard>/t");
      fixture.AddShortcut("Terrain", "<Keyboard>/ctrl", "<Keyboard>/t");
      InputAction conflict = null;
      using var conflicts = fixture.Rebinder.OnBindingConflictFound.Subscribe(value => conflict = value.conflictingAction);

      Assert.That(fixture.Rebinder.CheckBindingConflict(cancel, 0, "<Keyboard>/t"), Is.True);
      Assert.That(conflict, Is.SameAs(attack));
    }

    [TestCase(1, "<Keyboard>/ctrl")]
    [TestCase(2, "<Keyboard>/c")]
    public void ShortcutWithAStandaloneOverlapRequiresAnExplicitOwner(int bindingIndex, string path)
    {
      using var fixture = new Fixture();
      var chord = fixture.AddShortcut("Chop", "<Keyboard>/ctrl", "<Keyboard>/c");
      var standalone = fixture.AddButton("Standalone", path);

      Assert.That(fixture.Rebinder.CheckBindingConflict(chord, bindingIndex, path), Is.True);
      Assert.That(fixture.Rebinder.CheckBindingConflict(standalone, 0, path), Is.True);
      var policy = bindingIndex == 1 ? new ShortcutPolicy(chord, null, standalone)
        : new ShortcutPolicy(chord, standalone, null);
      using (fixture.Rebinder.RegisterShortcutConflictPolicy(policy))
      {
        Assert.That(fixture.Rebinder.CheckBindingConflict(chord, bindingIndex, path), Is.False);
        Assert.That(fixture.Rebinder.CheckBindingConflict(standalone, 0, path), Is.False);
      }
      Assert.That(fixture.Rebinder.CheckBindingConflict(chord, bindingIndex, path), Is.True);
    }

    [Test]
    public void GamepadShortcutPairComparesBothRoles()
    {
      using var fixture = new Fixture();
      var first = fixture.AddShortcut("First", "<Gamepad>/leftShoulder", "<Gamepad>/buttonSouth");
      fixture.AddShortcut("DifferentModifier", "<Gamepad>/rightShoulder", "<Gamepad>/buttonEast");
      fixture.AddShortcut("DifferentTrigger", "<Gamepad>/leftShoulder", "<Gamepad>/buttonWest");
      Assert.That(fixture.Rebinder.CheckBindingConflict(first, 2, "<Gamepad>/buttonEast"), Is.False);

      var duplicate = fixture.AddShortcut("Duplicate", "<Gamepad>/leftShoulder", "<Gamepad>/buttonEast");
      InputAction conflict = null;
      using var conflicts = fixture.Rebinder.OnBindingConflictFound.Subscribe(value => conflict = value.conflictingAction);
      Assert.That(fixture.Rebinder.CheckBindingConflict(first, 2, "<Gamepad>/buttonEast"), Is.True);
      Assert.That(conflict, Is.SameAs(duplicate));
    }

    [Test]
    public void RegisteringShortcutPolicyKeepsAnExclusiveActionPairExempt()
    {
      using var fixture = new Fixture();
      var first = fixture.AddButton("FirstMode", "<Keyboard>/f4");
      var second = fixture.AddButton("SecondMode", "<Keyboard>/f4");
      var chord = fixture.AddShortcut("Chop", "<Keyboard>/ctrl", "<Keyboard>/c");
      var plain = fixture.AddButton("Cancel", "<Keyboard>/c");

      using var exclusivity = fixture.Rebinder.RegisterConflictPolicy(new ExclusivePair(first, second));
      Assert.That(fixture.Rebinder.CheckBindingConflict(first, 0, "<Keyboard>/f4"), Is.False);
      using var shortcuts = fixture.Rebinder.RegisterShortcutConflictPolicy(new ShortcutPolicy(chord, plain, null));
      Assert.That(fixture.Rebinder.CheckBindingConflict(chord, 2, "<Keyboard>/c"), Is.False);
      Assert.That(fixture.Rebinder.CheckBindingConflict(first, 0, "<Keyboard>/f4"), Is.False,
        "A shortcut exemption must abstain from the ordinary action-level exclusivity decision.");
    }

    private sealed class ExclusivePair : IInputBindingConflictPolicy
    {
      private readonly InputAction first;
      private readonly InputAction second;

      public ExclusivePair(InputAction first, InputAction second)
      {
        this.first = first;
        this.second = second;
      }

      public bool CanCoexist(InputAction left, InputAction right)
        => !(ReferenceEquals(left, first) && ReferenceEquals(right, second)
            || ReferenceEquals(left, second) && ReferenceEquals(right, first));
    }

    private sealed class ShortcutPolicy : IInputShortcutConflictPolicy
    {
      private readonly InputAction shortcut;
      private readonly InputAction standaloneTrigger;
      private readonly InputAction standaloneModifier;

      public ShortcutPolicy(InputAction shortcut, InputAction standaloneTrigger, InputAction standaloneModifier)
      {
        this.shortcut = shortcut;
        this.standaloneTrigger = standaloneTrigger;
        this.standaloneModifier = standaloneModifier;
      }

      public bool AllowsShortcutOverlap(InputAction chord, InputAction standalone, string path, bool isModifier)
        => ReferenceEquals(chord, shortcut) && ReferenceEquals(standalone, isModifier ? standaloneModifier : standaloneTrigger);
    }

    private sealed class Fixture : IDisposable
    {
      private readonly Keyboard previousKeyboard;
      private readonly InputActionAsset asset;
      public Keyboard Keyboard { get; }
      public InputAction Move { get; }
      public InputRebinderService Rebinder { get; }
      public InputSettingsModule Settings { get; }
      public Fixture()
      {
        previousKeyboard = UnityEngine.InputSystem.Keyboard.current;
        Keyboard = InputSystem.AddDevice<Keyboard>();
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = asset.AddActionMap("UI");
        Move = map.AddAction("Navigate", InputActionType.Value);
        Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
          .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        map.AddAction("Other", InputActionType.Button, "<Keyboard>/q");
        Rebinder = new InputRebinderService();
        Settings = new InputSettingsModule(Rebinder, null, asset);
      }
      public InputAction AddShortcut(string name, string modifier, string trigger)
      {
        var action = Move.actionMap.AddAction(name, InputActionType.Button);
        action.AddCompositeBinding("OneModifier(modifiersOrder=1)").With("modifier", modifier).With("binding", trigger);
        Settings.RegisterAction(action);
        return action;
      }

      public InputAction AddButton(string name, string binding)
      {
        var action = Move.actionMap.AddAction(name, InputActionType.Button, binding);
        Settings.RegisterAction(action);
        return action;
      }

      public string[] Paths()
      {
        var result = new string[4];
        for (int i = 0; i < result.Length; i++) result[i] = Move.bindings[i + 1].effectivePath;
        return result;
      }
      public (Guid id, string path, string interactions, string processors)[] OverrideState()
      {
        var result = new (Guid, string, string, string)[4];
        for (int i = 0; i < result.Length; i++)
        {
          var binding = Move.bindings[i + 1];
          result[i] = (binding.id, binding.overridePath, binding.overrideInteractions, binding.overrideProcessors);
        }
        return result;
      }
      public Guid[] BindingIds()
      {
        var result = new Guid[4];
        for (int i = 0; i < result.Length; i++) result[i] = Move.bindings[i + 1].id;
        return result;
      }
      public void CompletePart(InputControl control)
      {
        var field = typeof(InputRebinderService).GetField("currentRebindingOperation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null);
        var operation = field.GetValue(Rebinder) as InputActionRebindingExtensions.RebindingOperation;
        Assert.That(operation, Is.Not.Null, "Every part must use Unity's actual active interactive rebinding operation.");
        operation.AddCandidate(control, score: 1f, magnitude: 1f);
        operation.Complete();
      }
      public void Dispose()
      {
        Settings?.OnShutdown(); Rebinder?.Dispose();
        if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }
  }
}
