using System;
using System.Collections.Generic;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Presentation
{
  /// <summary>Passive wheel names, positioned above the ring with an underline below the active name.</summary>
  internal sealed class RadialWheelStrip : IDisposable
  {
    private sealed class NameLabel
    {
      public TMP_Text Text;
      public float PreferredWidth;
    }

    private readonly RectTransform parent;
    private readonly MenuWidgetThemeBindings typography = new MenuWidgetThemeBindings();
    private readonly List<NameLabel> labels = new List<NameLabel>();
    private RectTransform root;
    private Image activeMarker;

    public RadialWheelStrip(RectTransform parent) => this.parent = parent;

    public Rect? Bind(MenuSession session, MenuPresentationContext context, MenuThemeContext theme,
      float extent, float spacing)
    {
      if (!session.CanCycleWheels || extent <= 0)
      {
        if (root != null) root.gameObject.SetActive(false);
        return null;
      }

      var wheels = session.Wheels;
      var active = session.ActiveWheel;
      EnsureLabels(wheels.Count);

      float maxWidth = extent * 2;
      float gap = Mathf.Clamp(spacing, 0, maxWidth / (wheels.Count * 4));
      float labelBudget = maxWidth - gap * (wheels.Count - 1);
      float measuredWidth = 0;
      float labelHeight = 1;
      for (int i = 0; i < wheels.Count; i++)
      {
        var wheel = wheels[i];
        var label = labels[i];
        var state = ReferenceEquals(wheel, active) ? MenuThemeState.Selected : MenuThemeState.Normal;
        string name = context.Resolve(wheel.Label);
        label.Text.text = string.IsNullOrWhiteSpace(name) ? wheel.Id : name;
        typography.ApplyTypography(label.Text, theme.GetTypeset(state: state));
        label.Text.color = theme.GetColor(MenuVisualRole.Label, state);
        var preferred = label.Text.GetPreferredValues(label.Text.text, Mathf.Infinity, Mathf.Infinity);
        label.PreferredWidth = Mathf.Max(1, preferred.x);
        measuredWidth += label.PreferredWidth;
        labelHeight = Mathf.Max(labelHeight, preferred.y);
      }

      // When names exceed the available span, cap each label and let TMP ellipsize inside it.
      float widthCap = measuredWidth > labelBudget ? labelBudget / wheels.Count : labelBudget;
      float stripWidth = gap * (wheels.Count - 1);
      for (int i = 0; i < wheels.Count; i++)
        stripWidth += Mathf.Min(labels[i].PreferredWidth, widthCap);

      float markerHeight = Mathf.Clamp(labelHeight * .08f, 2f, 4f);
      float markerSpacing = Mathf.Min(4f, Mathf.Max(0, spacing) * .5f);
      float stripHeight = labelHeight + markerSpacing + markerHeight;
      float bottom = extent + Mathf.Max(0, spacing);
      MenuWidgetFactory.Place(root, new Vector2(0, bottom + stripHeight * .5f),
        new Vector2(stripWidth, stripHeight));

      float left = -stripWidth * .5f;
      for (int i = 0; i < wheels.Count; i++)
      {
        var label = labels[i];
        float width = Mathf.Min(label.PreferredWidth, widthCap);
        float x = left + width * .5f;
        MenuWidgetFactory.Place(label.Text.rectTransform, new Vector2(x, (markerHeight + markerSpacing) * .5f),
          new Vector2(width, labelHeight));
        if (ReferenceEquals(wheels[i], active))
        {
          MenuWidgetFactory.Place(activeMarker.rectTransform, new Vector2(x, (markerHeight - stripHeight) * .5f),
            new Vector2(width, markerHeight));
          activeMarker.color = theme.GetColor(MenuVisualRole.Selected, MenuThemeState.Selected);
        }
        left += width + gap;
      }
      root.gameObject.SetActive(true);
      return new Rect(-stripWidth * .5f, bottom + markerSpacing + markerHeight, stripWidth, labelHeight);
    }

    private void EnsureLabels(int count)
    {
      if (root == null)
      {
        root = MenuWidgetFactory.Rect("Wheel names", parent);
        activeMarker = MenuWidgetFactory.Rect("Active wheel marker", root).gameObject.AddComponent<Image>();
        activeMarker.raycastTarget = false;
      }
      while (labels.Count < count)
        labels.Add(new NameLabel { Text = MenuWidgetFactory.Text("Wheel name", root) });
      for (int i = 0; i < labels.Count; i++)
        labels[i].Text.gameObject.SetActive(i < count);
    }

    public void Dispose()
    {
      var oldRoot = root;
      root = null;
      activeMarker = null;
      labels.Clear();
      try { typography.Restore(); }
      finally
      {
        if (oldRoot != null)
        {
          oldRoot.gameObject.SetActive(false);
          if (Application.isPlaying) Object.Destroy(oldRoot.gameObject);
          else Object.DestroyImmediate(oldRoot.gameObject);
        }
      }
    }
  }
}
