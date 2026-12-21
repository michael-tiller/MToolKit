using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SelectableNavigation = UnityEngine.UI.Navigation;

namespace MToolKit.Runtime.Navigation
{
  /// <summary>
  /// Wires native selectable navigation for one ordered list. Horizontal links enter an
  /// adjacent list at its remembered row. The owning view can provide a replacement row
  /// after rebuilding its content.
  /// </summary>
  public sealed class ListSlotNavigation : IDisposable
  {
    private readonly List<(Selectable Control, ListSlotNavigationRow Relay, SelectableNavigation Original)> rows = new();
    private readonly Predicate<AxisEventData> moveGuard;
    private ListSlotNavigation left;
    private ListSlotNavigation right;
    private Selectable upExit;
    private Selectable remembered;
    private bool disposed;

    private event Action EntryChanged;

    /// <param name="moveGuard">Optional filter for Move events received by the rows.</param>
    public ListSlotNavigation(Predicate<AxisEventData> moveGuard = null)
    {
      this.moveGuard = moveGuard;
    }

    /// <summary>The remembered row when available, or the first eligible row.</summary>
    public Selectable SelectedRow
    {
      get
      {
        if (IsEligible(remembered)) return remembered;
        foreach (var row in rows)
          if (IsEligible(row.Control)) return row.Control;
        return null;
      }
    }

    /// <summary>Raised when the EventSystem selects a row in this list.</summary>
    public event Action<Selectable> RowSelected;

    /// <summary>Raised when native selection leaves a row.</summary>
    public event Action<Selectable> RowDeselected;

    /// <summary>
    /// Replaces the rows in display order. A preferred row identifies a restored selection.
    /// The first eligible row can move up to the optional exit.
    /// </summary>
    public void SetRows(IReadOnlyList<Selectable> controls, Selectable preferred = null, Selectable upExit = null)
    {
      ThrowIfDisposed();
      var replacement = new List<Selectable>(controls?.Count ?? 0);
      var objects = new HashSet<GameObject>();
      if (controls != null)
      {
        foreach (var control in controls)
        {
          if (control == null) continue;
          if (!objects.Add(control.gameObject))
            throw new ArgumentException("Each row must use its own selectable GameObject.", nameof(controls));
          if (control.TryGetComponent<ListSlotNavigationRow>(out var existing) &&
              existing.Owner != null && existing.Owner != this)
            throw new ArgumentException("A row can only belong to one list.", nameof(controls));
          replacement.Add(control);
        }
      }

      ReleaseRows();
      this.upExit = upExit;
      if (preferred != null && replacement.Contains(preferred))
        remembered = preferred;
      else if (!replacement.Contains(remembered))
        remembered = null;

      foreach (var control in replacement)
      {
        if (!control.TryGetComponent<ListSlotNavigationRow>(out var relay))
          relay = control.gameObject.AddComponent<ListSlotNavigationRow>();
        relay.Owner = this;
        relay.Control = control;
        rows.Add((control, relay, control.navigation));
      }
      Refresh();
    }

    /// <summary>Sets directional links. A neighboring list can link back separately.</summary>
    public void SetNeighbors(ListSlotNavigation left = null, ListSlotNavigation right = null)
    {
      ThrowIfDisposed();
      if (left == this || right == this)
        throw new ArgumentException("A list cannot be its own neighbor.");

      UnsubscribeNeighbors();
      this.left = left;
      this.right = right;
      if (left != null) left.EntryChanged += RebuildLinks;
      if (right != left && right != null) right.EntryChanged += RebuildLinks;
      RebuildLinks();
    }

    /// <summary>Recomputes links after changing a selectable's interactability.</summary>
    public void Refresh()
    {
      ThrowIfDisposed();
      RebuildLinks();
      EntryChanged?.Invoke();
    }

    private void RebuildLinks()
    {
      var selectLeft = left?.SelectedRow;
      var selectRight = right?.SelectedRow;
      var previous = IsEligible(upExit) ? upExit : null;
      for (int index = 0; index < rows.Count; index++)
      {
        var (control, relay, _) = rows[index];
        if (control == null) continue;
        var navigation = new SelectableNavigation { mode = SelectableNavigation.Mode.Explicit };
        if (IsEligible(control))
        {
          int next = index + 1;
          while (next < rows.Count && !IsEligible(rows[next].Control))
            next++;
          navigation.selectOnUp = previous;
          navigation.selectOnDown = next < rows.Count ? rows[next].Control : null;
          navigation.selectOnLeft = selectLeft;
          navigation.selectOnRight = selectRight;
          previous = control;
        }
        if (moveGuard == null)
          control.navigation = navigation;
        else
        {
          // The relay applies the same links after the filter approves the native Move.
          relay.GuardedLinks = navigation;
          control.navigation = new SelectableNavigation { mode = SelectableNavigation.Mode.Explicit };
        }
      }
    }

    internal void MoveGuarded(Selectable control, SelectableNavigation links, AxisEventData eventData)
    {
      if (moveGuard == null || eventData.used || !IsEligible(control)) return;
      var destination = eventData.moveDir switch
      {
        MoveDirection.Up => links.selectOnUp,
        MoveDirection.Down => links.selectOnDown,
        MoveDirection.Left => links.selectOnLeft,
        MoveDirection.Right => links.selectOnRight,
        _ => null
      };
      if (IsEligible(destination) && moveGuard(eventData))
        eventData.selectedObject = destination.gameObject;
    }

    internal void NotifySelected(Selectable control)
    {
      if (!IsEligible(control)) return;
      if (remembered != control)
      {
        remembered = control;
        EntryChanged?.Invoke();
      }
      RowSelected?.Invoke(control);
    }

    internal void NotifyDeselected(Selectable control) => RowDeselected?.Invoke(control);

    private void ReleaseRows()
    {
      foreach (var row in rows)
      {
        if (row.Relay != null)
        {
          row.Relay.Owner = null;
          row.Relay.Control = null;
          row.Relay.GuardedLinks = default;
        }
        if (row.Control != null) row.Control.navigation = row.Original;
      }
      rows.Clear();
    }

    private void UnsubscribeNeighbors()
    {
      if (left != null) left.EntryChanged -= RebuildLinks;
      if (right != left && right != null) right.EntryChanged -= RebuildLinks;
    }

    private static bool IsEligible(Selectable control)
      => control != null && control.IsActive() && control.IsInteractable();

    private void ThrowIfDisposed()
    {
      if (disposed) throw new ObjectDisposedException(nameof(ListSlotNavigation));
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      UnsubscribeNeighbors();
      left = null;
      right = null;
      remembered = null;
      upExit = null;
      ReleaseRows();
      EntryChanged?.Invoke();
      EntryChanged = null;
      RowSelected = null;
      RowDeselected = null;
    }
  }

  [DisallowMultipleComponent]
  internal sealed class ListSlotNavigationRow : MonoBehaviour, ISelectHandler, IDeselectHandler, IMoveHandler
  {
    internal ListSlotNavigation Owner { get; set; }
    internal Selectable Control { get; set; }
    internal SelectableNavigation GuardedLinks { get; set; }

    public void OnSelect(BaseEventData _) => Owner?.NotifySelected(Control);
    public void OnDeselect(BaseEventData _) => Owner?.NotifyDeselected(Control);
    public void OnMove(AxisEventData eventData) => Owner?.MoveGuarded(Control, GuardedLinks, eventData);
    private void OnEnable() => Owner?.Refresh();
    private void OnDisable() => Owner?.Refresh();
  }
}
