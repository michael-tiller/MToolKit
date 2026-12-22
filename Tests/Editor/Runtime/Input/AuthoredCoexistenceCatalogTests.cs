// Focused behavior tests for authored coexistence; Unity execution is required.
using System;
using System.Collections.Generic;
using System.Reflection;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class AuthoredCoexistenceCatalogTests
  {
    [Test]
    public void SameMapExclusiveContextsMayShareButUnknownContextStillConflicts()
    {
      using var f = new Fixture();
      string one = f.Context(f.FirstAuthored);
      string two = f.Context(f.SecondAuthored);
      f.Exclude(one, two);
      var policy = f.Policy();
      Assert.That(((AuthoredInputConflictPolicy)policy).Evaluate(f.FirstRuntime, f.SecondRuntime),
        Is.EqualTo(InputCoexistenceDisposition.Exclusive));
      Assert.That(policy.CanCoexist(f.FirstRuntime, f.SecondRuntime), Is.False);
      Assert.That(policy.CanCoexist(f.SecondRuntime, f.FirstRuntime), Is.False, "Exclusivity is symmetric.");
      using var rebinder = new InputRebinderService(f.Source, policy);
      rebinder.RegisterAction(f.FirstAuthored);
      rebinder.RegisterAction(f.SecondAuthored);
      Assert.That(rebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.False);
      rebinder.RegisterAction(f.ThirdAuthored);
      InputAction collision = null;
      using var subscription = rebinder.OnBindingConflictFound.Subscribe(value => collision = value.conflictingAction);
      Assert.That(rebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True);
      Assert.That(collision, Is.SameAs(f.ThirdRuntime), "An undeclared usage stays conservative.");
    }

    [Test]
    public void SharedCommonUsageDefeatsOneExclusiveContextPair()
    {
      using var f = new Fixture();
      string one = f.Context(f.FirstAuthored);
      string two = f.Context(f.SecondAuthored);
      f.Context(f.FirstAuthored); // An additional common usage is not covered by the exclusion.
      f.Exclude(one, two);
      var policy = f.Policy();
      Assert.That(policy.CanCoexist(f.FirstRuntime, f.SecondRuntime), Is.True,
        "All possible usage pairs, not only one favorable pair, must be exclusive.");
      using var rebinder = new InputRebinderService(f.Source, policy);
      rebinder.RegisterAction(f.FirstAuthored);
      rebinder.RegisterAction(f.SecondAuthored);
      Assert.That(rebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True);
    }

    [Test]
    public void ForeignSameGuidDoesNotInheritOwnedExclusivity()
    {
      using var f = new Fixture();
      string one = f.Context(f.FirstAuthored);
      string two = f.Context(f.SecondAuthored);
      f.Exclude(one, two);
      var policy = f.Policy();
      Assert.That(f.ForeignFirst.id, Is.EqualTo(f.FirstAuthored.id));
      Assert.That(f.Source.ResolveRuntimeAction(f.ForeignFirst), Is.SameAs(f.ForeignFirst));
      Assert.That(((AuthoredInputConflictPolicy)policy).Evaluate(f.FirstRuntime, f.SecondRuntime),
        Is.EqualTo(InputCoexistenceDisposition.Exclusive));
      Assert.That(policy.CanCoexist(f.FirstRuntime, f.SecondRuntime), Is.False);
      Assert.That(policy.CanCoexist(f.ForeignFirst, f.SecondRuntime), Is.True);
      using var rebinder = new InputRebinderService(f.Source, policy);
      rebinder.RegisterAction(f.SecondAuthored);
      InputAction collision = null;
      using var subscription = rebinder.OnBindingConflictFound.Subscribe(value => collision = value.conflictingAction);
      Assert.That(rebinder.CheckBindingConflict(f.ForeignFirst, 0, "<Keyboard>/q"), Is.True);
      Assert.That(collision, Is.SameAs(f.SecondRuntime));
      Assert.That(f.ForeignFirst.bindings[0].overridePath, Is.Null);
      Assert.That(f.FirstRuntime.bindings[0].overridePath, Is.Null);
    }

    [Test]
    public void CoactiveOwnershipIsDistinctFromMutualExclusion()
    {
      using var f = new Fixture();
      f.Context(f.FirstAuthored, f.SecondAuthored);
      f.DeclareOwnedSharing(f.FirstAuthored, f.SecondAuthored);
      var policy = f.Policy();
      Assert.That(policy.CanCoexist(f.FirstRuntime, f.SecondRuntime), Is.True,
        "A consumption boundary does not make coactive contexts exclusive.");
      Assert.That(((AuthoredInputConflictPolicy)policy).Evaluate(f.FirstRuntime, f.SecondRuntime),
        Is.EqualTo(InputCoexistenceDisposition.OwnedSharing));
      Assert.That(f.IsOwnedSharing(policy, f.FirstRuntime, f.SecondRuntime), Is.True,
        "A distinct explicit decision is needed to permit owned sharing.");
      using var rebinder = new InputRebinderService(f.Source, policy);
      rebinder.RegisterAction(f.FirstAuthored);
      rebinder.RegisterAction(f.SecondAuthored);
      Assert.That(rebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True,
        "An authored declaration alone cannot prove an enforced runtime gate.");
      // An authored declaration does not enforce consumption. Companion real-gesture acceptance is required:
      // InputContextConflictOwnershipTests must exercise the same authored
      // ownership declaration, unavailable owner and immediate-close paths.
    }

    private sealed class Fixture : IDisposable
    {
      private readonly List<Object> owned = new List<Object>();
      private readonly ScriptableObject catalog;
      private readonly Type policyType;
      private InputActionAsset authored, foreign;
      public InputAction FirstAuthored, SecondAuthored, ThirdAuthored;
      public InputAction FirstRuntime, SecondRuntime, ThirdRuntime, ForeignFirst;
      public InputService Source;

      public Fixture()
      {
        try
        {
          var assembly = typeof(InputService).Assembly;
          var catalogType = assembly.GetType("MToolKit.Runtime.Input.Contexts.InputCoexistenceCatalog");
          policyType = assembly.GetType("MToolKit.Runtime.Input.Contexts.AuthoredInputConflictPolicy");
          Assert.That(catalogType, Is.Not.Null, "RED prerequisite: create the authored catalog scaffold.");
          Assert.That(policyType, Is.Not.Null, "RED prerequisite: create the source-aware policy scaffold.");
          Assert.That(typeof(ScriptableObject).IsAssignableFrom(catalogType), Is.True);
          catalog = Own(ScriptableObject.CreateInstance(catalogType));
          authored = Own(ScriptableObject.CreateInstance<InputActionAsset>());
          var ui = authored.AddActionMap("UI");
          FirstAuthored = ui.AddAction("Previous", binding: "<Keyboard>/q");
          SecondAuthored = ui.AddAction("Other", binding: "<Keyboard>/q");
          ThirdAuthored = authored.AddActionMap("Gameplay").AddAction("Third", binding: "<Keyboard>/q");
          _ = FirstAuthored.id; _ = SecondAuthored.id; _ = ThirdAuthored.id;
          foreign = Own(InputActionAsset.FromJson(authored.ToJson()));
          ForeignFirst = foreign.FindAction(FirstAuthored.id);
          Source = new InputService(); Source.Initialize(authored);
          FirstRuntime = Source.ResolveRuntimeAction(FirstAuthored);
          SecondRuntime = Source.ResolveRuntimeAction(SecondAuthored);
          ThirdRuntime = Source.ResolveRuntimeAction(ThirdAuthored);
          Assert.That(FirstRuntime, Is.Not.SameAs(FirstAuthored));
          Assert.That(ForeignFirst, Is.Not.Null);
        }
        catch { Dispose(); throw; }
      }

      public string Context(params InputAction[] actions)
      {
        var id = Guid.NewGuid().ToString("D");
        var serialized = new SerializedObject(catalog);
        var contexts = Required(serialized.FindProperty("contexts"), "contexts");
        int index = contexts.arraySize++;
        var entry = contexts.GetArrayElementAtIndex(index);
        Required(entry.FindPropertyRelative("stableContextGuid"), "stableContextGuid").stringValue = id;
        var refs = Required(entry.FindPropertyRelative("actions"), "actions");
        refs.arraySize = actions.Length;
        for (int i = 0; i < actions.Length; i++)
          refs.GetArrayElementAtIndex(i).objectReferenceValue = Own(InputActionReference.Create(actions[i]));
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return id;
      }

      public void Exclude(string first, string second)
      {
        var serialized = new SerializedObject(catalog);
        var pairs = Required(serialized.FindProperty("exclusivePairs"), "exclusivePairs");
        var entry = pairs.GetArrayElementAtIndex(pairs.arraySize++);
        Required(entry.FindPropertyRelative("firstContextGuid"), "firstContextGuid").stringValue = first;
        Required(entry.FindPropertyRelative("secondContextGuid"), "secondContextGuid").stringValue = second;
        serialized.ApplyModifiedPropertiesWithoutUndo();
      }

      public void DeclareOwnedSharing(InputAction owner, InputAction gated)
      {
        var serialized = new SerializedObject(catalog);
        var pairs = Required(serialized.FindProperty("ownedSharing"), "ownedSharing");
        var entry = pairs.GetArrayElementAtIndex(pairs.arraySize++);
        Required(entry.FindPropertyRelative("ownerAction"), "ownerAction").objectReferenceValue = Own(InputActionReference.Create(owner));
        Required(entry.FindPropertyRelative("gatedAction"), "gatedAction").objectReferenceValue = Own(InputActionReference.Create(gated));
        serialized.ApplyModifiedPropertiesWithoutUndo();
      }

      public IInputBindingConflictPolicy Policy()
      {
        var constructor = policyType.GetConstructor(new[] { typeof(IInputActionSource), catalog.GetType() });
        Assert.That(constructor, Is.Not.Null, "RED prerequisite: author/source constructor.");
        return (IInputBindingConflictPolicy)constructor.Invoke(new object[] { Source, catalog });
      }

      public bool IsOwnedSharing(IInputBindingConflictPolicy policy, InputAction owner, InputAction gated)
      {
        var method = policyType.GetMethod("IsOwnedSharing", new[] { typeof(InputAction), typeof(InputAction) });
        Assert.That(method, Is.Not.Null, "RED prerequisite: distinguish coactive ownership from exclusivity.");
        return (bool)method.Invoke(policy, new object[] { owner, gated });
      }

      private static SerializedProperty Required(SerializedProperty property, string name)
      { Assert.That(property, Is.Not.Null, "RED prerequisite: authored " + name); return property; }
      private T Own<T>(T value) where T : Object { owned.Add(value); return value; }
      public void Dispose()
      {
        Source?.Dispose();
        for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) Object.DestroyImmediate(owned[i]);
      }
    }
  }
}
