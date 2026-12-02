using System;
using MToolKit.ContextMenus.Authoring;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.ContextMenus.Samples
{
  [CreateAssetMenu(menuName = "MToolKit/Samples/Action Menus/Command")]
  public sealed class GalleryCommandDefinitionSO : MenuActionDefinitionSO
  {
    [field: SerializeField] public MenuActionOutcome Outcome { get; set; } = MenuActionOutcome.Close;
    [field: SerializeField] public string CostText { get; set; }
    [field: SerializeField] public string UnavailableReason { get; set; }
    [field: SerializeField] public string[] WeaponTypes { get; set; } = Array.Empty<string>();
    [field: SerializeField] public Sprite[] WeaponImages { get; set; } = Array.Empty<Sprite>();
    [field: SerializeField] public Sprite[] AmmunitionIcons { get; set; } = Array.Empty<Sprite>();
    [field: SerializeField] public InputActionReference PreviousWeaponBinding { get; set; }
    [field: SerializeField] public InputActionReference NextWeaponBinding { get; set; }

    protected override MenuAction CreateAction(MenuContext context)
    {
      var weapons = WeaponTypes ?? Array.Empty<string>();
      var weaponActions = weapons.Length > 1 ? new[]
      {
        WeaponStep("previous-weapon", "Previous weapon", -1, PreviousWeaponBinding, weapons),
        WeaponStep("next-weapon", "Next weapon", 1, NextWeaponBinding, weapons)
      } : null;
      return new MenuAction(Id, LabelDescriptor,
        new MenuCommandBehavior(current =>
        {
          if (current.Target is MenuGalleryState active)
            active.Record(Id, weapons.Length > 0 ? active.ActiveWeapon(Id, weapons) : Label);
        }, Outcome), secondaryActions: weaponActions,
        state: current => GalleryDefinitionUtility.Availability(current, UnavailableReason),
        description: DescriptionDescriptor, icon: Icon, bindingHint: BindingHint,
        metadata: context.Target is MenuGalleryState model
          ? new MenuGalleryState.Details(model, CostText, Id, weapons, AmmunitionIcons, WeaponImages) : null);
    }

    private MenuAction WeaponStep(string id, string label, int direction, InputActionReference binding, string[] weapons)
      => new MenuAction(id, new MenuLabel(label), new MenuCommandBehavior(
        current => (current.Target as MenuGalleryState)?.CycleWeapon(Id, weapons, direction), MenuActionOutcome.Refresh),
        state: GalleryDefinitionUtility.SecondaryAvailability, bindingHint: binding);
  }

  internal static class GalleryDefinitionUtility
  {
    public static MenuActionState SecondaryAvailability(MenuContext context)
    {
      var model = context.Target as MenuGalleryState;
      return new MenuActionState(model?.IsValid == true, model?.VariantsEnabled == true,
        disabledReason: model?.VariantsEnabled == true ? null : "Secondary actions disabled by gallery control");
    }

    public static MenuActionState Availability(MenuContext context, string reason = null, bool isChecked = false)
    {
      var model = context?.Target as MenuGalleryState;
      if (model == null || !model.IsValid) return new MenuActionState(true, false, disabledReason: "Gallery target unavailable");
      bool enabled = model.CommandsEnabled && string.IsNullOrEmpty(reason);
      return new MenuActionState(true, enabled, isChecked, enabled ? null : reason ?? "Commands disabled by gallery control");
    }
  }
}
