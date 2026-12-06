using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Contexts;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Interactions;
using UnityEngine.UI;

namespace MToolKit.Runtime.Input.Prompts
{
  public enum InputHoldGlyphShape { Automatic, Circle, Rectangle, HorizontalBar }

  /// <summary>A progress track behind a binding glyph for the currently resolved hold command.</summary>
  [AddComponentMenu("MToolKit/Input/Hold Glyph Progress")]
  [DisallowMultipleComponent]
  [RequireComponent(typeof(CanvasRenderer))]
  public sealed class InputHoldGlyphProgress : MaskableGraphic
  {
    private const int CircleSegments = 64;
    private static readonly InputBindingResolver nativeBindings = new();

    [SerializeField] private InputHoldGlyphShape shape;
    [SerializeField, Min(0.5f)] private float thickness = 3f;
    [SerializeField] private Color trackColor = new Color(1f, 1f, 1f, 0.28f);
    [Tooltip("Optional localized Hold label. The component controls its visibility.")]
    [SerializeField] private TMP_Text holdLabel;

    private IResolvedInputActionSet commands;
    private InputCommandId command;
    private IDisposable subscription;
    private InputAction nativeAction;
    private InputHoldGlyphShape nativeShape;
    private bool trackingNative;
    private bool showTrack;
    private InputHoldGlyphShape automaticShape = InputHoldGlyphShape.Rectangle;

    public InputHoldGlyphShape ResolvedShape => shape == InputHoldGlyphShape.Automatic ? automaticShape : shape;
    public float Progress { get; private set; }

    public void Configure(IResolvedInputActionSet actions, InputCommandId commandId)
    {
      Detach();
      nativeAction = null;
      commands = actions;
      command = commandId;
      if (isActiveAndEnabled) Attach();
    }

    /// <summary>Use the perimeter for the same effective binding displayed by a native prompt.</summary>
    public void ConfigureNative(InputAction action, InputPromptContext context)
    {
      var resolved = nativeBindings.Resolve(action, context);
      ConfigureNative(action, resolved.Controls.Count == 1
        ? ShapeFor(resolved.Controls[0]) : InputHoldGlyphShape.Rectangle);
    }

    /// <summary>Show progress from a live action's authored HoldInteraction without invoking the action.</summary>
    public void ConfigureNative(InputAction action, InputHoldGlyphShape presentationShape = InputHoldGlyphShape.Rectangle)
    {
      if (commands == null && ReferenceEquals(nativeAction, action))
      {
        if (nativeShape != presentationShape)
        {
          nativeShape = presentationShape;
          if (action != null && isActiveAndEnabled) Display(true, nativeShape, Progress);
        }
        return;
      }
      Detach();
      commands = null;
      nativeAction = action;
      nativeShape = presentationShape;
      if (isActiveAndEnabled) Attach();
    }

    protected override void OnEnable()
    {
      base.OnEnable();
      raycastTarget = false;
      Attach();
    }

    protected override void OnDisable()
    {
      Detach();
      Display(false, InputHoldGlyphShape.Rectangle, 0f);
      base.OnDisable();
    }

    private void Attach()
    {
      if (nativeAction != null)
      {
        nativeAction.started += OnNativeStarted;
        nativeAction.canceled += OnNativeCanceled;
        Display(true, nativeShape, 0f);
        return;
      }
      if (commands == null)
      {
        Display(false, InputHoldGlyphShape.Rectangle, 0f);
        return;
      }
      subscription = commands.Changed.Subscribe(Refresh);
      Refresh(commands.Current);
    }

    private void Detach()
    {
      subscription?.Dispose();
      subscription = null;
      if (nativeAction != null)
      {
        nativeAction.started -= OnNativeStarted;
        nativeAction.canceled -= OnNativeCanceled;
      }
      StopNativeTracking();
    }

    private void OnNativeStarted(InputAction.CallbackContext context)
    {
      if (trackingNative || context.interaction is not HoldInteraction) return;
      trackingNative = true;
      InputSystem.onAfterUpdate += RefreshNativeProgress;
      RefreshNativeProgress();
    }

    private void OnNativeCanceled(InputAction.CallbackContext context)
    {
      if (!trackingNative) return;
      StopNativeTracking();
      Display(true, nativeShape, 0f);
    }

    private void StopNativeTracking()
    {
      if (!trackingNative) return;
      trackingNative = false;
      InputSystem.onAfterUpdate -= RefreshNativeProgress;
    }

    private void RefreshNativeProgress()
    {
      if (trackingNative && nativeAction != null)
        Display(true, nativeShape, Mathf.Clamp01(nativeAction.GetTimeoutCompletionPercentage()));
    }

    private void Refresh(IReadOnlyList<ResolvedInputCommand> resolved)
    {
      foreach (var candidate in resolved)
      {
        if (!candidate.Command.Equals(command) || !candidate.Visible || !candidate.RequiredHoldSeconds.HasValue) continue;
        var state = candidate.ActivationState;
        var progress = state.Phase is InputActivationPhase.Pressed or InputActivationPhase.Holding or InputActivationPhase.Completed
          ? Mathf.Clamp01(state.Progress.GetValueOrDefault()) : 0f;
        Display(true, ShapeFor(candidate.Binding), progress);
        return;
      }
      Display(false, InputHoldGlyphShape.Rectangle, 0f);
    }

    private void Display(bool show, InputHoldGlyphShape bindingShape, float progress)
    {
      if (holdLabel != null) holdLabel.enabled = show;
      if (showTrack == show && automaticShape == bindingShape && Progress == progress) return;
      showTrack = show;
      automaticShape = bindingShape;
      Progress = progress;
      SetVerticesDirty();
    }

    private static InputHoldGlyphShape ShapeFor(ResolvedCommandBinding binding)
      => binding.Parts?.Count == 1 ? ShapeFor(binding.Parts[0].Control) : InputHoldGlyphShape.Rectangle;

    private static InputHoldGlyphShape ShapeFor(InputPromptControl control)
    {
      var layout = control.DeviceLayout;
      var path = control.ControlPath;
      if (string.IsNullOrEmpty(layout) || string.IsNullOrEmpty(path) ||
          (!string.Equals(layout, "Gamepad", StringComparison.OrdinalIgnoreCase) &&
           !InputSystem.IsFirstLayoutBasedOnSecond(layout, "Gamepad"))) return InputHoldGlyphShape.Rectangle;
      return MatchesControl(path, "buttonSouth") || MatchesControl(path, "buttonEast") ||
             MatchesControl(path, "buttonWest") || MatchesControl(path, "buttonNorth")
        ? InputHoldGlyphShape.Circle : InputHoldGlyphShape.Rectangle;
    }

    private static bool MatchesControl(string path, string name)
    {
      if (!path.EndsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
      var separator = path.Length - name.Length - 1;
      return separator < 0 || path[separator] == '/';
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
      mesh.Clear();
      if (!showTrack) return;
      var rect = rectTransform.rect;
      if (ResolvedShape == InputHoldGlyphShape.HorizontalBar)
      {
        AddBar(mesh, rect, 1f, trackColor);
        AddBar(mesh, rect, Progress, color);
        return;
      }
      float radius = Mathf.Min(rect.width, rect.height) * 0.5f;
      if (radius <= 0f) return;
      float stroke = Mathf.Clamp(thickness, 0f, radius);
      if (ResolvedShape == InputHoldGlyphShape.Circle)
      {
        AddCircle(mesh, rect.center, radius, stroke, 1f, trackColor);
        AddCircle(mesh, rect.center, radius, stroke, Progress, color);
      }
      else
      {
        AddRectangle(mesh, rect, stroke, 1f, trackColor);
        AddRectangle(mesh, rect, stroke, Progress, color);
      }
    }

    private static void AddBar(VertexHelper mesh, Rect rect, float fraction, Color32 tint)
    {
      if (fraction <= 0f || tint.a == 0 || rect.width <= 0f || rect.height <= 0f) return;
      float end = Mathf.Lerp(rect.xMin, rect.xMax, fraction);
      AddQuad(mesh, rect.min, new Vector2(rect.xMin, rect.yMax),
        new Vector2(end, rect.yMax), new Vector2(end, rect.yMin), tint);
    }

    private static void AddCircle(VertexHelper mesh, Vector2 center, float radius, float stroke, float fraction, Color32 tint)
    {
      if (fraction <= 0f || tint.a == 0) return;
      var prior = Vector2.up;
      int count = Mathf.CeilToInt(fraction * CircleSegments);
      for (int step = 1; step <= count; step++)
      {
        float angle = Mathf.Min(fraction, step / (float)CircleSegments) * 2f * Mathf.PI;
        var next = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        AddQuad(mesh, center + prior * radius, center + next * radius,
          center + next * (radius - stroke), center + prior * (radius - stroke), tint);
        prior = next;
      }
    }

    private static void AddRectangle(VertexHelper mesh, Rect outer, float stroke, float fraction, Color32 tint)
    {
      if (fraction <= 0f || tint.a == 0) return;
      var inner = Rect.MinMaxRect(outer.xMin + stroke, outer.yMin + stroke, outer.xMax - stroke, outer.yMax - stroke);
      var outerTop = new Vector2(outer.center.x, outer.yMax);
      var innerTop = new Vector2(inner.center.x, inner.yMax);
      var topRight = new Vector2(outer.xMax, outer.yMax);
      var innerTopRight = new Vector2(inner.xMax, inner.yMax);
      var bottomLeft = new Vector2(outer.xMin, outer.yMin);
      var innerBottomLeft = new Vector2(inner.xMin, inner.yMin);
      var remaining = fraction * 2f * (outer.width + outer.height);

      void AddSide(Vector2 from, Vector2 to, Vector2 insideFrom, Vector2 insideTo)
      {
        if (remaining <= 0f) return;
        float length = Vector2.Distance(from, to);
        float part = Mathf.Clamp01(remaining / length);
        AddQuad(mesh, from, Vector2.LerpUnclamped(from, to, part),
          Vector2.LerpUnclamped(insideFrom, insideTo, part), insideFrom, tint);
        remaining -= length;
      }

      AddSide(outerTop, topRight, innerTop, innerTopRight);
      AddSide(topRight, new Vector2(outer.xMax, outer.yMin), innerTopRight, new Vector2(inner.xMax, inner.yMin));
      AddSide(new Vector2(outer.xMax, outer.yMin), bottomLeft, new Vector2(inner.xMax, inner.yMin), innerBottomLeft);
      AddSide(bottomLeft, new Vector2(outer.xMin, outer.yMax), innerBottomLeft, new Vector2(inner.xMin, inner.yMax));
      AddSide(new Vector2(outer.xMin, outer.yMax), outerTop, new Vector2(inner.xMin, inner.yMax), innerTop);
    }

    private static void AddQuad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
    {
      int index = mesh.currentVertCount;
      mesh.AddVert(a, tint, Vector2.zero);
      mesh.AddVert(b, tint, Vector2.zero);
      mesh.AddVert(c, tint, Vector2.zero);
      mesh.AddVert(d, tint, Vector2.zero);
      mesh.AddTriangle(index, index + 1, index + 2);
      mesh.AddTriangle(index, index + 2, index + 3);
    }
  }
}
