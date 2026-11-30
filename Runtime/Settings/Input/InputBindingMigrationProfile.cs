using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Settings.Input
{
  /// <summary>Authored legacy-binding migration rules for one exact input asset.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Binding Migration Profile")]
  public sealed class InputBindingMigrationProfile : ScriptableObject
  {
    [Serializable]
    private sealed class Entry
    {
      [SerializeField] public string actionId;
      [SerializeField] public string anchorId;
      [SerializeField] public string[] disableIds;
    }

    [SerializeField] private InputActionAsset authoredActionAsset;
    [SerializeField] private Entry[] entries = Array.Empty<Entry>();

    /// <summary>Validate exact source identity and build immutable typed rules before settings load.</summary>
    public IReadOnlyList<InputBindingMigrationRule> ResolveFor(InputActionAsset authoredAsset)
    {
      if (authoredActionAsset == null || !ReferenceEquals(authoredActionAsset, authoredAsset))
        throw new InvalidOperationException("Binding migration profile does not belong to this authored input asset.");
      var result = new List<InputBindingMigrationRule>();
      var actionIds = new HashSet<Guid>();
      var bindingIds = new HashSet<Guid>();
      foreach (var entry in entries ?? Array.Empty<Entry>())
      {
        if (entry == null || !Guid.TryParse(entry.actionId, out var actionId) || actionId == Guid.Empty ||
            !Guid.TryParse(entry.anchorId, out var anchorId) || anchorId == Guid.Empty)
          throw new InvalidOperationException("Binding migration profile contains an invalid action or anchor ID.");
        if (!actionIds.Add(actionId) || !bindingIds.Add(anchorId))
          throw new InvalidOperationException("Binding migration profile contains duplicate rules or anchor IDs.");
        var action = authoredAsset.FindAction(actionId);
        if (action == null || !Contains(action, anchorId))
          throw new InvalidOperationException("Binding migration profile refers to a missing action or anchor binding.");
        var disabled = new List<Guid>();
        foreach (var raw in entry.disableIds ?? Array.Empty<string>())
        {
          if (!Guid.TryParse(raw, out var id) || id == Guid.Empty || !bindingIds.Add(id) || !Contains(action, id))
            throw new InvalidOperationException("Binding migration profile contains an invalid or duplicate target binding.");
          disabled.Add(id);
        }
        if (disabled.Count == 0)
          throw new InvalidOperationException("Binding migration profile must specify at least one target binding.");
        result.Add(new InputBindingMigrationRule(actionId, anchorId, disabled));
      }
      return result.AsReadOnly();
    }

    private static bool Contains(InputAction action, Guid bindingId)
    {
      foreach (var binding in action.bindings)
        if (binding.id == bindingId) return true;
      return false;
    }
  }
}
