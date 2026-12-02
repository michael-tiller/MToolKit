// Exercises the package-authored profiles, independently of a game project.
using System;
using System.Collections.Generic;
using System.Linq;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.InputSystem;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public class SharedRoleAndTemplateTests
  {
    private const string GenericPath =
      "Packages/com.michael-tiller.mtoolkit/Runtime/Input/Profiles/GenericMenu.asset";
    private const string ContextExamplePath =
      "Packages/com.michael-tiller.mtoolkit/Tests/Editor/Runtime/Input/Fixtures/ContextReference.asset";

    [Test]
    public void StandardRolesHaveStableDistinctNonemptyIdsAndPreserveExistingProjectIds()
    {
      Assert.That(InputStandardRoles.Back.Value, Is.EqualTo(Guid.Parse("d99e510f-f49e-47b0-a4a4-0e49e1b114df")));
      Assert.That(InputStandardRoles.Previous.Value, Is.EqualTo(Guid.Parse("b7189bce-3622-4386-ac3b-be3edad47c86")));
      Assert.That(InputStandardRoles.Next.Value, Is.EqualTo(Guid.Parse("19636178-8b8d-432c-9d63-fcdc20ee0099")));
      Assert.That(InputStandardRoles.PointerSubmit.Value, Is.EqualTo(Guid.Parse("d2766d54-ab22-4a08-aa04-df4221ce2f40")));
      var all = new[] { InputStandardRoles.Navigate, InputStandardRoles.Point, InputStandardRoles.Scroll,
        InputStandardRoles.Submit, InputStandardRoles.PointerSubmit, InputStandardRoles.Back, InputStandardRoles.DismissAll,
        InputStandardRoles.Previous, InputStandardRoles.Next, InputStandardRoles.PreviousSecondary,
        InputStandardRoles.NextSecondary, InputStandardRoles.Auxiliary, InputStandardRoles.Additional,
        InputStandardRoles.FurtherAuxiliary1, InputStandardRoles.FurtherAuxiliary2,
        InputStandardRoles.CategoryPrevious, InputStandardRoles.CategoryNext,
        InputStandardRoles.VariantPrevious, InputStandardRoles.VariantNext, InputStandardRoles.OpenContext };
      Assert.That(all.All(id => id.Value != Guid.Empty), Is.True);
      Assert.That(all.Distinct().Count(), Is.EqualTo(all.Length));
      foreach (var field in typeof(InputStandardRoles).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
      {
        if (field.FieldType != typeof(InputRoleId)) continue;
        var asset = AssetDatabase.LoadAssetAtPath<InputRoleDefinition>(
          "Packages/com.michael-tiller.mtoolkit/Runtime/Input/Profiles/Roles/" + field.Name + ".asset");
        Assert.That(asset, Is.Not.Null, "A reusable authored role must accompany " + field.Name);
        Assert.That(asset.TryGetId(out var authored), Is.True);
        Assert.That(authored, Is.EqualTo((InputRoleId)field.GetValue(null)), "The authored and typed IDs must agree.");
        Assert.That(asset.TryGetId(out var reread), Is.True);
        Assert.That(reread, Is.EqualTo(authored), "Reading an asset must not generate a new ID.");
      }
    }

    private static IEnumerable<TestCaseData> GenericDefaults()
    {
      yield return new TestCaseData(InputStandardRoles.Submit, "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Gamepad>/buttonSouth");
      yield return new TestCaseData(InputStandardRoles.Back, "<Keyboard>/escape", "<Keyboard>/backspace", "<Gamepad>/buttonEast");
      yield return new TestCaseData(InputStandardRoles.Auxiliary, "<Keyboard>/space", "", "<Gamepad>/buttonWest");
      yield return new TestCaseData(InputStandardRoles.Additional, "<Keyboard>/f", "", "<Gamepad>/buttonNorth");
      yield return new TestCaseData(InputStandardRoles.FurtherAuxiliary1, "<Keyboard>/ctrl", "", "<Gamepad>/leftStickPress");
      yield return new TestCaseData(InputStandardRoles.FurtherAuxiliary2, "<Keyboard>/tab", "", "<Gamepad>/rightStickPress");
      yield return new TestCaseData(InputStandardRoles.Previous, "<Keyboard>/q", "<Keyboard>/pageUp", "<Gamepad>/leftShoulder");
      yield return new TestCaseData(InputStandardRoles.Next, "<Keyboard>/e", "<Keyboard>/pageDown", "<Gamepad>/rightShoulder");
      yield return new TestCaseData(InputStandardRoles.PreviousSecondary, "<Keyboard>/z", "", "<Gamepad>/leftTrigger");
      yield return new TestCaseData(InputStandardRoles.NextSecondary, "<Keyboard>/x", "", "<Gamepad>/rightTrigger");
    }

    [TestCaseSource(nameof(GenericDefaults))]
    public void GenericTemplatePublishesTheAuthoredThreeSlotDefaults(InputRoleId role,
      string primary, string alternate, string gamepad)
    {
      var template = AssetDatabase.LoadAssetAtPath<InputContextProfileTemplate>(GenericPath);
      Assert.That(template, Is.Not.Null);
      Assert.That(template.TryGetBinding(role, out var binding), Is.True);
      Assert.That(binding.Defaults.KeyboardPrimary, Is.EqualTo(primary));
      Assert.That(binding.Defaults.KeyboardAlternate, Is.EqualTo(alternate));
      Assert.That(binding.Defaults.Gamepad, Is.EqualTo(gamepad));
      Assert.That(binding.Slot.Value, Is.Not.EqualTo(Guid.Empty));
    }

    [Test]
    public void NavigationAndPointerDefaultsKeepProjectOwnedCompositeAndDeviceShapes()
    {
      var template = AssetDatabase.LoadAssetAtPath<InputContextProfileTemplate>(GenericPath);
      Assert.That(template, Is.Not.Null, "The package must ship its generic default profile.");
      Assert.That(template.TryGetBinding(InputStandardRoles.Navigate, out var navigation), Is.True);
      Assert.That(navigation.Defaults.Layout, Is.EqualTo(InputDefaultBindingLayout.ProjectAuthoredComposite));
      Assert.That(navigation.Activation, Is.InstanceOf<InputRepeatActivation>());
      Assert.That(template.TryGetBinding(InputStandardRoles.Point, out var pointing), Is.True);
      Assert.That(pointing.Defaults.Layout, Is.EqualTo(InputDefaultBindingLayout.ProjectAuthoredPointer));
      Assert.That(pointing.Activation, Is.InstanceOf<InputContinuousValueActivation>());
      Assert.That(template.TryGetBinding(InputStandardRoles.Scroll, out var scroll), Is.True);
      Assert.That(scroll.Defaults.Layout, Is.EqualTo(InputDefaultBindingLayout.ProjectAuthoredPointer));
      Assert.That(scroll.Activation, Is.InstanceOf<InputContinuousValueActivation>());
    }

    [Test]
    public void ContextReferenceHasDistinctSimultaneousCategoryAndVariantAssignments()
    {
      var context = AssetDatabase.LoadAssetAtPath<InputContextProfileTemplate>(ContextExamplePath);
      Assert.That(context, Is.Not.Null);
      Check(context, InputStandardRoles.OpenContext, "<Keyboard>/tab", "<Gamepad>/leftShoulder");
      Check(context, InputStandardRoles.CategoryNext, "<Keyboard>/r", "<Gamepad>/rightShoulder");
      Check(context, InputStandardRoles.VariantPrevious, "<Keyboard>/q", "<Gamepad>/leftTrigger");
      Check(context, InputStandardRoles.VariantNext, "<Keyboard>/e", "<Gamepad>/rightTrigger");
      Check(context, InputStandardRoles.PreviousSecondary, "<Keyboard>/z", "<Gamepad>/dpad/left");
      Check(context, InputStandardRoles.NextSecondary, "<Keyboard>/x", "<Gamepad>/dpad/right");
      Assert.That(InputStandardRoles.CategoryNext, Is.Not.EqualTo(InputStandardRoles.VariantNext));
      // Tests must explicitly register and release only the relevant profile;
      // simply loading either asset must enable no actions.
    }

    private static void Check(InputContextProfileTemplate template, InputRoleId role, string key, string pad)
    {
      Assert.That(template.TryGetBinding(role, out var binding), Is.True);
      Assert.That(binding.Defaults.KeyboardPrimary, Is.EqualTo(key));
      Assert.That(binding.Defaults.Gamepad, Is.EqualTo(pad));
    }

    // Required resolver test (use the real cloned-source fixture, not fake GUIDs):
    // - Map generic Previous/Next slots to two authored references. Resolve both;
    //   assert exact execution clone instances, binding IDs, overrides and activation.
    // - Map contextual slots to distinct project actions; resolve separately and
    //   assert the generic action/override remained untouched and none was enabled.
    // - Map a slot to foreign same-GUID action, assert the exact foreign object survives.
    // - A missing/duplicate/invalid slot yields false with an empty result and does
    //   not enable actions or mutate canonical paths/player overrides.
    // - Reuse ContextualInputCoordinatorTests virtual devices to prove category and
    //   variant are independent while roles with multiple physical slots are one
    //   command, plus Vector2 processors and authored repeat are retained.
  }
}
