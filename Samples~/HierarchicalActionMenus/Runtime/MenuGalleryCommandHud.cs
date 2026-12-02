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

    public RectTransform ConfirmationControl { get; private set; }

    private readonly List<IDisposable> bindings = new();
    private readonly List<(Button Button, UnityAction Listener)> listeners = new();
    private GameObject suppressedHoldRow, suppressedSubmitRow, suppressedBackRow;
    private LayoutElement[] columns = Array.Empty<LayoutElement>();
    private float[] naturalWidths = Array.Empty<float>();
    private IContextMenuHostService menu;
    private UserUiScaleCanvas scaleCanvas;
    private Vector2 normalPosition;
    private bool radialLayout;
    private long generation;

    public void Bind(IInputPromptService prompts, InputActionAsset actions, Action back,
      IContextMenuHostService menu = null, Typeset glyphTypeset = null, Action hold = null, Action confirm = null)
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

      var pointerClick = actions.FindAction("UI/Click");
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
            string glyph = row.ActionPath == "Menu/Submit" || row.ActionPath == "Menu/Back"
              ? MenuPresentationContext.ResolvePrimaryGlyph(prompts, action,
                row.ActionPath == "Menu/Submit" ? pointerClick : null)
              : prompts.Resolve(action, InputPromptStyle.Glyph) ?? string.Empty;
            if (row.GlyphTarget.text != glyph) row.GlyphTarget.text = glyph;
            naturalWidths[index] = MeasureGlyph(row.GlyphTarget);
            UpdateColumns();
            return glyph;
          });
          if (current != generation) { binding.Dispose(); return; }
          bindings.Add(binding);
          if (row.ActionPath == "Menu/Submit" && row.Button != null)
            ConfirmationControl = (RectTransform)row.Button.transform;
          Action activate = row.ActionPath switch
          {
            "Shared/HoldWheel" => hold,
            "Menu/Submit" => confirm,
            "Menu/Back" => back,
            _ => null
          };
          if (row.Button != null && activate != null)
          {
            UnityAction listener = () => { if (this != null && current == generation) activate(); };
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
          Canvas.preWillRenderCanvases += UpdateCommandHud;
          UpdateCommandHud();
        }
      }
      catch { Unbind(); throw; }
    }

    private void UpdateCommandHud()
    {
      if (this == null || menu == null) return;
      var currentPresenter = menu.Presenter;
      var presenter = currentPresenter as MenuPresenterBase;
      bool open = menu.IsOpen && currentPresenter != null;
      var radial = presenter as RadialMenuPresenter;
      bool radialActive = open && radial != null && radial.isActiveAndEnabled && radial.UsesRadialPromptLayout;
      float height = radialActive ? radial.CornerActionHudHeight : 0;
      const float gap = 8;
      SetRadialPromptLayout(radialActive, height > 0 ? height + gap : 0);
      SetRowSuppressed(ref suppressedHoldRow, "Shared/HoldWheel", open);
      SetRowSuppressed(ref suppressedSubmitRow, "Menu/Submit", !open);
      SetRowSuppressed(ref suppressedBackRow, "Menu/Back", !open || (presenter != null && presenter.IsBackControlVisible));
    }

    public void SetRadialPromptLayout(bool active, float reservedBottom)
    {
      if (!(transform is RectTransform frame)) return;
      if (radialLayout != active)
      {
        radialLayout = active;
        if (active) normalPosition = frame.anchoredPosition;
        else frame.anchoredPosition = normalPosition;
      }
      if (!active) return;
      Vector2 position = normalPosition + Vector2.up * Mathf.Max(0, reservedBottom);
      if (frame.anchoredPosition != position) frame.anchoredPosition = position;
    }

    private void SetRowSuppressed(ref GameObject suppressed, string actionPath, bool hide)
    {
      if (!hide)
      {
        var restore = suppressed;
        suppressed = null;
        if (restore != null) restore.SetActive(true);
        return;
      }
      if (suppressed != null) return;
      foreach (var row in Rows ?? Array.Empty<MenuGalleryHudRow>())
      {
        if (row == null || row.ActionPath != actionPath || row.LabelTarget == null) continue;
        var rowRoot = row.LabelTarget.transform.parent;
        if (rowRoot == null || rowRoot.parent != transform || !rowRoot.gameObject.activeSelf) continue;
        suppressed = rowRoot.gameObject;
        suppressed.SetActive(false);
        return;
      }
    }

    private static float MeasureGlyph(TMP_Text target)
    {
      if (string.IsNullOrEmpty(target.text) || target.font == null) return 0;
      return Mathf.Ceil(Mathf.Max(28, target.preferredWidth));
    }

    private void RefreshColumnWidths()
    {
      for (int i = 0; i < naturalWidths.Length; i++)
        naturalWidths[i] = MeasureGlyph(Rows[i].GlyphTarget);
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
      Canvas.preWillRenderCanvases -= UpdateCommandHud;
      menu = null;
      ConfirmationControl = null;
      SetRadialPromptLayout(false, 0);
      SetRowSuppressed(ref suppressedHoldRow, "Shared/HoldWheel", false);
      SetRowSuppressed(ref suppressedSubmitRow, "Menu/Submit", false);
      SetRowSuppressed(ref suppressedBackRow, "Menu/Back", false);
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
