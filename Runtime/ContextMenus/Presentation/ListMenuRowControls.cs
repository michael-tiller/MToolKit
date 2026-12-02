using System;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Widgets;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Presentation
{
  /// <summary>Native sibling controls leave the main row prefab and its primary button independent.</summary>
  internal sealed class ListMenuRowControls : IDisposable
  {
    private readonly RectTransform root;
    private readonly Button disclosure;
    private readonly MenuDisclosureGraphic triangle;
    private readonly MenuActionWidget previous;
    private readonly MenuActionWidget next;
    private Action disclose;
    private float previousWidth, nextWidth;

    public ListMenuRowControls(RectTransform parent)
    {
      root = MenuWidgetFactory.Rect("List row controls", parent);
      disclosure = CreateButton("Disclosure", root);
      disclosure.onClick.AddListener(() => disclose?.Invoke());
      var glyph = MenuWidgetFactory.Rect("Triangle", disclosure.transform);
      MenuWidgetFactory.Place(glyph, Vector2.zero, new Vector2(12, 12));
      glyph.gameObject.AddComponent<CanvasRenderer>();
      triangle = glyph.gameObject.AddComponent<MenuDisclosureGraphic>();
      triangle.raycastTarget = false;
      previous = CreateStep("Previous", root);
      next = CreateStep("Next", root);
      root.gameObject.SetActive(false);
    }

    public float Leading { get; private set; }
    public float Trailing => previousWidth + nextWidth;

    public void Bind(MenuWidgetState row, Action expand, bool expanded, bool canExpand,
      MenuWidgetState previousState, MenuWidgetState nextState, float availableWidth, float target)
    {
      disclose = availableWidth >= target * 2 ? expand : null;
      Leading = disclose != null ? target : 0;
      disclosure.gameObject.SetActive(disclose != null);
      if (disclose != null)
      {
        disclosure.name = "Disclosure " + row.Action.Id;
        disclosure.interactable = canExpand;
        triangle.Configure(expanded, row.Theme.GetColor(MenuVisualRole.Label,
          canExpand ? row.ThemeState : MenuThemeState.Disabled));
      }

      previousWidth = BindStep(previous, previousState, row.Action.Id, target);
      nextWidth = BindStep(next, nextState, row.Action.Id, target);
      if (Leading + Trailing + target > availableWidth)
      {
        ClearStep(previous);
        ClearStep(next);
        previousWidth = nextWidth = 0;
      }
      root.gameObject.SetActive(Leading > 0 || Trailing > 0);
    }

    public void Place(RectTransform parent, Vector2 position, Vector2 size)
    {
      if (!root.gameObject.activeSelf) return;
      if (root.parent != parent) root.SetParent(parent, false);
      MenuWidgetFactory.Place(root, position, size);
      float half = size.x * .5f;
      if (Leading > 0) PlaceControl(disclosure.transform, -half + Leading * .5f, Leading, size.y);
      if (previousWidth > 0) PlaceControl(previous.transform, half - nextWidth - previousWidth * .5f,
        previousWidth, size.y);
      if (nextWidth > 0) PlaceControl(next.transform, half - nextWidth * .5f, nextWidth, size.y);
    }

    public bool OwnsControl(GameObject control)
      => root != null && root.gameObject.activeInHierarchy && control.transform.IsChildOf(root);

    public void Hide()
    {
      if (!root.gameObject.activeSelf) return;
      disclose = null;
      Leading = previousWidth = nextWidth = 0;
      ClearStep(previous);
      ClearStep(next);
      root.gameObject.SetActive(false);
    }

    public void Dispose()
    {
      if (root == null) return;
      try { Hide(); }
      finally
      {
        if (Application.isPlaying) Object.Destroy(root.gameObject); else Object.DestroyImmediate(root.gameObject);
      }
    }

    private static void PlaceControl(Transform control, float x, float width, float height)
      => MenuWidgetFactory.Place((RectTransform)control, new Vector2(x, 0), new Vector2(width, height));

    private static Button CreateButton(string name, Transform parent)
    {
      var rect = MenuWidgetFactory.Rect(name, parent);
      var surface = rect.gameObject.AddComponent<Image>();
      surface.color = Color.clear;
      var button = rect.gameObject.AddComponent<Button>();
      button.targetGraphic = surface;
      button.transition = Selectable.Transition.None;
      var navigation = button.navigation;
      navigation.mode = Navigation.Mode.None;
      button.navigation = navigation;
      return button;
    }

    private static MenuActionWidget CreateStep(string name, Transform parent)
    {
      var button = CreateButton(name, parent);
      var glyph = MenuWidgetFactory.Text("Binding hint", button.transform);
      glyph.rectTransform.anchorMin = Vector2.zero;
      glyph.rectTransform.anchorMax = Vector2.one;
      glyph.rectTransform.offsetMin = new Vector2(4, 0);
      glyph.rectTransform.offsetMax = new Vector2(-4, 0);
      var widget = button.gameObject.AddComponent<MenuActionWidget>();
      widget.Button = button;
      widget.BindingHint = glyph;
      return widget;
    }

    private static float BindStep(MenuActionWidget widget, MenuWidgetState state, MenuActionId owner, float target)
    {
      if (state == null || string.IsNullOrEmpty(state.BindingHint))
      {
        ClearStep(widget);
        return 0;
      }
      widget.name = state.Label + " " + owner;
      widget.gameObject.SetActive(true);
      widget.Bind(state);
      return Mathf.Max(target, Mathf.Ceil(widget.BindingHint.GetPreferredValues().x) + 8);
    }

    private static void ClearStep(MenuActionWidget widget)
    {
      if (!widget.gameObject.activeSelf) return;
      widget.Unbind();
      widget.gameObject.SetActive(false);
    }
  }

  internal sealed class MenuDisclosureGraphic : MaskableGraphic
  {
    private bool expanded;

    public void Configure(bool open, Color tint)
    {
      color = tint;
      if (expanded == open) return;
      expanded = open;
      SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
      helper.Clear();
      var bounds = GetPixelAdjustedRect();
      Vector2 center = bounds.center;
      Vector2 halfSize = bounds.size * .5f;
      if (expanded)
      {
        helper.AddVert(new Vector2(center.x, bounds.yMin), color, Vector2.zero);
        helper.AddVert(new Vector2(bounds.xMin, center.y + halfSize.y), color, Vector2.zero);
        helper.AddVert(new Vector2(bounds.xMax, center.y + halfSize.y), color, Vector2.zero);
      }
      else
      {
        helper.AddVert(new Vector2(bounds.xMin, center.y - halfSize.y), color, Vector2.zero);
        helper.AddVert(new Vector2(bounds.xMin, center.y + halfSize.y), color, Vector2.zero);
        helper.AddVert(new Vector2(bounds.xMax, center.y), color, Vector2.zero);
      }
      helper.AddTriangle(0, 1, 2);
    }
  }
}
