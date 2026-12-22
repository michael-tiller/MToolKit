using System;
using System.Collections.Generic;

namespace MToolKit.ContextMenus
{
  /// <summary>A named root action set within a wheel group.</summary>
  public sealed class MenuWheelSet
  {
    public MenuWheelSet(string id, MenuLabel label, IReadOnlyList<MenuAction> actions)
    {
      if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A wheel requires a stable identity.", nameof(id));
      if (actions == null) throw new ArgumentNullException(nameof(actions));
      if (actions.Count == 0) throw new ArgumentException("A wheel requires at least one action.", nameof(actions));
      Id = id;
      Label = label;
      Actions = MenuSession.SnapshotAndValidate(actions);
    }

    public string Id { get; }
    public MenuLabel Label { get; }
    public IReadOnlyList<MenuAction> Actions { get; }
  }

  /// <summary>The ordered roots that can share one menu session and input gesture.</summary>
  public sealed class MenuWheelGroup
  {
    public MenuWheelGroup(IReadOnlyList<MenuWheelSet> wheels, string initialWheelId = null)
      : this(wheels, initialWheelId, false) { }

    public MenuWheelGroup(IReadOnlyList<MenuWheelSet> wheels, string initialWheelId, bool forwardOnly)
    {
      if (wheels == null) throw new ArgumentNullException(nameof(wheels));
      if (wheels.Count == 0) throw new ArgumentException("A wheel group requires at least one wheel.", nameof(wheels));
      var snapshot = new MenuWheelSet[wheels.Count];
      var identities = new HashSet<string>(StringComparer.Ordinal);
      int initialIndex = initialWheelId == null ? 0 : -1;
      for (int i = 0; i < snapshot.Length; i++)
      {
        var wheel = wheels[i];
        if (wheel == null || !identities.Add(wheel.Id))
          throw new ArgumentException($"A wheel group must contain distinct, non-null wheels. Check index {i}.", nameof(wheels));
        snapshot[i] = wheel;
        if (string.Equals(wheel.Id, initialWheelId, StringComparison.Ordinal)) initialIndex = i;
      }
      if (initialIndex < 0)
        throw new ArgumentException($"No wheel has the initial identity '{initialWheelId}'.", nameof(initialWheelId));

      Wheels = Array.AsReadOnly(snapshot);
      InitialIndex = initialIndex;
      ForwardOnly = forwardOnly;
    }

    public IReadOnlyList<MenuWheelSet> Wheels { get; }
    public bool ForwardOnly { get; }
    internal int InitialIndex { get; }
  }
}
