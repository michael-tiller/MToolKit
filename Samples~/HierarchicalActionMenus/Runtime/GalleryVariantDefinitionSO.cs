using MToolKit.ContextMenus.Authoring;
using UnityEngine;

namespace MToolKit.ContextMenus.Samples
{
  [CreateAssetMenu(menuName = "MToolKit/Samples/Action Menus/Secondary Variant")]
  public sealed class GalleryVariantDefinitionSO : MenuActionDefinitionSO
  {
    [field: SerializeField] public bool Backwards { get; set; }

    protected override MenuAction CreateAction(MenuContext context)
      => new MenuAction(Id, LabelDescriptor,
        new MenuCommandBehavior(current => (current.Target as MenuGalleryState)?.CycleVariant(Backwards), MenuActionOutcome.Refresh),
        state: GalleryDefinitionUtility.SecondaryAvailability, description: DescriptionDescriptor,
        icon: Icon, bindingHint: BindingHint);
  }
}
