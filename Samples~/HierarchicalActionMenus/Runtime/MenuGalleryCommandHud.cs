using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Presentation;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.UI.Scaling;
using MToolKit.Theme.Typeset;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MToolKit.ContextMenus.Samples
{
  [Serializable]
  public sealed class MenuGalleryHudRow
  {
    [field: SerializeField] public string Label { get; set; }
    [field: SerializeField] public string ActionPath { get; set; }
    [field: SerializeField] public TMP_Text LabelTarget { get; set; }
    [field: SerializeField] public TMP_Text GlyphTarget { get; set; }
    [field: SerializeField] public Button Button { get; set; }
  }

  /// <summary>Sample-only command HUD bound to the gallery's chosen prompt service and actual runtime actions.</summary>
  public sealed class MenuGalleryCommandHud : MonoBehaviour
  {
    [field: SerializeField] public MenuGalleryHudRow[] Rows { get; set; } = Array.Empty<MenuGalleryHudRow>();

    private readonly List<IDisposable> bindings = new();
    private readonly List<(Button Button, UnityAction Listener)> listeners = new();
    private readonly List<GameObject> suppressedRows = new();
    private LayoutElement[] columns = Array.Empty<LayoutElement>();
    private float[] naturalWidths = Array.Empty<float>();
    private IContextMenuHostService menu;
    private UserUiScaleCanvas scaleCanvas;
    private Vector2 normalPosition;
    private bool radialLayout;
    private long generation;

    public void Bind(IInputPromptService prompts, InputActionAsset actions, Action back,
      IContextMenuHostService menu = null, Typeset glyphTypeset = null)
    {
      if (prompts == null) throw new ArgumentNullException(nameof(prompts));
      if (actions == null) throw new ArgumentNullException(nameof(actions));
      Unbind();
      var rows = Rows ?? Array.Empty<MenuGalleryHudRow>();
      var resolved = new InputAction[rows.Length];
      var unique = new HashSet<string>(StringComparer.Ordinal);
      for (int i = 0; i < rows.Length; i++)
      {
        var row = rows[i];
        if (row == null || string.IsNullOrEmpty(row.ActionPath) || !unique.Add(row.ActionPath)
          || row.LabelTarget == null || row.GlyphTarget == null)
          throw new InvalidOperationException("Each gallery command row requires a unique action path and independent label/glyph targets.");
        resolved[i] = actions.FindAction(row.ActionPath, throwIfNotFound: true);
      }

      long current = ++generation;
      columns = new LayoutElement[rows.Length];
      naturalWidths = new float[rows.Length];
      try
      {
        for (int i = 0; i < rows.Length; i++)
        {
          int index = i;
          var row = rows[i]; var action = resolved[i];
          row.LabelTarget.text = row.Label ?? string.Empty;
          if (glyphTypeset != null)
          {
            var preset = row.GlyphTarget.GetComponent<TypesetPreset>()
              ?? row.GlyphTarget.gameObject.AddComponent<TypesetPreset>();
            preset.ConfigureTarget(row.GlyphTarget);
            preset.SetBinding(glyphTypeset, true);
          }
          columns[i] = row.GlyphTarget.GetComponent<LayoutElement>() ?? row.GlyphTarget.gameObject.AddComponent<LayoutElement>();
          naturalWidths[i] = 28;
          var binding = prompts.Bind(row.GlyphTarget, () =>
          {
            if (this == null || current != generation) return string.Empty;
            string glyph = prompts.Resolve(action, InputPromptStyle.Glyph) ?? string.Empty;
            naturalWidths[index] = MeasureGlyph(row.GlyphTarget, glyph);
            UpdateColumns();
            return glyph;
          });
          if (current != generation) { binding.Dispose(); return; }
          bindings.Add(binding);
          if (row.ActionPath == "Menu/Back" && row.Button != null && back != null)
          {
            UnityAction listener = () => { if (this != null && current == generation) back(); };
            row.Button.onClick.AddListener(listener);
            listeners.Add((row.Button, listener));
          }
        }
        this.menu = menu;
        scaleCanvas = GetComponentInParent<UserUiScaleCanvas>();
        if (scaleCanvas != null) scaleCanvas.ConstraintChanged += RefreshColumnWidths;
        if (menu != null)
        {
          // Use the installed presenter because the host can swap to an accessible
          // fallback after a canvas resize.
          Canvas.preWillRenderCanvases += UpdateRadialPromptLayout;
          UpdateRadialPromptLayout();
        }
      }
      catch { Unbind(); throw; }
    }

    private void UpdateRadialPromptLayout()
    {
      if (this == null) return;
      var radial = menu?.Presenter as RadialMenuPresenter;
      bool active = radial != null && radial.isActiveAndEnabled && radial.UsesRadialPromptLayout;
      float height = active ? radial.CornerActionHudHeight : 0;
      const float gap = 8;
      SetRadialPromptLayout(active, height > 0 ? height + gap : 0);
    }

    public void SetRadialPromptLayout(bool active, float reservedBottom)
    {
      if (!(transform is RectTransform frame)) return;
      if (radialLayout != active)
      {
        radialLayout = active;
        if (active)
        {
          normalPosition = frame.anchoredPosition;
          foreach (var row in Rows ?? Array.Empty<MenuGalleryHudRow>())
          {
            if (row == null || row.ActionPath != "Menu/Submit") continue;
            var rowRoot = row.LabelTarget != null ? row.LabelTarget.transform.parent : null;
            if (rowRoot == null || rowRoot.parent != frame || !rowRoot.gameObject.activeSelf) continue;
            suppressedRows.Add(rowRoot.gameObject);
            rowRoot.gameObject.SetActive(false);
          }
        }
        else
        {
          frame.anchoredPosition = normalPosition;
          foreach (var row in suppressedRows)
            if (row != null) row.SetActive(true);
          suppressedRows.Clear();
        }
      }
      if (!active) return;
      Vector2 position = normalPosition + Vector2.up * Mathf.Max(0, reservedBottom);
      if (frame.anchoredPosition != position) frame.anchoredPosition = position;
    }

    private static float MeasureGlyph(TMP_Text target, string glyph)
    {
      if (string.IsNullOrEmpty(glyph) || target.font == null) return 0;
      return Mathf.Ceil(Mathf.Max(28, target.GetPreferredValues(glyph, Mathf.Infinity, Mathf.Infinity).x));
    }

    private void RefreshColumnWidths()
    {
      for (int i = 0; i < naturalWidths.Length; i++)
        naturalWidths[i] = MeasureGlyph(Rows[i].GlyphTarget, Rows[i].GlyphTarget.text);
      UpdateColumns();
    }

    private void UpdateColumns()
    {
      float width = 0;
      for (int i = 0; i < naturalWidths.Length; i++) width = Mathf.Max(width, naturalWidths[i]);
      for (int i = 0; i < columns.Length; i++)
      {
        var column = columns[i]; if (column == null) continue;
        column.minWidth = column.preferredWidth = width;
        column.flexibleWidth = 0;
      }
    }

    public void Unbind()
    {
      generation++;
      if (scaleCanvas != null) scaleCanvas.ConstraintChanged -= RefreshColumnWidths;
      scaleCanvas = null;
      Canvas.preWillRenderCanvases -= UpdateRadialPromptLayout;
      menu = null;
      SetRadialPromptLayout(false, 0);
      var oldBindings = bindings.ToArray(); bindings.Clear();
      var oldListeners = listeners.ToArray(); listeners.Clear();
      columns = Array.Empty<LayoutElement>(); naturalWidths = Array.Empty<float>();
      foreach (var listener in oldListeners)
        if (listener.Button != null) listener.Button.onClick.RemoveListener(listener.Listener);
      Exception failure = null;
      foreach (var binding in oldBindings)
        try { binding.Dispose(); } catch (Exception error) { failure ??= error; }
      if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private void OnDestroy() => Unbind();
  }
}
