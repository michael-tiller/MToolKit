using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Describes a potential action pair; owned sharing still requires a runtime consumption boundary.</summary>
  public enum InputCoexistenceDisposition { Unknown, Simultaneous, Exclusive, OwnedSharing }

  /// <summary>Evaluates the catalog's declared complete set of possible action usages for one input source.</summary>
  /// <remarks>Unknown or invalid relationships remain conservative. An owned-sharing declaration does not prove enforcement.</remarks>
  public sealed class AuthoredInputConflictPolicy : IInputBindingConflictPolicy
  {
    private readonly IInputActionSource source;
    private readonly InputCoexistenceCatalog catalog;

    public AuthoredInputConflictPolicy(IInputActionSource source, InputCoexistenceCatalog catalog)
    {
      this.source = source ?? throw new ArgumentNullException(nameof(source));
      this.catalog = catalog != null ? catalog : throw new ArgumentNullException(nameof(catalog));
    }

    /// <summary>Classifies authored usage. OwnedSharing is a declaration, not a runtime guarantee.</summary>
    public InputCoexistenceDisposition Evaluate(InputAction first, InputAction second)
    {
      if (first == null || second == null || catalog == null) return InputCoexistenceDisposition.Unknown;
      first = source.ResolveRuntimeAction(first);
      second = source.ResolveRuntimeAction(second);
      if (first == null || second == null || !TryRead(out var usages, out var exclusions, out var sharing))
        return InputCoexistenceDisposition.Unknown;
      var firstContexts = new HashSet<Guid>();
      var secondContexts = new HashSet<Guid>();
      foreach (var usage in usages)
      {
        if (ReferenceEquals(usage.Action, first)) firstContexts.Add(usage.Context);
        if (ReferenceEquals(usage.Action, second)) secondContexts.Add(usage.Context);
      }
      if (firstContexts.Count == 0 || secondContexts.Count == 0) return InputCoexistenceDisposition.Unknown;
      bool allExclusive = true;
      foreach (var left in firstContexts)
        foreach (var right in secondContexts)
          if (left == right || !ContainsPair(exclusions, left, right)) allExclusive = false;
      if (allExclusive) return InputCoexistenceDisposition.Exclusive;

      // A pair-level sharing declaration cannot cover additional coactive usages.
      // Even here it is only metadata; CanCoexist deliberately keeps conflict checking enabled.
      if (firstContexts.Count == 1 && secondContexts.Count == 1 && firstContexts.SetEquals(secondContexts))
        foreach (var pair in sharing)
          if ((ReferenceEquals(pair.First, first) && ReferenceEquals(pair.Second, second)) ||
              (ReferenceEquals(pair.First, second) && ReferenceEquals(pair.Second, first)))
            return InputCoexistenceDisposition.OwnedSharing;
      return InputCoexistenceDisposition.Simultaneous;
    }

    /// <summary>Only explicit exclusivity exempts a pair from ordinary conflict checks.</summary>
    public bool CanCoexist(InputAction first, InputAction second)
      => Evaluate(first, second) != InputCoexistenceDisposition.Exclusive;

    /// <summary>Reports a declaration; callers must separately establish actual runtime ownership enforcement.</summary>
    public bool IsOwnedSharing(InputAction first, InputAction second)
      => Evaluate(first, second) == InputCoexistenceDisposition.OwnedSharing;

    private bool TryRead(out List<Usage> usages, out List<ContextPair> exclusions, out List<ActionPair> sharing)
    {
      usages = new List<Usage>();
      exclusions = new List<ContextPair>();
      sharing = new List<ActionPair>();
      if (catalog.Contexts == null || catalog.ExclusivePairs == null || catalog.OwnedSharingPairs == null) return false;
      var contexts = new HashSet<Guid>();
      foreach (var entry in catalog.Contexts)
      {
        if (entry == null || !Guid.TryParse(entry.StableContextGuid, out var id) || id == Guid.Empty ||
            !contexts.Add(id) || entry.Actions == null) return false;
        foreach (var reference in entry.Actions)
        {
          var action = Resolve(reference);
          if (action == null) return false;
          usages.Add(new Usage(id, action));
        }
      }
      foreach (var pair in catalog.ExclusivePairs)
      {
        if (pair == null || !Guid.TryParse(pair.First, out var first) || !Guid.TryParse(pair.Second, out var second) ||
            first == second || !contexts.Contains(first) || !contexts.Contains(second)) return false;
        exclusions.Add(new ContextPair(first, second));
      }
      foreach (var pair in catalog.OwnedSharingPairs)
      {
        if (pair == null) return false;
        var first = Resolve(pair.Owner);
        var second = Resolve(pair.Gated);
        if (first == null || second == null || ReferenceEquals(first, second)) return false;
        sharing.Add(new ActionPair(first, second));
      }
      return true;
    }

    private InputAction Resolve(InputActionReference reference)
      => reference != null && reference.action != null ? source.ResolveRuntimeAction(reference.action) : null;

    private static bool ContainsPair(List<ContextPair> pairs, Guid first, Guid second)
    {
      foreach (var pair in pairs)
        if ((pair.First == first && pair.Second == second) || (pair.First == second && pair.Second == first)) return true;
      return false;
    }

    private readonly struct Usage
    {
      internal Usage(Guid context, InputAction action) { Context = context; Action = action; }
      internal Guid Context { get; }
      internal InputAction Action { get; }
    }

    private readonly struct ContextPair
    {
      internal ContextPair(Guid first, Guid second) { First = first; Second = second; }
      internal Guid First { get; }
      internal Guid Second { get; }
    }

    private readonly struct ActionPair
    {
      internal ActionPair(InputAction first, InputAction second) { First = first; Second = second; }
      internal InputAction First { get; }
      internal InputAction Second { get; }
    }
  }
}
