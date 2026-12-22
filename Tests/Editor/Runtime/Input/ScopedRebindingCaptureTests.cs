using System;
using System.Collections;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Components;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class InputSettingsInitializerExecutionIdentityTests
  {
    [UnityTest]
    public IEnumerator OtherOwnerSameActionCaptureSurvivesRealRowShutdown()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      var row = fixture.Row();
      Assert.That(fixture.RowRebinder(row), Is.SameAs(fixture.SettingsRebinder));
      var externalOwner = new InputRebindingOwner();
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(externalOwner, fixture.RuntimeNext, 0, out var external), Is.True);
      Assert.That(external, Is.Not.Null);
      int cancelled = 0;
      using var completion = fixture.SettingsRebinder.OnRebindingCompleted.Subscribe(e => { if (!e.completed) cancelled++; });
      Object.DestroyImmediate(row.gameObject);
      fixture.DestroyInitializer();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True, "An unrelated owner targeting the same action remains active.");
      Assert.That(cancelled, Is.Zero);
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.tKey);
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(fixture.AuthoredNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.ForeignNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.Settings.InputSettings.BindingOverridesJson.Value, Does.Contain(fixture.RuntimeNext.bindings[0].id.ToString()));
      external.Dispose();
    }

    [UnityTest]
    public IEnumerator StaleTokenAndRejectedOwnerCannotCancelSameActionSuccessor()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      var firstOwner = new InputRebindingOwner();
      var secondOwner = new InputRebindingOwner();
      int cancelled = 0, completed = 0;
      using var subscription = fixture.SettingsRebinder.OnRebindingCompleted.Subscribe(e => { if (e.completed) completed++; else cancelled++; });
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(firstOwner, fixture.RuntimeNext, 0, out var old), Is.True);
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(secondOwner, fixture.RuntimeNext, 0, out var rejected), Is.False);
      Assert.That(rejected, Is.Null);
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True);
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.tKey);
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(secondOwner, fixture.RuntimeNext, 0, out var current), Is.True);
      old.Dispose(); old.Dispose();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True, "Old generation cannot cancel a successor on the same action and slot.");
      Assert.That(cancelled, Is.Zero);
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.yKey);
      Assert.That(completed, Is.EqualTo(2));
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/y"));
      current.Dispose();
    }

    [UnityTest]
    public IEnumerator OwnerCancellationRetainsAppliedOverrideAndDraft()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      fixture.RuntimeNext.ApplyBindingOverride(0, "<Keyboard>/r");
      fixture.Settings.InputSettings.Apply();
      string draft = fixture.Settings.InputSettings.BindingOverridesJson.Value;
      int cancelled = 0, changed = 0;
      using var completions = fixture.SettingsRebinder.OnRebindingCompleted.Subscribe(e => { if (!e.completed) cancelled++; });
      using var bindings = fixture.SettingsRebinder.OnBindingChanged.Subscribe(_ => changed++);
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(new InputRebindingOwner(), fixture.RuntimeNext, 0, out var capture), Is.True);
      capture.Dispose(); capture.Dispose();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.False);
      Assert.That(cancelled, Is.EqualTo(1));
      Assert.That(changed, Is.Zero);
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(fixture.Settings.InputSettings.BindingOverridesJson.Value, Is.EqualTo(draft));
    }

    [UnityTest]
    public IEnumerator ForeignSameGuidCaptureSurvivesBorrowedSettingsShutdown()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      Assert.That(fixture.ForeignNext.id, Is.EqualTo(fixture.RuntimeNext.id));
      Assert.That(fixture.ForeignNext, Is.Not.SameAs(fixture.RuntimeNext));
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(new InputRebindingOwner(), fixture.ForeignNext, 0, out var capture), Is.True);
      Object.DestroyImmediate(fixture.Row().gameObject);
      fixture.DestroyInitializer();
      fixture.Settings.Dispose();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True, "Borrower disposal must not cancel an external owner.");
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.tKey);
      Assert.That(fixture.ForeignNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      capture.Dispose();
    }

    [UnityTest]
    public IEnumerator CompletionObserverCanStartSuccessorWithoutOldCleanupRetiringIt()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      var secondOwner = new InputRebindingOwner();
      IInputRebindingCapture successor = null;
      bool startedSuccessor = false;
      int complete = 0;
      using var subscription = fixture.SettingsRebinder.OnRebindingCompleted.Subscribe(e =>
      {
        if (!e.completed) return;
        complete++;
        if (complete == 1)
          startedSuccessor = fixture.SettingsRebinder.TryStartScopedRebinding(secondOwner, fixture.RuntimeNext, 0, out successor);
      });
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(new InputRebindingOwner(), fixture.RuntimeNext, 0, out var first), Is.True);
      var field = typeof(InputRebinderService).GetField("currentRebindingOperation", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(field, Is.Not.Null);
      var operation = (InputActionRebindingExtensions.RebindingOperation)field.GetValue(fixture.SettingsRebinder);
      Assert.That(operation, Is.Not.Null);
      operation.AddCandidate(fixture.Keyboard.tKey, 1f, 1f);
      operation.Complete();
      Assert.That(startedSuccessor, Is.True);
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True);
      first.Dispose();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True);
      fixture.CompleteCurrent(fixture.SettingsRebinder, fixture.Keyboard.yKey);
      Assert.That(complete, Is.EqualTo(2));
      successor.Dispose();
    }

    [UnityTest]
    public IEnumerator ScopedCompositeHandleSpansAllPartsAndCancelsStagedChanges()
    {
      using var fixture = new Fixture();
      yield return fixture.Configure(fixture.Authored).ToCoroutine();
      var map = fixture.Input.RuntimeActions.FindActionMap("UI");
      var axis = map.AddAction("ScopedAxis", InputActionType.Value);
      axis.AddCompositeBinding("1DAxis").With("negative", "<Keyboard>/a").With("positive", "<Keyboard>/d");
      int cancelled = 0;
      using var completion = fixture.SettingsRebinder.OnRebindingCompleted.Subscribe(e => { if (!e.completed) cancelled++; });
      Assert.That(fixture.SettingsRebinder.TryStartScopedRebinding(new InputRebindingOwner(), axis, 0, out var capture), Is.True);
      var field = typeof(InputRebinderService).GetField("currentRebindingOperation", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.That(field, Is.Not.Null);
      var operation = (InputActionRebindingExtensions.RebindingOperation)field.GetValue(fixture.SettingsRebinder);
      Assert.That(operation, Is.Not.Null);
      operation.AddCandidate(fixture.Keyboard.tKey, 1f, 1f);
      operation.Complete();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.True, "The same generation continues into the next part.");
      capture.Dispose();
      Assert.That(fixture.SettingsRebinder.IsRebinding, Is.False);
      Assert.That(cancelled, Is.EqualTo(1));
      Assert.That(axis.bindings[1].effectivePath, Is.EqualTo("<Keyboard>/a"));
      Assert.That(axis.bindings[2].effectivePath, Is.EqualTo("<Keyboard>/d"));
    }
  }
}
