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
