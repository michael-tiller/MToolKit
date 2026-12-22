using System;
using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Authored identity of an extensible semantic input role.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Role")]
  public sealed class InputRoleDefinition : ScriptableObject
  {
    [SerializeField] private string stableGuid;

    public bool TryGetId(out InputRoleId id)
    {
      if (Guid.TryParse(stableGuid, out var value) && value != Guid.Empty)
      {
        id = new InputRoleId(value);
        return true;
      }
      id = default;
      return false;
    }
  }
}
