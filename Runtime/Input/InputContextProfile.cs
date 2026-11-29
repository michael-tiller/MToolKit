using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  public readonly struct InputGestureId : IEquatable<InputGestureId>
  {
    public InputGestureId(Guid value) => Value = value;
    public Guid Value { get; }
    public bool Equals(InputGestureId other) => Value.Equals(other.Value);
    public override bool Equals(object obj) => obj is InputGestureId other && Equals(other);
    public override int GetHashCode() => Value.GetHashCode();
  }

  [Serializable]
  public sealed class InputContextProfileBinding
  {
    [SerializeField] private string stableGestureGuid;
    [SerializeField] private InputRoleDefinition role;
    [SerializeField] private InputActionReference action;
    [SerializeField] private InputActivationDefinition activation;
    [SerializeField] private InputActionReference[] conflictingActions = Array.Empty<InputActionReference>();
    [SerializeField] private InputBindingPolicy policy;

    public InputBindingPolicy Policy => policy;
    internal InputRoleDefinition Role => role;
    internal InputActionReference Action => action;
    internal InputActivationDefinition Activation => activation;
    internal IReadOnlyList<InputActionReference> ConflictingActions => conflictingActions;
    internal bool TryGetGesture(out InputGestureId gesture)
    {
      if (Guid.TryParse(stableGestureGuid, out var value) && value != Guid.Empty)
      {
        gesture = new InputGestureId(value);
        return true;
      }
      gesture = default;
      return false;
    }
  }

  public readonly struct InputResolvedProfileBinding
  {
    public InputResolvedProfileBinding(InputGestureId gesture, InputRoleId role, InputAction action,
      InputActivationDefinition activation, InputBindingPolicy policy)
      : this(gesture, role, action, activation, policy, Array.Empty<InputActionConflict>()) { }
    public InputResolvedProfileBinding(InputGestureId gesture, InputRoleId role, InputAction action,
      InputActivationDefinition activation, InputBindingPolicy policy, IReadOnlyList<InputActionConflict> conflicts)
    {
      Gesture = gesture; Role = role; Action = action; Activation = activation; Policy = policy;
      Conflicts = conflicts == null ? (IReadOnlyList<InputActionConflict>)Array.Empty<InputActionConflict>()
        : new List<InputActionConflict>(conflicts).AsReadOnly();
    }
    public InputGestureId Gesture { get; }
    public InputRoleId Role { get; }
    public InputAction Action { get; }
    public InputActivationDefinition Activation { get; }
    public InputBindingPolicy Policy { get; }
    public IReadOnlyList<InputActionConflict> Conflicts { get; }
  }

  /// <summary>Authored role, action, activation, and rebinding assignments for a context.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Context Profile")]
  public sealed class InputContextProfile : ScriptableObject
  {
    [SerializeField] private InputContextProfileBinding[] bindings = Array.Empty<InputContextProfileBinding>();

    public IReadOnlyList<InputContextProfileBinding> Bindings => Array.AsReadOnly(bindings ?? Array.Empty<InputContextProfileBinding>());

    /// <summary>Resolves every authored role against one execution source without matching foreign assets by GUID.</summary>
    public bool TryResolveAll(IInputActionSource source, out IReadOnlyList<InputResolvedProfileBinding> resolved)
    {
      resolved = Array.Empty<InputResolvedProfileBinding>();
      if (source == null || bindings == null) return false;
      var result = new List<InputResolvedProfileBinding>(bindings.Length);
      foreach (var candidate in bindings)
      {
        if (candidate == null || candidate.Role == null || !candidate.Role.TryGetId(out var role) ||
            !TryResolve(source, role, out var binding)) return false;
        result.Add(binding);
      }
      resolved = result.AsReadOnly();
      return true;
    }

    public bool TryResolve(IInputActionSource source, InputRoleId role, out InputResolvedProfileBinding binding)
    {
      binding = default;
      if (source == null || role.Value == Guid.Empty || bindings == null) return false;

      InputContextProfileBinding selected = null;
      InputGestureId selectedGesture = default;
      foreach (var candidate in bindings)
      {
        if (candidate == null || candidate.Role == null || !candidate.Role.TryGetId(out var candidateRole))
          return false;
        if (!candidateRole.Equals(role)) continue;
        if (selected != null || !candidate.TryGetGesture(out selectedGesture) ||
            candidate.Action == null || candidate.Action.action == null || candidate.Activation == null)
          return false;
        selected = candidate;
      }

      if (selected == null) return false;
      var executionAction = source.ResolveRuntimeAction(selected.Action.action);
      if (executionAction == null) return false;
      var conflicts = new List<InputActionConflict>();
      if (selected.ConflictingActions != null)
        foreach (var reference in selected.ConflictingActions)
        {
          if (reference == null || reference.action == null) return false;
          var action = source.ResolveRuntimeAction(reference.action);
          if (action == null) return false;
          conflicts.Add(new InputActionConflict(action));
        }
      binding = new InputResolvedProfileBinding(selectedGesture, role, executionAction,
        selected.Activation, selected.Policy, conflicts);
      return true;
    }
  }
}
