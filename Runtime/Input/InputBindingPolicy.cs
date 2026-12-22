using System;
using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Independent authored binding, visibility, and player-permission policies.</summary>
  [Serializable]
  public struct InputBindingPolicy
  {
    [SerializeField] private bool internallyBindable;
    [SerializeField] private bool visibleInSettings;
    [SerializeField] private bool playerMayRebind;

    public bool InternallyBindable => internallyBindable;
    public bool VisibleInSettings => visibleInSettings;
    public bool PlayerMayRebind => playerMayRebind;
  }
}
