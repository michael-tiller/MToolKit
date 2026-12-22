using System;
using System.Collections.Generic;
using System.Linq;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class SharedTemplateResolutionTests
  {
    private const string GenericPath = "Packages/com.michael-tiller.mtoolkit/Runtime/Input/Profiles/GenericMenu.asset";
    private const string ExamplePath = "Packages/com.michael-tiller.mtoolkit/Tests/Editor/Runtime/Input/Fixtures/ContextReference.asset";

    [Test]
    public void GenericAndContextProfilesResolveSeparatelyWithoutMutatingBindingsOrOverrides()
    {
      using var fixture = new Fixture();
      var next = fixture.AuthoredFor(fixture.Generic, InputStandardRoles.Next);
      var runtimeNext = fixture.Source.ResolveRuntimeAction(next);
      var originalId = runtimeNext.bindings[0].id;
      runtimeNext.ApplyBindingOverride(0, "<Keyboard>/r");
      Assert.That(fixture.Generic.TryResolve(fixture.Source, fixture.Actions, out var generic), Is.True);
      Assert.That(fixture.Context.TryResolve(fixture.Source, fixture.Actions, out var contextual), Is.True);
      var genericNext = generic.Single(x => x.Role.Equals(InputStandardRoles.Next));
      var categoryNext = contextual.Single(x => x.Role.Equals(InputStandardRoles.CategoryNext));
      var variantNext = contextual.Single(x => x.Role.Equals(InputStandardRoles.VariantNext));
      Assert.That(genericNext.Action, Is.SameAs(runtimeNext));
      Assert.That(genericNext.Action.bindings[0].id, Is.EqualTo(originalId));
      Assert.That(genericNext.Action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(categoryNext.Action, Is.Not.SameAs(variantNext.Action));
      Assert.That(categoryNext.Role, Is.Not.EqualTo(variantNext.Role));
      Assert.That(generic.Concat(contextual).All(x => !x.Action.enabled), Is.True,
        "Resolving a profile is not registering or enabling it.");
      Assert.That(next.bindings[0].overridePath, Is.Null, "The authored asset was not mutated.");
    }

    [Test]
    public void SameGuidForeignReferenceRemainsForeignAndUsesItsOwnEffectiveBinding()
    {
      using var fixture = new Fixture();
      fixture.Generic.TryGetBinding(InputStandardRoles.Next, out var entry);
      var authoredNext = fixture.AuthoredFor(fixture.Generic, InputStandardRoles.Next);
      using var foreign = new ForeignReference(fixture.Authored, authoredNext);
      fixture.Actions[entry.Slot] = foreign.Reference;
      Assert.That(fixture.Generic.TryResolve(fixture.Source, fixture.Actions, out var bindings), Is.True);
      var resolved = bindings.Single(x => x.Role.Equals(InputStandardRoles.Next));
      Assert.That(resolved.Action, Is.SameAs(foreign.Action));
      Assert.That(resolved.Action, Is.Not.SameAs(fixture.Source.ResolveRuntimeAction(authoredNext)));
      Assert.That(resolved.Action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
    }

    [Test]
    public void MissingSlotReturnsNoPartialBindingsAndLeavesSourceUntouched()
    {
      using var fixture = new Fixture();
      fixture.Generic.TryGetBinding(InputStandardRoles.Next, out var entry);
      var action = fixture.Source.ResolveRuntimeAction(fixture.AuthoredFor(fixture.Generic, InputStandardRoles.Next));
      action.ApplyBindingOverride(0, "<Keyboard>/r");
      fixture.Actions.Remove(entry.Slot);
      Assert.That(fixture.Generic.TryResolve(fixture.Source, fixture.Actions, out var bindings), Is.False);
      Assert.That(bindings, Is.Empty);
      Assert.That(action.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(action.enabled, Is.False);
    }

    [Test]
    public void DistinctRolesMayShareOneExplicitSlotWithoutChangingIdentity()
    {
      using var fixture = new Fixture();
      var profile = Object.Instantiate(fixture.Generic);
      try
      {
        var serialized = new SerializedObject(profile);
        var entries = serialized.FindProperty("bindings");
        var previous = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Previous));
        var next = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Next));
        next.FindPropertyRelative("stableSlotGuid").stringValue = previous.FindPropertyRelative("stableSlotGuid").stringValue;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(profile.TryResolve(fixture.Source, fixture.Actions, out var resolved), Is.True);
        var first = resolved.Single(value => value.Role.Equals(InputStandardRoles.Previous));
        var second = resolved.Single(value => value.Role.Equals(InputStandardRoles.Next));
        Assert.That(first.Action, Is.SameAs(second.Action), "Shared slots support explicitly paired semantics.");
        Assert.That(first.Role, Is.Not.EqualTo(second.Role));
      }
      finally { Object.DestroyImmediate(profile); }
    }

    [Test]
    public void DuplicateRoleInvalidatesTheWholeTemplate()
    {
      using var fixture = new Fixture();
      var profile = Object.Instantiate(fixture.Generic);
      try
      {
        var serialized = new SerializedObject(profile);
        var entries = serialized.FindProperty("bindings");
        var previous = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Previous));
        var next = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Next));
        next.FindPropertyRelative("role").objectReferenceValue = previous.FindPropertyRelative("role").objectReferenceValue;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(profile.TryResolve(fixture.Source, fixture.Actions, out var resolved), Is.False);
        Assert.That(resolved, Is.Empty);
      }
      finally { Object.DestroyImmediate(profile); }
    }

    [Test]
    public void ConflictSlotsResolveTheExactForeignActionObject()
    {
      using var fixture = new Fixture();
      var profile = Object.Instantiate(fixture.Generic);
      try
      {
        var serialized = new SerializedObject(profile);
        var entries = serialized.FindProperty("bindings");
        var previous = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Previous));
        var next = entries.GetArrayElementAtIndex(IndexOf(profile, InputStandardRoles.Next));
        var conflicts = next.FindPropertyRelative("conflictingSlots");
        conflicts.arraySize = 1;
        conflicts.GetArrayElementAtIndex(0).stringValue = previous.FindPropertyRelative("stableSlotGuid").stringValue;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        profile.TryGetBinding(InputStandardRoles.Previous, out var previousSlot);
        using var foreign = new ForeignReference(fixture.Authored, fixture.AuthoredFor(profile, InputStandardRoles.Previous));
        fixture.Actions[previousSlot.Slot] = foreign.Reference;
        Assert.That(profile.TryResolve(fixture.Source, fixture.Actions, out var resolved), Is.True);
        var nextBinding = resolved.Single(value => value.Role.Equals(InputStandardRoles.Next));
        Assert.That(nextBinding.Conflicts.Count, Is.EqualTo(1));
        Assert.That(nextBinding.Conflicts[0].Action, Is.SameAs(foreign.Action));
      }
      finally { Object.DestroyImmediate(profile); }
    }

    private static int IndexOf(InputContextProfileTemplate profile, InputRoleId role)
    {
      for (int i = 0; i < profile.Bindings.Count; i++)
        if (profile.Bindings[i].TryGetRole(out var candidate) && candidate.Equals(role)) return i;
      Assert.Fail("The profile must include role " + role.Value);
      return -1;
    }

    private sealed class Fixture : IDisposable
    {
      public readonly InputContextProfileTemplate Generic, Context;
      public readonly InputActionAsset Authored;
      public readonly InputService Source;
      public readonly Dictionary<InputActionSlotId, InputActionReference> Actions = new();
      private readonly List<InputActionReference> references = new();
      private readonly Dictionary<InputActionSlotId, InputAction> authoredBySlot = new();
      public Fixture()
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        Generic = AssetDatabase.LoadAssetAtPath<InputContextProfileTemplate>(GenericPath);
        Context = AssetDatabase.LoadAssetAtPath<InputContextProfileTemplate>(ExamplePath);
        Assert.That(Generic, Is.Not.Null); Assert.That(Context, Is.Not.Null);
        try
        {
          Authored = ScriptableObject.CreateInstance<InputActionAsset>();
          var map = Authored.AddActionMap("Fixture");
          foreach (var entry in Generic.Bindings.Concat(Context.Bindings))
          {
            if (authoredBySlot.ContainsKey(entry.Slot)) continue;
            var path = string.IsNullOrEmpty(entry.Defaults.KeyboardPrimary) ? "<Keyboard>/b" : entry.Defaults.KeyboardPrimary;
            var action = map.AddAction("Fixture" + authoredBySlot.Count, InputActionType.Button, path);
            _ = action.id;
            authoredBySlot.Add(entry.Slot, action);
            var reference = InputActionReference.Create(action);
            references.Add(reference);
            Actions.Add(entry.Slot, reference);
          }
          Source = new InputService();
          Source.Initialize(Authored);
        }
        catch { Dispose(); throw; }
      }
      public InputAction AuthoredFor(InputContextProfileTemplate profile, InputRoleId role)
      {
        Assert.That(profile.TryGetBinding(role, out var entry), Is.True);
        return authoredBySlot[entry.Slot];
      }
      public void Dispose()
      {
        try { Source?.Dispose(); }
        finally
        {
          foreach (var reference in references) if (reference != null) Object.DestroyImmediate(reference);
          if (Authored != null) Object.DestroyImmediate(Authored);
        }
      }
    }

    private sealed class ForeignReference : IDisposable
    {
      private readonly InputActionAsset asset;
      public readonly InputAction Action;
      public readonly InputActionReference Reference;
      public ForeignReference(InputActionAsset source, InputAction action)
      {
        try
        {
          asset = InputActionAsset.FromJson(source.ToJson());
          Action = asset.FindAction(action.id);
          Assert.That(Action.id, Is.EqualTo(action.id));
          Action.ApplyBindingOverride(0, "<Keyboard>/t");
          Reference = InputActionReference.Create(Action);
        }
        catch { Dispose(); throw; }
      }
      public void Dispose()
      {
        try { if (Reference != null) Object.DestroyImmediate(Reference); }
        finally { if (asset != null) Object.DestroyImmediate(asset); }
      }
    }
  }
}
