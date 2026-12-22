using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MToolKit.Runtime.UI
{
  /// <summary>Makes native uGUI keyboard/controller selection visible in its scroll owners.</summary>
  [DisallowMultipleComponent]
  public sealed class ScrollIntoViewOnSelect : MonoBehaviour, ISelectHandler, IDeselectHandler
  {
    private bool pending;
    private bool suppressReveal;
    public RectTransform Related { get; set; }
    internal bool HasPendingReveal => pending;

    public static void Install(Transform root)
    {
      foreach (var control in root.GetComponentsInChildren<Selectable>(true))
        InstallControl(control.gameObject);
    }

    internal static void InstallControl(GameObject control)
    {
      if (control.GetComponent<ScrollIntoViewOnSelect>() == null)
        control.AddComponent<ScrollIntoViewOnSelect>();
    }

    public void OnSelect(BaseEventData eventData)
    {
      if (!isActiveAndEnabled || pending || suppressReveal) return;
      pending = true;
      Canvas.willRenderCanvases += Reveal;
    }

    public void OnDeselect(BaseEventData eventData) => Cancel();

    internal static void SelectWithoutReveal(EventSystem events, GameObject selection)
    {
      if (!selection.TryGetComponent(out ScrollIntoViewOnSelect reveal))
      {
        events.SetSelectedGameObject(selection);
        return;
      }

      reveal.Cancel();
      reveal.suppressReveal = true;
      try
      {
        events.SetSelectedGameObject(selection);
      }
      finally
      {
        reveal.suppressReveal = false;
      }
    }

    private void Reveal()
    {
      Cancel();
      if (this != null && isActiveAndEnabled) EnsureVisible(transform as RectTransform, Related);
    }

    public static void EnsureVisible(RectTransform selected) => EnsureVisible(selected, null);

    /// <summary>Reveal related reading feedback with its control when both fit; otherwise retain the control.</summary>
    public static void EnsureVisible(RectTransform selected, RectTransform related)
    {
      if (selected == null) return;
      var corners = new Vector3[4];
      foreach (var scroll in selected.GetComponentsInParent<ScrollRect>())
      {
        if (!scroll.isActiveAndEnabled || scroll.viewport == null || scroll.content == null ||
            !selected.IsChildOf(scroll.content)) continue;
        var viewport = scroll.viewport;
        var bounds = GetBoundsToReveal(selected, related, scroll, viewport, corners);
        var view = viewport.rect;
        Vector2 movement = Vector2.zero;
        if (scroll.horizontal)
          movement.x = bounds.size.x > view.width || bounds.min.x < view.xMin
            ? view.xMin - bounds.min.x : Mathf.Min(0, view.xMax - bounds.max.x);
        if (scroll.vertical)
          movement.y = bounds.size.y > view.height || bounds.max.y > view.yMax
            ? view.yMax - bounds.max.y : Mathf.Max(0, view.yMin - bounds.min.y);
        scroll.StopMovement();
        scroll.content.position += viewport.TransformVector(movement);
      }
    }

    internal static Bounds GetBoundsToReveal(RectTransform selected, RectTransform related, ScrollRect scroll,
      RectTransform viewport, Vector3[] corners)
    {
      // Descendant tooltip sources, templates and caret graphics can extend beyond the control.
      var bounds = GetBoundsInViewport(selected, viewport, corners);
      if (related == null || !related.IsChildOf(scroll.content)) return bounds;

      var combined = bounds;
      combined.Encapsulate(GetBoundsInViewport(related, viewport, corners));
      var view = viewport.rect;
      return (!scroll.vertical || combined.size.y <= view.height + .01f) &&
             (!scroll.horizontal || combined.size.x <= view.width + .01f) ? combined : bounds;
    }

    private static Bounds GetBoundsInViewport(RectTransform rectangle, RectTransform viewport, Vector3[] corners)
    {
      rectangle.GetWorldCorners(corners);
      var bounds = new Bounds(viewport.InverseTransformPoint(corners[0]), Vector3.zero);
      for (int i = 1; i < corners.Length; i++) bounds.Encapsulate(viewport.InverseTransformPoint(corners[i]));
      return bounds;
    }

    private void Cancel()
    {
      Canvas.willRenderCanvases -= Reveal;
      pending = false;
    }

    private void OnDisable() => Cancel();
  }
}
