using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  public readonly struct InputActionSlotId : IEquatable<InputActionSlotId>
  {
    public InputActionSlotId(Guid value) => Value = value;
    public Guid Value { get; }
    public bool Equals(InputActionSlotId other) => Value.Equals(other.Value);
    public override bool Equals(object value) => value is InputActionSlotId other && Equals(other);
    public override int GetHashCode() => Value.GetHashCode();
  }

  public enum InputDefaultBindingLayout { DiscreteSlots, ProjectAuthoredComposite, ProjectAuthoredPointer }

  [Serializable]
  public struct InputTemplateBindingDefaults
  {
    [SerializeField] private string keyboardPrimary;
    [SerializeField] private string keyboardAlternate;
    [SerializeField] private string gamepad;
    [SerializeField] private InputDefaultBindingLayout layout;
    public string KeyboardPrimary => keyboardPrimary ?? string.Empty;
    public string KeyboardAlternate => keyboardAlternate ?? string.Empty;
    public string Gamepad => gamepad ?? string.Empty;
    public InputDefaultBindingLayout Layout => layout;
  }

  [Serializable]
  public sealed class InputTemplateBinding
  {
    [SerializeField] private InputRoleDefinition role;
    [SerializeField] private string stableSlotGuid;
    [SerializeField] private string stableGestureGuid;
    [SerializeField] private InputActivationDefinition activation;
    [SerializeField] private InputBindingPolicy policy;
    [SerializeField] private string[] conflictingSlots = Array.Empty<string>();
    [SerializeField] private InputTemplateBindingDefaults defaults;

    public InputActionSlotId Slot => TryGuid(stableSlotGuid, out var value) ? new InputActionSlotId(value) : default;
    public InputTemplateBindingDefaults Defaults => defaults;
    public InputActivationDefinition Activation => activation;
    public InputBindingPolicy Policy => policy;
    internal IReadOnlyList<string> ConflictingSlots => conflictingSlots;
    public bool TryGetRole(out InputRoleId id)
    {
      id = default;
      return role != null && role.TryGetId(out id);
    }
    public bool TryGetGesture(out InputGestureId id)
    {
      id = default;
      if (!TryGuid(stableGestureGuid, out var value)) return false;
      id = new InputGestureId(value);
      return true;
    }
    internal static bool TryGuid(string text, out Guid value)
      => Guid.TryParse(text, out value) && value != Guid.Empty;
  }

  /// <summary>Reusable authored role-to-slot mappings independent of any project action asset.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Context Profile Template")]
  public sealed class InputContextProfileTemplate : ScriptableObject
  {
    [SerializeField] private InputTemplateBinding[] bindings = Array.Empty<InputTemplateBinding>();
    public IReadOnlyList<InputTemplateBinding> Bindings => Array.AsReadOnly(bindings ?? Array.Empty<InputTemplateBinding>());

    public bool TryGetBinding(InputRoleId role, out InputTemplateBinding binding)
    {
      binding = null;
      if (role.Value == Guid.Empty || bindings == null) return false;
      foreach (var candidate in bindings)
      {
        if (candidate == null || !candidate.TryGetRole(out var candidateRole)) { binding = null; return false; }
        if (!candidateRole.Equals(role)) continue;
        if (binding != null) { binding = null; return false; }
        binding = candidate;
      }
      return binding != null;
    }

    /// <summary>Resolve project-supplied authored references without altering their assets or bindings.</summary>
    public bool TryResolve(IInputActionSource source,
      IReadOnlyDictionary<InputActionSlotId, InputActionReference> actions,
      out IReadOnlyList<InputResolvedProfileBinding> result)
    {
      result = Array.Empty<InputResolvedProfileBinding>();
      if (source == null || actions == null || bindings == null) return false;
      var seenRoles = new HashSet<InputRoleId>();
      var resolved = new List<InputResolvedProfileBinding>(bindings.Length);
      foreach (var entry in bindings)
      {
        if (entry == null || !entry.TryGetRole(out var role) || !seenRoles.Add(role) ||
            !entry.TryGetGesture(out var gesture) || entry.Slot.Value == Guid.Empty || entry.Activation == null ||
            !actions.TryGetValue(entry.Slot, out var reference) || reference == null || reference.action == null)
          return false;
        var action = source.ResolveRuntimeAction(reference.action);
        if (action == null) return false;
        var conflicts = new List<InputActionConflict>();
        if (entry.ConflictingSlots != null)
          foreach (var text in entry.ConflictingSlots)
          {
            if (!InputTemplateBinding.TryGuid(text, out var value) ||
                !actions.TryGetValue(new InputActionSlotId(value), out var other) || other == null || other.action == null)
              return false;
            var resolvedConflict = source.ResolveRuntimeAction(other.action);
            if (resolvedConflict == null) return false;
            conflicts.Add(new InputActionConflict(resolvedConflict));
          }
        resolved.Add(new InputResolvedProfileBinding(gesture, role, action, entry.Activation, entry.Policy, conflicts));
      }
      result = resolved.AsReadOnly();
      return true;
    }
  }
}
