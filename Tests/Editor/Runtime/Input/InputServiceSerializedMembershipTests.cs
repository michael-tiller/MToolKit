// This test creates and deletes one uniquely named, test-owned asset.
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputServiceSerializedMembershipTests
  {
    [Test]
    public void NullSerializedBackReferencesUseActualSourceMembershipAndPreserveForeignCollision()
    {
      // InputService.Initialize assigns the first active PlayerInput's actions.
      // Run against a clean isolated Editor scene rather than changing one owned
      // by a user or another test.
      Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null,
        "Run this fixture in an isolated Editor scene without an active PlayerInput.");

      string path = AssetDatabase.GenerateUniqueAssetPath("Assets/__mtoolkit_serialized_membership_test.asset");
      InputActionAsset authored = null;
      InputActionAsset foreign = null;
      InputService service = null;
      bool created = false;
      try
      {
        authored = ScriptableObject.CreateInstance<InputActionAsset>();
        var original = authored.AddActionMap("Player")
          .AddAction("Confirm", InputActionType.Button, "<Keyboard>/q");
        var actionId = original.id;
        var bindingId = original.bindings[0].id;
        AssetDatabase.CreateAsset(authored, path);
        created = true;
        ClearMapAssetBackReferences(authored);
        EditorUtility.SetDirty(authored);
        AssetDatabase.SaveAssetIfDirty(authored);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        authored = AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
        Assert.That(authored, Is.Not.Null);

        var sourceAction = authored.FindAction(actionId);
        Assert.That(sourceAction, Is.Not.Null);
        Assert.That(sourceAction.actionMap, Is.SameAs(authored.actionMaps[0]));
        Assert.That(sourceAction.actionMap.asset, Is.Null,
          "The serialized asset must actually reproduce the null-back-reference defect.");
        Assert.That(sourceAction.bindings[0].id, Is.EqualTo(bindingId));

        // FromJson intentionally retains IDs but creates distinct map/action objects.
        foreign = InputActionAsset.FromJson(authored.ToJson());
        ClearMapAssetBackReferences(foreign);
        var foreignAction = foreign.FindAction(actionId);
        Assert.That(foreignAction, Is.Not.Null);
        Assert.That(foreignAction.id, Is.EqualTo(sourceAction.id));
        Assert.That(foreignAction.bindings[0].id, Is.EqualTo(bindingId));
        Assert.That(foreignAction, Is.Not.SameAs(sourceAction));
        Assert.That(foreignAction.actionMap.asset, Is.Null);

        service = new InputService();
        Assert.That(service.ResolveRuntimeAction(null), Is.Null);
        service.Initialize(authored);
        var runtimeAction = service.RuntimeActions.FindAction(actionId);
        Assert.That(runtimeAction, Is.Not.Null);
        Assert.That(runtimeAction, Is.Not.SameAs(sourceAction));
        runtimeAction.ApplyBindingOverride(0, "<Keyboard>/e");
        foreignAction.ApplyBindingOverride(0, "<Keyboard>/r");

        Assert.That(service.ResolveRuntimeAction(sourceAction), Is.SameAs(runtimeAction),
          "An actual member maps even when its map.asset is null.");
        Assert.That(service.ResolveRuntimeAction(runtimeAction), Is.SameAs(runtimeAction));
        Assert.That(service.ResolveRuntimeAction(foreignAction), Is.SameAs(foreignAction),
          "An unrelated object must remain foreign even when every GUID collides.");
        Assert.That(service.ResolveRuntimeAction(sourceAction).bindings[0].effectivePath, Is.EqualTo("<Keyboard>/e"));
        Assert.That(service.ResolveRuntimeAction(foreignAction).bindings[0].effectivePath, Is.EqualTo("<Keyboard>/r"));
        Assert.That(sourceAction.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));

        service.Dispose();
        Assert.That(service.RuntimeActions, Is.Null);
        Assert.That(service.ResolveRuntimeAction(sourceAction), Is.SameAs(sourceAction));
        Assert.That(service.ResolveRuntimeAction(foreignAction), Is.SameAs(foreignAction));
        Assert.That(service.ResolveRuntimeAction(null), Is.Null);
      }
      finally
      {
        service?.Dispose();
        if (foreign != null) Object.DestroyImmediate(foreign);
        if (created)
          Assert.That(AssetDatabase.DeleteAsset(path), Is.True, "Only delete the asset created by this test.");
        else if (authored != null)
          Object.DestroyImmediate(authored);
      }
    }

    private static void ClearMapAssetBackReferences(InputActionAsset asset)
    {
      var serialized = new SerializedObject(asset);
      var maps = serialized.FindProperty("m_ActionMaps");
      Assert.That(maps, Is.Not.Null);
      Assert.That(maps.arraySize, Is.GreaterThan(0));
      for (int i = 0; i < maps.arraySize; ++i)
      {
        var reference = maps.GetArrayElementAtIndex(i).FindPropertyRelative("m_Asset");
        Assert.That(reference, Is.Not.Null, "Unity Input System map schema changed.");
        reference.objectReferenceValue = null;
      }
      serialized.ApplyModifiedPropertiesWithoutUndo();
    }
  }
}
