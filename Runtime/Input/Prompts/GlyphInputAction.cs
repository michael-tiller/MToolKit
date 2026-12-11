using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Contexts;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MToolKit.Runtime.Input.Prompts
{
  /// <summary>A reusable button and live binding prompt for one screen command.</summary>
  [AddComponentMenu("MToolKit/Input/Glyph Input Action")]
  [DisallowMultipleComponent]
  [RequireComponent(typeof(Button), typeof(CanvasGroup), typeof(LayoutElement))]
  public sealed class GlyphInputAction : MonoBehaviour
  {
    private const string BindingLink = "InputActionGlyph";

    [SerializeField] private TMP_Text captionTarget;
    [SerializeField] private TMP_Text glyphTarget;
    [SerializeField] private InputHoldGlyphProgress holdProgress;

    private Button button;
    private CanvasGroup group;
    private LayoutElement layout;
    private TMP_Text promptTarget;
    private IInputPromptService prompts;
    private InputAction nativeAction;
    private InputAction nativeAlternateAction;
    private InputAction nativeThirdAction;
    private string nativeCaption, nativeCaptionKey;
    private InputPromptStyle nativeStyle;
    private bool nativeHold;
    private bool visible = true, available = true;
    private IResolvedInputActionSet commands;
    private InputCommandId commandId;
    private InputCommandId? holdCommandId;
    private IInputDirectGestureSource gestures;
    private IInputContextLease owner;
    private InputAction primaryShortcut, holdShortcut;
    private InputDirectGestureAdapter adapter;
    private IDisposable subscription;
    private bool tracksHold, layoutDirty;
    private string lastCaption, lastGlyph;
    private bool lastHoldMarkup;

    public Button Button => button != null ? button : button = GetComponent<Button>();

    /// <summary>Displays bindings whose input and Button click remain owned by the screen.</summary>
    /// <remarks>Multiple shortcuts can share a button. Hold progress follows the primary action.</remarks>
    public void BindNative(IInputPromptService promptService, InputAction action, string caption,
      string captionKey = null, InputPromptStyle style = InputPromptStyle.Glyph, bool showHold = false,
      InputAction alternateAction = null, InputAction thirdAction = null)
    {
      if (promptService == null) throw new ArgumentNullException(nameof(promptService));
      ResetBinding();
      prompts = promptService;
      nativeAction = action;
      nativeAlternateAction = alternateAction;
      nativeThirdAction = thirdAction;
      nativeCaption = caption;
      nativeCaptionKey = captionKey;
      nativeStyle = style;
      nativeHold = showHold;
      SetAvailability(true, true);
      if (isActiveAndEnabled) Attach();
    }

    /// <summary>Renders a scoped command and optionally routes pointer gestures to its owner.</summary>
    public void Bind(IResolvedInputActionSet actions, InputCommandId command,
      IInputDirectGestureSource gestureSource = null, IInputContextLease context = null,
      InputCommandId? holdCommand = null)
    {
      if (actions == null) throw new ArgumentNullException(nameof(actions));
      if (gestureSource != null && context == null) throw new ArgumentNullException(nameof(context));
      Clear();
      commands = actions;
      commandId = command;
      holdCommandId = holdCommand;
      gestures = gestureSource;
      owner = context;
      if (isActiveAndEnabled) Attach();
    }

    public void SetAvailability(bool shown, bool enabled)
    {
      enabled &= shown;
      if (group != null && visible == shown && available == enabled) return;
      group ??= GetComponent<CanvasGroup>();
      layout ??= GetComponent<LayoutElement>();
      visible = shown;
      available = enabled;
      group.alpha = shown ? 1f : 0f;
      group.blocksRaycasts = shown;
      Button.interactable = available;
      layout.ignoreLayout = !shown;
      layoutDirty = tracksHold;
    }

    public void Clear()
    {
      ResetBinding();
      SetAvailability(false, false);
    }

    private void ResetBinding()
    {
      Detach();
      commands = null;
      gestures = null;
      owner = null;
      prompts = null;
      nativeAction = null;
      nativeAlternateAction = null;
      nativeThirdAction = null;
      primaryShortcut = null;
      holdShortcut = null;
      lastCaption = null;
      lastGlyph = null;
      SetText(string.Empty, string.Empty);
    }

    private void OnEnable() => Attach();
    private void OnDisable() => Detach();

    private void Attach()
    {
      captionTarget ??= GetComponentInChildren<TMP_Text>(true);
      promptTarget = glyphTarget != null ? glyphTarget : captionTarget;
      if (promptTarget != null) promptTarget.OnPreRenderText += OnPromptRendered;

      if (commands != null)
      {
        if (gestures != null)
        {
          adapter = GetComponent<InputDirectGestureAdapter>() ?? gameObject.AddComponent<InputDirectGestureAdapter>();
          adapter.ConfigureButton(gestures, owner, commandId, Button, UsesPhysicalControl);
        }
        var set = commands;
        IDisposable observer;
        try { observer = set.Changed.Subscribe(RefreshCommand, onCompleted: _ => Clear()); }
        catch (ObjectDisposedException) { Clear(); return; }
        if (ReferenceEquals(commands, set))
        {
          subscription = observer;
          RefreshCommand(set.Current);
        }
        else observer.Dispose();
      }
      else if (prompts != null && promptTarget != null)
      {
        try { subscription = prompts.Bind(promptTarget, RenderNative); }
        catch (ObjectDisposedException) { Clear(); }
      }
    }

    private void Detach()
    {
      subscription?.Dispose();
      subscription = null;
      if (adapter != null) adapter.ClearBinding();
      adapter = null;
      if (promptTarget != null) promptTarget.OnPreRenderText -= OnPromptRendered;
      if (holdProgress != null) holdProgress.ConfigureNative(null);
      tracksHold = false;
      layoutDirty = false;
    }

    private string RenderNative()
    {
      var caption = prompts.Localize(nativeCaptionKey, nativeCaption ?? string.Empty);
      var context = prompts.Context.WithUnboundBehavior(InputPromptUnboundBehavior.Hide);
      var glyph = prompts.Resolve(nativeAction, nativeStyle, context);
      var alternate = nativeAlternateAction != null
        ? prompts.Resolve(nativeAlternateAction, nativeStyle, context) : null;
      var third = nativeThirdAction != null
        ? prompts.Resolve(nativeThirdAction, nativeStyle, context) : null;
      ShowHold(nativeHold && !string.IsNullOrEmpty(glyph));
      layoutDirty |= tracksHold;
      return FormatText(caption, glyph, alternate == glyph ? null : alternate,
        third == glyph || third == alternate ? null : third);
    }

    private void RefreshCommand(IReadOnlyList<ResolvedInputCommand> current)
    {
      ResolvedInputCommand? primary = null, hold = null;
      foreach (var candidate in current)
      {
        if (!candidate.Visible || candidate.Lifetime.IsCancellationRequested) continue;
        if (candidate.Command.Equals(commandId)) primary = candidate;
        if (holdCommandId.HasValue && candidate.Command.Equals(holdCommandId.Value)) hold = candidate;
      }
      var shown = hold.HasValue && (!primary.HasValue || hold.Value.Enabled &&
        (!primary.Value.Enabled || hold.Value.ActivationState.Phase is
          InputActivationPhase.Holding or InputActivationPhase.Completed)) ? hold : primary;
      primaryShortcut = primary?.Binding.RuntimeAction;
      holdShortcut = hold?.Binding.RuntimeAction;
      SetAvailability(shown.HasValue, shown?.Enabled == true);
      var timed = hold ?? primary;
      ShowHold(timed?.RequiredHoldSeconds.HasValue == true);
      SetText(shown?.LocalizedLabel, shown?.Prompt);
    }

    private bool UsesPhysicalControl(InputControl control) =>
      IsBoundTo(primaryShortcut, control) || IsBoundTo(holdShortcut, control);

    private static bool IsBoundTo(InputAction action, InputControl control)
    {
      if (action?.enabled != true) return false;
      foreach (var boundControl in action.controls)
        if (ReferenceEquals(boundControl, control)) return true;
      return false;
    }

    private void ShowHold(bool show)
    {
      if (show == tracksHold) return;
      if (show && promptTarget != null)
      {
        if (holdProgress == null)
        {
          var track = new GameObject("Glyph Hold Progress", typeof(RectTransform), typeof(InputHoldGlyphProgress));
          track.layer = promptTarget.gameObject.layer;
          holdProgress = track.GetComponent<InputHoldGlyphProgress>();
          var rect = holdProgress.rectTransform;
          rect.SetParent(promptTarget.rectTransform, false);
          rect.anchorMin = rect.anchorMax = promptTarget.rectTransform.pivot;
        }
        if (commands != null) holdProgress.Configure(commands, holdCommandId ?? commandId);
      }
      else if (holdProgress != null) holdProgress.ConfigureNative(null);
      tracksHold = show;
      layoutDirty = show;
    }

    private void SetText(string caption, string glyph)
    {
      if (promptTarget != null)
      {
        if (caption == lastCaption && glyph == lastGlyph && tracksHold == lastHoldMarkup) return;
        lastCaption = caption;
        lastGlyph = glyph;
        lastHoldMarkup = tracksHold;
        promptTarget.richText = true;
        var text = FormatText(caption, glyph);
        if (promptTarget.text != text) promptTarget.text = text;
      }
    }

    private string FormatText(string caption, string glyph, string alternate = null, string third = null)
    {
      var name = InputPromptRichText.Escape(caption ?? string.Empty);
      var prompt = string.IsNullOrEmpty(glyph) ? string.Empty :
        tracksHold ? $"<link=\"{BindingLink}\">{glyph}</link>" : glyph;
      if (!string.IsNullOrEmpty(alternate))
        prompt = prompt.Length == 0 ? alternate : $"{prompt} {alternate}";
      if (!string.IsNullOrEmpty(third))
        prompt = prompt.Length == 0 ? third : $"{prompt} {third}";
      if (glyphTarget != null && glyphTarget != captionTarget)
      {
        if (captionTarget != null && captionTarget.text != name) captionTarget.text = name;
        return prompt;
      }
      return name.Length == 0 ? prompt : prompt.Length == 0 ? name : $"{name}   {prompt}";
    }

    private void OnPromptRendered(TMP_TextInfo _) => layoutDirty |= tracksHold;

    private void LateUpdate()
    {
      if (!layoutDirty || holdProgress == null || !tracksHold) return;
      layoutDirty = false;
      if (!visible || !available || !TryGetGlyphBounds(promptTarget.textInfo, out var bounds))
      {
        holdProgress.enabled = false;
        return;
      }
      holdProgress.enabled = true;
      if (prompts != null) holdProgress.ConfigureNative(nativeAction, prompts.Context);

      var rect = holdProgress.rectTransform;
      var textRect = promptTarget.rectTransform;
      float padding = 2f * Mathf.Max(4f, promptTarget.fontSize * .15f);
      var size = bounds.size + Vector2.one * padding;
      if (rect.parent != textRect)
        size = new Vector2(rect.InverseTransformVector(textRect.TransformVector(Vector3.right * size.x)).magnitude,
          rect.InverseTransformVector(textRect.TransformVector(Vector3.up * size.y)).magnitude);
      if (holdProgress.ResolvedShape == InputHoldGlyphShape.Circle)
        size = Vector2.one * Mathf.Max(size.x, size.y);
      rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
      rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
      var pivotOffset = Vector2.Scale(rect.pivot - Vector2.one * .5f, size);
      rect.position = textRect.TransformPoint(bounds.center) + rect.TransformVector(pivotOffset);
      holdProgress.color = promptTarget.color;
    }

    private static bool TryGetGlyphBounds(TMP_TextInfo info, out Rect bounds)
    {
      bounds = default;
      for (int index = 0; index < info.linkCount; index++)
      {
        var link = info.linkInfo[index];
        if (link.GetLinkID() != BindingLink) continue;
        int first = link.linkTextfirstCharacterIndex;
        int end = first + link.linkTextLength;
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        Vector2 spriteMin = min, spriteMax = max;
        for (int i = first; i < end; i++)
        {
          var character = info.characterInfo[i];
          if (!character.isVisible) continue;
          min = Vector2.Min(min, character.bottomLeft);
          max = Vector2.Max(max, character.topRight);
          if (character.elementType != TMP_TextElementType.Sprite) continue;
          spriteMin = Vector2.Min(spriteMin, character.bottomLeft);
          spriteMax = Vector2.Max(spriteMax, character.topRight);
        }
        if (spriteMax.x > spriteMin.x && spriteMax.y > spriteMin.y)
        {
          min = spriteMin;
          max = spriteMax;
        }
        if (max.x <= min.x || max.y <= min.y) return false;
        bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
      }
      return false;
    }
  }
}
