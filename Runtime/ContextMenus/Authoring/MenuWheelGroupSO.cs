using System;
using UnityEngine;

namespace MToolKit.ContextMenus.Authoring
{
  [CreateAssetMenu(menuName = "MToolKit/Context Menus/Wheel Group", fileName = "WheelGroup")]
  public sealed class MenuWheelGroupSO : ScriptableObject
  {
    [Serializable]
    public sealed class Entry
    {
      public string Id;
      public string Label;
      public string LabelKey;
      public string TableName = "Default String Table";
      public MenuActionSetSO ActionSet;
    }

    [Tooltip("The stable ID of the first active wheel. Leave blank to use the first entry.")]
    public string InitialWheelId;
    [Tooltip("Cycle through the wheels with one forward control.")]
    public bool ForwardOnly;
    public Entry[] Wheels = Array.Empty<Entry>();

    public MenuWheelGroup Create(MenuContext context)
    {
      if (context == null) throw new ArgumentNullException(nameof(context));
      var wheels = new MenuWheelSet[Wheels?.Length ?? 0];
      for (int i = 0; i < wheels.Length; i++)
      {
        var entry = Wheels[i];
        if (entry?.ActionSet == null)
          throw new InvalidOperationException($"Wheel group '{name}' requires an action set at index {i}.");
        wheels[i] = new MenuWheelSet(entry.Id, new MenuLabel(entry.Label, entry.LabelKey, entry.TableName),
          entry.ActionSet.Create(context));
      }
      return new MenuWheelGroup(wheels, string.IsNullOrWhiteSpace(InitialWheelId) ? null : InitialWheelId, ForwardOnly);
    }
  }
}
