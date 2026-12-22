using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Authored potential input usages and their context relationships.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Coexistence Catalog")]
  public sealed class InputCoexistenceCatalog : ScriptableObject
  {
    [Serializable]
    internal sealed class ContextEntry
    {
      [SerializeField] private string stableContextGuid;
      [SerializeField] private InputActionReference[] actions = Array.Empty<InputActionReference>();
      internal string StableContextGuid => stableContextGuid;
      internal InputActionReference[] Actions => actions;
    }

    [Serializable]
    internal sealed class ExclusivePair
    {
      [SerializeField] private string firstContextGuid;
      [SerializeField] private string secondContextGuid;
      internal string First => firstContextGuid;
      internal string Second => secondContextGuid;
    }

    [Serializable]
    internal sealed class OwnedSharing
    {
      [SerializeField] private InputActionReference ownerAction;
      [SerializeField] private InputActionReference gatedAction;
      internal InputActionReference Owner => ownerAction;
      internal InputActionReference Gated => gatedAction;
    }

    [SerializeField] private ContextEntry[] contexts = Array.Empty<ContextEntry>();
    [SerializeField] private ExclusivePair[] exclusivePairs = Array.Empty<ExclusivePair>();
    [SerializeField] private OwnedSharing[] ownedSharing = Array.Empty<OwnedSharing>();

    internal ContextEntry[] Contexts => contexts;
    internal ExclusivePair[] ExclusivePairs => exclusivePairs;
    internal OwnedSharing[] OwnedSharingPairs => ownedSharing;
  }
}
