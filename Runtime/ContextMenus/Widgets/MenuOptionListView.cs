using System;
using System.Collections.Generic;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Widgets
{
  internal sealed class MenuOptionListView : IDisposable
  {
    private const float DefaultStepSize = 40;
    private const float IconSize = 24;
    private const float DetailHeight = 24;
    private readonly float stepSize;
    private readonly RectTransform root;
    private readonly RectTransform iconRow;
    private readonly LayoutElement layout;
    private readonly TMP_Text replacedText;
    private readonly TMP_Text title;
    private readonly TMP_Text detail;
    private readonly MenuActionWidget previous;
    private readonly MenuActionWidget next;
    private readonly MenuWidgetThemeBindings styling = new();
    private readonly List<Image> icons = new();
    private float oldMinimum, oldPreferred;
    private bool previousTextEnabled;

    public MenuOptionListView(RectTransform container, TMP_Text replacedText, float minimumTargetSize = 0)
    {
      stepSize = Mathf.Max(DefaultStepSize, minimumTargetSize);
      this.replacedText = replacedText;
      layout = container.GetComponent<LayoutElement>() ?? container.gameObject.AddComponent<LayoutElement>();
      root = MenuWidgetFactory.Rect("Option list", container);
      Stretch(root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
      var header = MenuWidgetFactory.Rect("Option header", root);
      Stretch(header, Vector2.up, Vector2.one, new Vector2(0, -stepSize), Vector2.zero);
      previous = Step("Previous option", header, 0, stepSize);
      next = Step("Next option", header, 1, stepSize);
      title = MenuWidgetFactory.Text("Selected option", header);
      Stretch(title.rectTransform, Vector2.zero, Vector2.one, new Vector2(stepSize, 0), new Vector2(-stepSize, 0));

      iconRow = MenuWidgetFactory.Rect("Option icons", root);
      Stretch(iconRow, Vector2.zero, Vector2.right, Vector2.zero, new Vector2(0, IconSize));
      detail = MenuWidgetFactory.Text("Option detail", root);
      Stretch(detail.rectTransform, Vector2.zero, Vector2.right, Vector2.zero, new Vector2(0, DetailHeight));
      var row = iconRow.gameObject.AddComponent<HorizontalLayoutGroup>();
      row.childAlignment = TextAnchor.MiddleCenter;
      row.childControlWidth = row.childControlHeight = true;
      row.childForceExpandWidth = row.childForceExpandHeight = false;
      row.spacing = 6;
      root.gameObject.SetActive(false);
    }

    public void Bind(IReadOnlyList<MenuOption> options, int selectedIndex, string label, string detailText,
      MenuWidgetState previousStep, MenuWidgetState nextStep, MenuThemeContext theme)
    {
      if (!root.gameObject.activeSelf)
      {
        oldMinimum = layout.minHeight;
        oldPreferred = layout.preferredHeight;
        if (replacedText != null)
        {
          previousTextEnabled = replacedText.enabled;
          replacedText.enabled = false;
        }
        root.gameObject.SetActive(true);
      }
      title.text = label;
      title.color = theme.GetColor(MenuVisualRole.Label);
      styling.ApplyTypography(title, theme.GetTypeset(true));
      bool showDetail = !string.IsNullOrWhiteSpace(detailText);
      float detailHeight = showDetail ? DetailHeight : 0;
      layout.minHeight = layout.preferredHeight = RequiredHeight(detailText, stepSize);
      iconRow.offsetMin = Vector2.up * detailHeight;
      iconRow.offsetMax = Vector2.up * (IconSize + detailHeight);
      detail.text = detailText;
      detail.color = theme.GetColor(MenuVisualRole.Description);
      styling.ApplyTypography(detail, theme.GetTypeset(true));
      detail.gameObject.SetActive(showDetail);
      float previousWidth = BindStep(previous, previousStep, "‹", stepSize);
      float nextWidth = BindStep(next, nextStep, "›", stepSize);
      title.rectTransform.offsetMin = new Vector2(previousWidth, 0);
      title.rectTransform.offsetMax = new Vector2(-nextWidth, 0);
      for (int i = 0; i < options.Count; i++)
      {
        var icon = i < icons.Count ? icons[i] : AddIcon();
        icon.gameObject.SetActive(true);
        icon.sprite = options[i].Icon;
        icon.enabled = icon.sprite != null;
        bool selected = i == selectedIndex;
        var tint = theme.GetColor(MenuVisualRole.Icon, selected ? MenuThemeState.Selected : MenuThemeState.Normal);
        if (!selected) tint.a *= .4f;
        icon.color = tint;
      }
      for (int i = options.Count; i < icons.Count; i++) icons[i].gameObject.SetActive(false);
    }

    public void Unbind()
    {
      if (root == null || !root.gameObject.activeSelf) return;
      previous.Unbind();
      next.Unbind();
      styling.Restore();
      layout.minHeight = oldMinimum;
      layout.preferredHeight = oldPreferred;
      if (replacedText != null) replacedText.enabled = previousTextEnabled;
      root.gameObject.SetActive(false);
    }

    public void Dispose()
    {
      Unbind();
      if (root == null) return;
      if (Application.isPlaying) Object.Destroy(root.gameObject); else Object.DestroyImmediate(root.gameObject);
    }

    private Image AddIcon()
    {
      var rect = MenuWidgetFactory.Rect("Option icon", iconRow);
      var image = rect.gameObject.AddComponent<Image>();
      image.preserveAspect = true;
      image.raycastTarget = false;
      var element = rect.gameObject.AddComponent<LayoutElement>();
      element.preferredWidth = element.preferredHeight = IconSize;
      icons.Add(image);
      return image;
    }

    internal static float RequiredHeight(string detailText, float minimumTargetSize)
      => Mathf.Max(DefaultStepSize, minimumTargetSize) + IconSize + 4 +
        (string.IsNullOrWhiteSpace(detailText) ? 0 : DetailHeight);

    internal static MenuActionWidget Step(string name, RectTransform header, int edge, float stepSize)
    {
      var rect = MenuWidgetFactory.Rect(name, header);
      rect.anchorMin = new Vector2(edge, 0);
      rect.anchorMax = new Vector2(edge, 1);
      rect.pivot = new Vector2(edge, .5f);
      rect.anchoredPosition = Vector2.zero;
      rect.sizeDelta = new Vector2(stepSize, 0);
      var background = rect.gameObject.AddComponent<Image>();
      background.color = Color.clear;
      var button = rect.gameObject.AddComponent<Button>();
      button.targetGraphic = background;
      button.transition = Selectable.Transition.None;
      var navigation = button.navigation;
      navigation.mode = Navigation.Mode.None;
      button.navigation = navigation;
      var binding = MenuWidgetFactory.Text("Binding hint", rect);
      Stretch(binding.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
      var widget = rect.gameObject.AddComponent<MenuActionWidget>();
      widget.Button = button;
      widget.BindingHint = binding;
      return widget;
    }

    internal static float BindStep(MenuActionWidget widget, MenuWidgetState state, string fallback, float minimumWidth = 0)
    {
      widget.Bind(state);
      widget.gameObject.SetActive(state != null);
      if (state == null) return 0;
      var hint = widget.BindingHint;
      if (string.IsNullOrEmpty(hint.text)) hint.text = fallback;
      float width = Mathf.Max(minimumWidth, Mathf.Ceil(hint.preferredWidth) + 8);
      ((RectTransform)widget.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
      return width;
    }

    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
    {
      rect.anchorMin = min;
      rect.anchorMax = max;
      rect.offsetMin = offsetMin;
      rect.offsetMax = offsetMax;
    }
  }
}
