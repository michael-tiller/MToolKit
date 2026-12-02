using System;
using System.Collections.Generic;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Geometry;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.Input.Prompts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Presentation
{
  /// <summary>Selected-sector glyphs and a separate viewport-space command rail.</summary>
  internal sealed class RadialActionPrompts : IDisposable
  {
    private const float Margin = 24;
    private readonly RectTransform wheel;
    private readonly RectTransform viewport;
    private readonly List<MenuActionWidget> rows = new();
    private readonly WedgeHint left = new();
    private readonly WedgeHint right = new();
    private RectTransform rail;
    private RectTransform content;
    private ScrollRect scroll;
    private MenuAction priorSelection;

    public RadialActionPrompts(RectTransform wheel, RectTransform viewport)
    {
      this.wheel = wheel;
      this.viewport = viewport;
    }

    public float RailHeight => rail != null && rail.gameObject.activeSelf ? rail.rect.height : 0;

    public bool Owns(GameObject control)
      => rail != null && control != null && control.transform.IsChildOf(rail);

    public void Bind(MenuAction selected, RadialSegmentGeometry? sector, MenuProfile profile,
      MenuThemeContext theme, Func<MenuAction, int, MenuWidgetState> auxiliaryState, IMenuOptionList optionList,
      bool hasCenterChoiceSteps)
    {
      bool IsOptionStep(int index) => optionList != null &&
        (index == optionList.PreviousSecondaryIndex || index == optionList.NextSecondaryIndex);
      int leftIndex = IsOptionStep(profile.RadialLeftAuxiliaryIndex) ? -1 : profile.RadialLeftAuxiliaryIndex;
      int rightIndex = IsOptionStep(profile.RadialRightAuxiliaryIndex) ? -1 : profile.RadialRightAuxiliaryIndex;
      bool drawWedgeHints = selected != null && sector.HasValue && !hasCenterChoiceSteps;
      var leftState = drawWedgeHints ? auxiliaryState(selected, leftIndex) : null;
      var rightState = drawWedgeHints && rightIndex != leftIndex ? auxiliaryState(selected, rightIndex) : null;
      bool hasLeft = left.Bind(wheel, "Left", sector, leftState, -1, profile.WidgetSize.x, theme);
      bool hasRight = right.Bind(wheel, "Right", sector, rightState, 1, profile.WidgetSize.x, theme);
      if (hasLeft != hasRight && !string.IsNullOrEmpty(leftState?.BindingHint)
        && !string.IsNullOrEmpty(rightState?.BindingHint))
      {
        left.Hide();
        right.Hide();
        hasLeft = hasRight = false;
      }

      int row = 0;
      if (selected != null)
      {
        for (int index = 0; index < selected.SecondaryActions.Count; index++)
        {
          if (IsOptionStep(index) || (index == leftIndex && (hasLeft || hasCenterChoiceSteps)) ||
              (index == rightIndex && (hasRight || hasCenterChoiceSteps))) continue;
          var state = index == leftIndex && sector.HasValue ? leftState
            : index == rightIndex && sector.HasValue && rightIndex != leftIndex ? rightState
            : auxiliaryState(selected, index);
          if (state == null) continue;
          var widget = row < rows.Count ? rows[row] : AddRow();
          widget.Bind(new MenuWidgetState(state.Action, state.Availability, label: state.Label,
            activate: state.Activate, theme: state.Theme, bindingHint: state.BindingHint,
            promptService: state.PromptService, bindingAction: state.BindingAction));
          widget.gameObject.SetActive(true);
          row++;
        }
      }
      for (int index = row; index < rows.Count; index++)
      {
        var widget = rows[index];
        if (!widget.gameObject.activeSelf) continue;
        widget.Unbind();
        widget.gameObject.SetActive(false);
      }
      if (rail == null) return;
      rail.gameObject.SetActive(row > 0);
      if (row == 0) return;

      float gap = Mathf.Max(2, theme.GetSpacing()?.Gap ?? 6);
      float width = Mathf.Min(Mathf.Max(1, viewport.rect.width - 2 * Margin),
        Mathf.Clamp(viewport.rect.width * .28f, 200, 320));
      float height = Mathf.Max(44, profile.MinimumTargetSize);
      float contentHeight = row * height + (row - 1) * gap;
      float available = Mathf.Max(1, viewport.rect.height - 2 * Margin);
      float railHeight = Mathf.Min(contentHeight, available);
      rail.sizeDelta = new Vector2(width, railHeight);
      content.sizeDelta = new Vector2(width, contentHeight);
      scroll.vertical = contentHeight > railHeight;
      if (!scroll.vertical || !ReferenceEquals(priorSelection, selected))
        content.anchoredPosition = Vector2.zero;
      priorSelection = selected;

      float glyphWidth = Mathf.Min(36, width * .45f);
      for (int index = 0; index < row; index++)
        glyphWidth = Mathf.Min(width * .45f,
          Mathf.Max(glyphWidth, Mathf.Ceil(rows[index].BindingHint.GetPreferredValues().x)));
      for (int index = 0; index < row; index++)
      {
        var widget = rows[index];
        var rect = (RectTransform)widget.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = Vector2.down * (index * (height + gap));
        rect.sizeDelta = new Vector2(width, height);
        widget.Label.rectTransform.offsetMax = new Vector2(-glyphWidth - 22, 0);
        widget.BindingHint.rectTransform.sizeDelta = new Vector2(glyphWidth, height);
        widget.BindingHint.rectTransform.anchoredPosition = new Vector2(-10 - glyphWidth * .5f, 0);
      }
    }

    private MenuActionWidget AddRow()
    {
      if (rail == null)
      {
        rail = MenuWidgetFactory.Rect("Radial additional actions", viewport);
        rail.anchorMin = rail.anchorMax = rail.pivot = new Vector2(1, 0);
        rail.anchoredPosition = new Vector2(-Margin, Margin);
        rail.gameObject.AddComponent<RectMask2D>();
        content = MenuWidgetFactory.Rect("Action rows", rail);
        content.anchorMin = content.anchorMax = content.pivot = Vector2.one;
        content.anchoredPosition = Vector2.zero;
        scroll = rail.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = rail;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
      }
      var rect = MenuWidgetFactory.Rect("Additional action", content);
      var background = rect.gameObject.AddComponent<Image>();
      var button = rect.gameObject.AddComponent<Button>();
      button.targetGraphic = background;
      button.transition = Selectable.Transition.None;
      var navigation = button.navigation;
      navigation.mode = Navigation.Mode.None;
      button.navigation = navigation;

      var label = MenuWidgetFactory.Text("Label", rect);
      label.alignment = TextAlignmentOptions.MidlineRight;
      label.rectTransform.anchorMin = Vector2.zero;
      label.rectTransform.anchorMax = Vector2.one;
      label.rectTransform.offsetMin = new Vector2(12, 0);
      var hint = MenuWidgetFactory.Text("Binding hint", rect);
      hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(1, .5f);

      var widget = rect.gameObject.AddComponent<MenuActionWidget>();
      widget.Background = background;
      widget.BackgroundRole = MenuVisualRole.Auxiliary;
      widget.BindingHint = hint;
      widget.Configure(label, null, null, null, button);
      rows.Add(widget);
      return widget;
    }

    public void Dispose()
    {
      left.Dispose();
      right.Dispose();
      foreach (var row in rows)
        if (row != null) row.Unbind();
      rows.Clear();
      Destroy(rail);
      rail = null;
    }

    private static void Destroy(Component component)
    {
      if (component == null) return;
      component.gameObject.SetActive(false);
      if (Application.isPlaying) Object.Destroy(component.gameObject);
      else Object.DestroyImmediate(component.gameObject);
    }

    private sealed class WedgeHint : IDisposable
    {
      private readonly MenuWidgetThemeBindings styling = new();
      private TMP_Text text;
      private IDisposable binding;

      public bool Bind(RectTransform parent, string name, RadialSegmentGeometry? candidate,
        MenuWidgetState state, int side, float contentWidth, MenuThemeContext theme)
      {
        binding?.Dispose();
        binding = null;
        if (!candidate.HasValue || state == null || string.IsNullOrEmpty(state.BindingHint)) return Hide();
        var sector = candidate.Value;
        float halfSweep = Mathf.Abs(sector.SweepAngle) * .5f;
        float radius = sector.ContentAnchor.magnitude;
        float arcLength = halfSweep * Mathf.Deg2Rad * radius;
        float size = Mathf.Min(38, Mathf.Min(arcLength * .7f, (sector.OuterRadius - sector.InnerRadius) * .8f));
        if (size < 16) return Hide();
        text ??= MenuWidgetFactory.Text(name + " wedge hint", parent, 16);
        text.overflowMode = TextOverflowModes.Overflow;
        styling.ApplyTypography(text, theme.GetBindingHintTypeset(state.ThemeState));
        text.color = theme.GetColor(MenuVisualRole.Description, state.ThemeState);
        var extent = Vector2.Max(Vector2.one * size,
          text.GetPreferredValues(state.BindingHint, float.PositiveInfinity, float.PositiveInfinity));
        float offset = Mathf.Max(size, contentWidth * .5f + (extent.x - size) * .5f);
        var position = sector.ContentAnchor + Vector2.right * (side * offset);
        if (!Fits(sector, position, extent * .5f)) return Hide();
        MenuWidgetFactory.Place(text.rectTransform, position, extent);
        text.text = state.BindingHint;
        text.gameObject.SetActive(true);
        if (state.PromptService != null && state.BindingAction != null)
          binding = state.PromptService.Bind(text, () =>
            state.PromptService.Resolve(state.BindingAction, InputPromptStyle.Glyph));
        return true;
      }

      private static bool Fits(RadialSegmentGeometry sector, Vector2 center, Vector2 halfSize)
      {
        var reverse = new Vector2(halfSize.x, -halfSize.y);
        return sector.Contains(center - halfSize) && sector.Contains(center + halfSize)
          && sector.Contains(center - reverse) && sector.Contains(center + reverse);
      }

      public bool Hide()
      {
        binding?.Dispose();
        binding = null;
        if (text != null) text.gameObject.SetActive(false);
        return false;
      }

      public void Dispose()
      {
        binding?.Dispose();
        binding = null;
        styling.Restore();
        Destroy(text);
        text = null;
      }
    }
  }
}
