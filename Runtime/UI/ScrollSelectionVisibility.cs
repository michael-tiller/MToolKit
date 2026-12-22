using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MToolKit.Runtime.UI
{
  /// <summary>Keeps native row selection in view when a vertical list scrolls.</summary>
  public sealed class ScrollSelectionVisibility : IDisposable
  {
    private const float EdgeTolerance = .01f;

    private readonly ScrollRect scroll;
    private readonly Func<IReadOnlyList<Selectable>> orderedRows;
    private readonly Func<bool> canSelect;
    private readonly Vector3[] corners = new Vector3[4];

    /// <param name="scroll">The scroll view that owns the rows.</param>
    /// <param name="orderedRows">The current selectable rows in their displayed vertical order.</param>
    /// <param name="canSelect">Whether this list's owner may change EventSystem selection.</param>
    public ScrollSelectionVisibility(ScrollRect scroll, Func<IReadOnlyList<Selectable>> orderedRows,
      Func<bool> canSelect)
    {
      if (scroll == null) throw new ArgumentNullException(nameof(scroll));
      this.scroll = scroll;
      this.orderedRows = orderedRows ?? throw new ArgumentNullException(nameof(orderedRows));
      this.canSelect = canSelect ?? throw new ArgumentNullException(nameof(canSelect));
      scroll.onValueChanged.AddListener(ClampSelection);
    }

    private void ClampSelection(Vector2 _)
    {
      var events = EventSystem.current;
      if (events == null || !events.isActiveAndEnabled || events.alreadySelecting ||
          scroll == null || !scroll.isActiveAndEnabled || !scroll.vertical || scroll.content == null)
        return;

      var selected = events.currentSelectedGameObject;
      if (selected == null || !selected.activeInHierarchy || selected.transform is not RectTransform current ||
          !current.IsChildOf(scroll.content) || !canSelect()) return;

      // ScrollRect reports layout and inertia changes before a newly selected row is revealed.
      selected.TryGetComponent(out ScrollIntoViewOnSelect selectedReveal);
      if (selectedReveal != null && selectedReveal.HasPendingReveal) return;

      var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
      if (viewport.rect.height <= 0f || !viewport.gameObject.activeInHierarchy ||
          IsFullyVisible(current, selectedReveal?.Related, viewport))
        return;

      var rows = orderedRows();
      if (rows == null) return;
      int selectedIndex = -1;
      for (int i = 0; i < rows.Count; i++)
      {
        if (rows[i] == null || rows[i].gameObject != selected) continue;
        selectedIndex = i;
        break;
      }
      if (selectedIndex < 0) return;

      Selectable nearest = null;
      int nearestDistance = int.MaxValue;
      for (int i = 0; i < rows.Count; i++)
      {
        int distance = Math.Abs(i - selectedIndex);
        var candidate = rows[i];
        if (distance >= nearestDistance || candidate == null || !candidate.IsActive() ||
            !candidate.IsInteractable() || candidate.navigation.mode == UnityEngine.UI.Navigation.Mode.None ||
            candidate.transform is not RectTransform row || !row.IsChildOf(scroll.content)) continue;
        candidate.TryGetComponent(out ScrollIntoViewOnSelect candidateReveal);
        if (!IsFullyVisible(row, candidateReveal?.Related, viewport)) continue;

        nearest = candidate;
        nearestDistance = distance;
      }

      if (nearest != null)
        ScrollIntoViewOnSelect.SelectWithoutReveal(events, nearest.gameObject);
    }

    private bool IsFullyVisible(RectTransform row, RectTransform related, RectTransform viewport)
    {
      var bounds = ScrollIntoViewOnSelect.GetBoundsToReveal(row, related, scroll, viewport, corners);
      return bounds.min.y >= viewport.rect.yMin - EdgeTolerance && bounds.max.y <= viewport.rect.yMax + EdgeTolerance;
    }

    public void Dispose()
    {
      if (scroll != null) scroll.onValueChanged.RemoveListener(ClampSelection);
    }
  }
}
