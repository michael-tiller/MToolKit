// Generic package fixture using real SettingsPlugin, DI and an authored catalog.
using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Settings;
using MToolKit.Runtime.Settings.Interfaces;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Settings
{
  public sealed class CoexistenceSettingsBootstrapTests
  {
    [Test]
    public void SharedRebinderGetsExclusivePolicyBeforeSettingsUseAndRetiresWithScope()
    {
      using var f = new Fixture(shared: true);
      Assert.That(f.Settings.InputSettings.RebinderService, Is.SameAs(f.RootRebinder));
      Assert.That(f.RootRebinder.ActionSource, Is.SameAs(f.Source));
      Assert.That(f.RootRebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.False,
        "The actual root rebinder must apply the settings-owned authored exclusion.");
      f.ThirdRuntime.ApplyBindingOverride(0, "<Keyboard>/q");
      Assert.That(f.RootRebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True,
        "A third unknown/simultaneous use remains a conflict.");
      f.ThirdRuntime.RemoveBindingOverride(0);
      Assert.That(f.RootRebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.False);
      f.SecondRuntime.ApplyBindingOverride(0, "<Keyboard>/q");
      var saved = f.Source.RuntimeActions.SaveBindingOverridesAsJson();
      f.DisposeSettingsOnly();
      Assert.That(f.SecondRuntime.bindings[0].overridePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(f.RootRebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True,
        "Without the settings-owned catalog, the shared rebinder returns to conservative behavior.");
      f.Source.RuntimeActions.RemoveAllBindingOverrides();
      f.Source.RuntimeActions.LoadBindingOverridesFromJson(saved);
      Assert.That(f.SecondRuntime.bindings[0].overridePath, Is.EqualTo("<Keyboard>/q"));
    }

    [Test]
    public void SettingsOwnedRebinderUsesSameAuthoredConflictPolicy()
    {
      using var f = new Fixture(shared: false);
      var actual = f.Settings.InputSettings.RebinderService;
      Assert.That(actual.ActionSource, Is.SameAs(f.Source));
      Assert.That(actual.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.False);
      f.ThirdRuntime.ApplyBindingOverride(0, "<Keyboard>/q");
      Assert.That(actual.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.True);
    }

    [Test]
    public void ForeignSameGuidIsNotCoveredByOwnedSourceExclusion()
    {
      using var f = new Fixture(shared: true);
      var foreign = InputActionAsset.FromJson(f.Authored.ToJson());
      try
      {
        var foreignFirst = foreign.FindAction(f.FirstAuthored.id);
        Assert.That(foreignFirst, Is.Not.Null);
        Assert.That(foreignFirst.id, Is.EqualTo(f.FirstRuntime.id));
        Assert.That(f.Source.ResolveRuntimeAction(foreignFirst), Is.SameAs(foreignFirst));
        Assert.That(f.RootRebinder.CheckBindingConflict(f.FirstAuthored, 0, "<Keyboard>/q"), Is.False);
        Assert.That(f.RootRebinder.CheckBindingConflict(foreignFirst, 0, "<Keyboard>/q"), Is.True);
        Assert.That(foreignFirst.bindings[0].overridePath, Is.Null);
      }
      finally { Object.DestroyImmediate(foreign); }
    }

    private sealed class Fixture : IDisposable
    {
      private readonly List<Object> owned = new List<Object>();
      private GameObject host;
      private IObjectResolver resolver;
      public InputActionAsset Authored;
      public InputAction FirstAuthored, SecondAuthored, FirstRuntime, SecondRuntime, ThirdRuntime;
      public InputService Source;
      public InputRebinderService RootRebinder;
      public SettingsSystem Settings;

      public Fixture(bool shared)
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Use an isolated Editor scene.");
        try
        {
          Authored = Own(ScriptableObject.CreateInstance<InputActionAsset>());
          FirstAuthored = Authored.AddActionMap("FirstMode").AddAction("First", binding: "<Keyboard>/q");
          SecondAuthored = Authored.AddActionMap("SecondMode").AddAction("Second", binding: "<Keyboard>/q");
          var third = Authored.AddActionMap("UI").AddAction("Third", binding: "<Keyboard>/r");
          _ = FirstAuthored.id; _ = SecondAuthored.id; _ = third.id;
          var catalog = Own(ScriptableObject.CreateInstance<InputCoexistenceCatalog>());
          var firstRef = Own(InputActionReference.Create(FirstAuthored));
          var secondRef = Own(InputActionReference.Create(SecondAuthored));
          var firstContext = Guid.NewGuid().ToString("D");
          var secondContext = Guid.NewGuid().ToString("D");
          var catalogData = new SerializedObject(catalog);
          var contexts = catalogData.FindProperty("contexts");
          Assert.That(contexts, Is.Not.Null);
          contexts.arraySize = 2;
          AuthorContext(contexts.GetArrayElementAtIndex(0), firstContext, firstRef);
          AuthorContext(contexts.GetArrayElementAtIndex(1), secondContext, secondRef);
          var pairs = catalogData.FindProperty("exclusivePairs");
          Assert.That(pairs, Is.Not.Null); pairs.arraySize = 1;
          pairs.GetArrayElementAtIndex(0).FindPropertyRelative("firstContextGuid").stringValue = firstContext;
          pairs.GetArrayElementAtIndex(0).FindPropertyRelative("secondContextGuid").stringValue = secondContext;
          catalogData.ApplyModifiedPropertiesWithoutUndo();
          Source = new InputService(); Source.Initialize(Authored);
          FirstRuntime = Source.ResolveRuntimeAction(FirstAuthored);
          SecondRuntime = Source.ResolveRuntimeAction(SecondAuthored);
          ThirdRuntime = Source.ResolveRuntimeAction(third);
          Assert.That(FirstRuntime, Is.Not.SameAs(FirstAuthored));
          Assert.That(FirstRuntime.bindings[0].id, Is.EqualTo(FirstAuthored.bindings[0].id));
          host = new GameObject("Inactive generic settings policy fixture"); host.SetActive(false);
          var plugin = host.AddComponent<SettingsPlugin>();
          var pluginData = new SerializedObject(plugin);
          var actions = pluginData.FindProperty("inputActionAsset");
          Assert.That(actions, Is.Not.Null); actions.objectReferenceValue = Authored;
          var configuredCatalog = pluginData.FindProperty("inputCoexistenceCatalog");
          Assert.That(configuredCatalog, Is.Not.Null, "Fixture prerequisite: install the inert catalog field first.");
          configuredCatalog.objectReferenceValue = catalog;
          pluginData.ApplyModifiedPropertiesWithoutUndo();
          var builder = new ContainerBuilder();
          builder.RegisterInstance(Source).As<IInputActionSource>();
          if (shared)
          {
            RootRebinder = new InputRebinderService(Source);
            RootRebinder.RegisterAction(FirstAuthored); RootRebinder.RegisterAction(SecondAuthored);
            Assert.That(RootRebinder.CheckBindingConflict(FirstAuthored, 0, "<Keyboard>/q"), Is.True,
              "Positive control: before settings bootstrap, same-key actions conflict conservatively.");
            builder.RegisterInstance(RootRebinder);
          }
          plugin.Register(builder);
          resolver = builder.Build();
          Settings = (SettingsSystem)resolver.Resolve<ISettingsSystem>();
          Assert.That(Settings.InputSettings.InputActions, Is.SameAs(Source.RuntimeActions));
        }
        catch { Dispose(); throw; }
      }
      private static void AuthorContext(SerializedProperty context, string id, InputActionReference action)
      {
        context.FindPropertyRelative("stableContextGuid").stringValue = id;
        var refs = context.FindPropertyRelative("actions"); refs.arraySize = 1;
        refs.GetArrayElementAtIndex(0).objectReferenceValue = action;
      }
      private T Own<T>(T value) where T : Object { owned.Add(value); return value; }
      public void DisposeSettingsOnly() { Settings?.Dispose(); Settings = null; }
      public void Dispose()
      {
        Settings?.Dispose(); resolver?.Dispose(); RootRebinder?.Dispose(); Source?.Dispose();
        if (host != null) Object.DestroyImmediate(host);
        for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) Object.DestroyImmediate(owned[i]);
      }
    }
  }
}
