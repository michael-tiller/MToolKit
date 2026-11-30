using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class ContextProfileAuthoringTests
  {
    [Test]
    public void AuthoredCustomRolesPreserveDistinctStableTypedIds()
    {
      using var fixture = new Fixture();
      var firstGuid = Guid.NewGuid();
      var secondGuid = Guid.NewGuid();
      var first = fixture.Role(firstGuid.ToString("D"));
      var second = fixture.Role(secondGuid.ToString("D"));

      Assert.That(first.TryGetId(out var firstId), Is.True, "A valid authored custom role must resolve.");
      Assert.That(second.TryGetId(out var secondId), Is.True);
      Assert.That(firstId, Is.EqualTo(new InputRoleId(firstGuid)));
      Assert.That(secondId, Is.EqualTo(new InputRoleId(secondGuid)));
      Assert.That(firstId, Is.Not.EqualTo(secondId));
      Assert.That(first.TryGetId(out var reread), Is.True);
      Assert.That(reread, Is.EqualTo(firstId), "Reading cannot generate or change a role identity.");
    }

    [TestCase("")]
    [TestCase("not-a-guid")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public void MissingMalformedOrEmptyRoleIdsAreNotInvented(string value)
    {
      using var fixture = new Fixture();
      var role = fixture.Role(value);
      Assert.That(role.TryGetId(out _), Is.False);
    }

    [Test]
    public void AuthoredTapHoldPolicyKeepsIndependentRoleAssignmentsAndTiming()
    {
      using var fixture = new Fixture();
      var tapGuid = Guid.NewGuid();
      var holdGuid = Guid.NewGuid();
      var tap = fixture.Role(tapGuid.ToString("D"));
      var hold = fixture.Role(holdGuid.ToString("D"));
      var policy = fixture.TapHold(tap, hold, 0.18f, 0.6f);

      Assert.That(policy.TapLimitSeconds, Is.EqualTo(0.18f).Within(0.0001f));
      Assert.That(policy.HoldSeconds, Is.EqualTo(0.6f).Within(0.0001f));
      Assert.That(policy.TryGetRoles(out var tapId, out var holdId), Is.True,
        "One authored gesture must expose independently assigned semantic roles.");
      Assert.That(tapId, Is.EqualTo(new InputRoleId(tapGuid)));
      Assert.That(holdId, Is.EqualTo(new InputRoleId(holdGuid)));
      Assert.That(tapId, Is.Not.EqualTo(holdId));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ProfileResolvesOwnedExecutionActionAndPreservesForeignCollision(bool foreign)
    {
      using var fixture = new Fixture();
      var roleGuid = Guid.NewGuid();
      var gestureGuid = Guid.NewGuid();
      var role = fixture.Role(roleGuid.ToString("D"));
      var activation = fixture.TapHold(role, fixture.Role(Guid.NewGuid().ToString("D")), 0.2f, 0.5f);
      var action = foreign ? fixture.Foreign : fixture.Authored;
      var profile = fixture.Profile(role, action, activation, gestureGuid, true, false, true);
      Assert.That(fixture.Foreign.id, Is.EqualTo(fixture.Authored.id), "Exercise a real action GUID collision.");
      Assert.That(fixture.Foreign.bindings[0].id, Is.EqualTo(fixture.Authored.bindings[0].id));
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.Authored), Is.SameAs(fixture.Runtime));
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.Foreign), Is.SameAs(fixture.Foreign));

      Assert.That(profile.TryResolve(fixture.Service, new InputRoleId(roleGuid), out var resolved), Is.True,
        "An authored role must resolve through the actual execution source.");
      Assert.That(resolved.Gesture, Is.EqualTo(new InputGestureId(gestureGuid)));
      Assert.That(resolved.Role, Is.EqualTo(new InputRoleId(roleGuid)));
      Assert.That(resolved.Action, Is.SameAs(foreign ? fixture.Foreign : fixture.Runtime));
      Assert.That(resolved.Action.bindings[0].effectivePath, Is.EqualTo(foreign ? "<Keyboard>/r" : "<Keyboard>/e"));
      Assert.That(resolved.Action.bindings[0].id, Is.EqualTo(action.bindings[0].id));
      Assert.That(resolved.Activation, Is.SameAs(activation));
    }

    [Test]
    public void AuthoredConflictsResolveOwnedExecutionAndPreserveForeignCollision()
    {
      using var fixture = new Fixture();
      var roleGuid = Guid.NewGuid();
      var role = fixture.Role(roleGuid.ToString("D"));
      var activation = fixture.TapHold(role, fixture.Role(Guid.NewGuid().ToString("D")), 0.2f, 0.5f);
      var profile = fixture.Profile(role, fixture.Authored, activation, Guid.NewGuid(), true, true, true);
      var ownedReference = InputActionReference.Create(fixture.Alternate);
      var foreignReference = InputActionReference.Create(fixture.Foreign);
      try
      {
        var serialized = new SerializedObject(profile);
        var binding = serialized.FindProperty("bindings").GetArrayElementAtIndex(0);
        var conflicts = binding.FindPropertyRelative("conflictingActions");
        Assert.That(conflicts, Is.Not.Null, "Profiles must author specific conflicting action references.");
        conflicts.arraySize = 2;
        conflicts.GetArrayElementAtIndex(0).objectReferenceValue = ownedReference;
        conflicts.GetArrayElementAtIndex(1).objectReferenceValue = foreignReference;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(profile.TryResolve(fixture.Service, new InputRoleId(roleGuid), out var resolved), Is.True);
        Assert.That(resolved.Conflicts.Count, Is.EqualTo(2));
        Assert.That(resolved.Conflicts[0].Action, Is.SameAs(fixture.RuntimeAlternate));
        Assert.That(resolved.Conflicts[1].Action, Is.SameAs(fixture.Foreign),
          "Equal action GUIDs cannot remap a deliberately foreign reference.");
      }
      finally { Object.DestroyImmediate(ownedReference); Object.DestroyImmediate(foreignReference); }
    }

    [Test]
    public void DifferentContextsCanAssignTheSameRoleToDifferentActions()
    {
      using var fixture = new Fixture();
      var roleGuid = Guid.NewGuid();
      var role = fixture.Role(roleGuid.ToString("D"));
      var activation = fixture.TapHold(role, fixture.Role(Guid.NewGuid().ToString("D")), 0.2f, 0.5f);
      var first = fixture.Profile(role, fixture.Authored, activation, Guid.NewGuid(), true, true, true);
      var second = fixture.Profile(role, fixture.Alternate, activation, Guid.NewGuid(), true, true, true);

      Assert.That(first.TryResolve(fixture.Service, new InputRoleId(roleGuid), out var firstBinding), Is.True);
      Assert.That(second.TryResolve(fixture.Service, new InputRoleId(roleGuid), out var secondBinding), Is.True);
      Assert.That(firstBinding.Action, Is.SameAs(fixture.Runtime));
      Assert.That(secondBinding.Action, Is.SameAs(fixture.RuntimeAlternate));
      Assert.That(firstBinding.Role, Is.EqualTo(secondBinding.Role));
      Assert.That(firstBinding.Gesture, Is.Not.EqualTo(secondBinding.Gesture));
    }

    [TestCase(false, true, false)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public void BindingPolicyKeepsBindabilityVisibilityAndPermissionIndependent(
      bool internallyBindable, bool visibleInSettings, bool playerMayRebind)
    {
      using var fixture = new Fixture();
      var roleGuid = Guid.NewGuid();
      var role = fixture.Role(roleGuid.ToString("D"));
      var activation = fixture.TapHold(role, fixture.Role(Guid.NewGuid().ToString("D")), 0.2f, 0.5f);
      var profile = fixture.Profile(role, fixture.Authored, activation, Guid.NewGuid(),
        internallyBindable, visibleInSettings, playerMayRebind);

      Assert.That(profile.Bindings, Has.Count.EqualTo(1));
      var authoredPolicy = profile.Bindings[0].Policy;
      Assert.That(authoredPolicy.InternallyBindable, Is.EqualTo(internallyBindable));
      Assert.That(authoredPolicy.VisibleInSettings, Is.EqualTo(visibleInSettings));
      Assert.That(authoredPolicy.PlayerMayRebind, Is.EqualTo(playerMayRebind));
    }

    private sealed class Fixture : IDisposable
    {
      private readonly List<Object> objects = new List<Object>();
      private readonly InputActionAsset authoredAsset;
      private readonly InputActionAsset foreignAsset;
      public InputService Service { get; }
      public InputAction Authored { get; }
      public InputAction Alternate { get; }
      public InputAction Runtime { get; }
      public InputAction RuntimeAlternate { get; }
      public InputAction Foreign { get; }

      public Fixture()
      {
        authoredAsset = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = authoredAsset.AddActionMap("UI");
        Authored = map.AddAction("Cycle", InputActionType.Button, "<Keyboard>/q");
        Alternate = map.AddAction("Alternate", InputActionType.Button, "<Keyboard>/f");
        _ = Authored.id;
        foreignAsset = InputActionAsset.FromJson(authoredAsset.ToJson());
        Foreign = foreignAsset.FindAction(Authored.id);
        Service = new InputService();
        Service.Initialize(authoredAsset);
        Runtime = Service.RuntimeActions.FindAction(Authored.id);
        RuntimeAlternate = Service.RuntimeActions.FindAction(Alternate.id);
        Assert.That(Runtime, Is.Not.Null);
        Assert.That(RuntimeAlternate, Is.Not.Null);
        Assert.That(Foreign, Is.Not.Null);
        Runtime.ApplyBindingOverride(0, "<Keyboard>/e");
        Foreign.ApplyBindingOverride(0, "<Keyboard>/r");
      }

      public InputRoleDefinition Role(string guid)
      {
        var role = Own(ScriptableObject.CreateInstance<InputRoleDefinition>());
        var serialized = new SerializedObject(role);
        serialized.FindProperty("stableGuid").stringValue = guid;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return role;
      }

      public InputTapHoldActivation TapHold(InputRoleDefinition tap, InputRoleDefinition hold, float tapLimit, float holdTime)
      {
        var activation = Own(ScriptableObject.CreateInstance<InputTapHoldActivation>());
        var serialized = new SerializedObject(activation);
        serialized.FindProperty("tapRole").objectReferenceValue = tap;
        serialized.FindProperty("holdRole").objectReferenceValue = hold;
        serialized.FindProperty("tapLimitSeconds").floatValue = tapLimit;
        serialized.FindProperty("holdSeconds").floatValue = holdTime;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return activation;
      }

      public InputContextProfile Profile(InputRoleDefinition role, InputAction action, InputActivationDefinition activation,
        Guid gesture, bool internallyBindable, bool visible, bool mayRebind)
      {
        var profile = Own(ScriptableObject.CreateInstance<InputContextProfile>());
        var reference = Own(InputActionReference.Create(action));
        var serialized = new SerializedObject(profile);
        var bindings = serialized.FindProperty("bindings");
        bindings.arraySize = 1;
        var binding = bindings.GetArrayElementAtIndex(0);
        binding.FindPropertyRelative("stableGestureGuid").stringValue = gesture.ToString("D");
        binding.FindPropertyRelative("role").objectReferenceValue = role;
        binding.FindPropertyRelative("action").objectReferenceValue = reference;
        binding.FindPropertyRelative("activation").objectReferenceValue = activation;
        var policy = binding.FindPropertyRelative("policy");
        policy.FindPropertyRelative("internallyBindable").boolValue = internallyBindable;
        policy.FindPropertyRelative("visibleInSettings").boolValue = visible;
        policy.FindPropertyRelative("playerMayRebind").boolValue = mayRebind;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return profile;
      }

      private T Own<T>(T value) where T : Object { objects.Add(value); return value; }

      public void Dispose()
      {
        for (int i = objects.Count - 1; i >= 0; i--)
          if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        Service?.Dispose();
        if (foreignAsset != null) Object.DestroyImmediate(foreignAsset);
        if (authoredAsset != null) Object.DestroyImmediate(authoredAsset);
      }
    }
  }
}
