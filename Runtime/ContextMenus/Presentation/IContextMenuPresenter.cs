using System;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Input;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Theme;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.ContextMenus.Presentation
{
  /// <summary>A prefab-hosted presenter owns its visuals, layout, animation and semantic input.</summary>
  public interface IContextMenuPresenter : IMenuInputTarget
  {
    RectTransform Root { get; }
    void Bind(MenuSession session, MenuProfile profile, MenuPresentationContext context);
    void Unbind();
  }

  /// <summary>Optional containment result used by hosts to select an accessible fallback profile.</summary>
  public interface IMenuViewportAwarePresenter
  {
    bool FitsViewport { get; }
    string PlacementDiagnostic { get; }
  }

  public interface IMenuContainmentEvents
  {
    event Action ContainmentChanged;
  }

  /// <summary>Framework services and the requested placement, without game-specific dependencies.</summary>
  public sealed class MenuPresentationContext : IDisposable
  {
    private readonly MenuLabelResolver labels;
    private readonly Func<InputAction, InputAction> resolveInput;
    private readonly Func<InputRoleId, InputAction> resolveRole;
    private Func<bool> isActivationHeld;
    private Func<InputPromptStyle, string> resolveHeldPrompt;
    public MenuPresentationContext(Canvas canvas, Vector2 screenPosition, IThemeService themes = null,
      IInputPromptService prompts = null, Func<MenuLabel, string> labelOverride = null,
      Func<InputAction, InputAction> resolveInput = null, MenuAnchorPolicy? anchorOverride = null,
      Func<bool> backInputAllowed = null, MenuInputOwnership inputOwnership = null,
      INativeFocusViewInstaller focusInstaller = null)
      : this(canvas, screenPosition, themes, prompts, labelOverride, resolveInput, anchorOverride,
        backInputAllowed, inputOwnership, focusInstaller, null) { }

    public MenuPresentationContext(Canvas canvas, Vector2 screenPosition, IThemeService themes,
      IInputPromptService prompts, Func<MenuLabel, string> labelOverride,
      Func<InputAction, InputAction> resolveInput, MenuAnchorPolicy? anchorOverride,
      Func<bool> backInputAllowed, MenuInputOwnership inputOwnership,
      INativeFocusViewInstaller focusInstaller, Func<InputRoleId, InputAction> resolveRole)
    {
      Canvas = canvas != null ? canvas.rootCanvas : throw new ArgumentNullException(nameof(canvas));
      ScreenPosition = screenPosition; Themes = themes; Prompts = prompts;
      this.resolveInput = resolveInput;
      this.resolveRole = resolveRole;
      AnchorOverride = anchorOverride; BackInputAllowed = backInputAllowed;
      InputOwnership = inputOwnership ?? MenuInputOwnership.Shared;
      FocusInstaller = focusInstaller;
      labels = new MenuLabelResolver(labelOverride);
      labels.Changed += OnLabelsChanged;
    }
    public Canvas Canvas { get; }
    internal RectTransform Foreground { get; set; }
    internal RectTransform SelectionPreservingControl { get; set; }
    public Vector2 ScreenPosition { get; }
    public IThemeService Themes { get; }
    public IInputPromptService Prompts { get; }
    public MenuInputOwnership InputOwnership { get; }
    public INativeFocusViewInstaller FocusInstaller { get; }
    public MenuAnchorPolicy? AnchorOverride { get; }
    private Func<bool> BackInputAllowed { get; }
    public bool CanHandleBackInput => BackInputAllowed?.Invoke() ?? true;
    public MenuAnchorPolicy ResolveAnchor(MenuAnchorPolicy profileAnchor) => AnchorOverride ?? profileAnchor;
    public event Action LabelsChanged;
    public string Resolve(MenuLabel label) => labels.Resolve(label);
    public InputAction ResolveInputAction(InputActionReference reference)
      => reference == null ? null : resolveInput?.Invoke(reference.action) ?? reference.action;
    /// <summary>Uses the active contextual role when supplied, including an intentionally missing role.</summary>
    public InputAction ResolveRoleAction(InputRoleId? role, InputActionReference legacyReference = null)
      => resolveRole != null ? role.HasValue ? resolveRole(role.Value) : null : ResolveInputAction(legacyReference);
    public bool UsesContextualInput => resolveRole != null;

    /// <summary>Resolves the preferred control for a menu operation in the active input context.</summary>
    public static string ResolvePrimaryGlyph(IInputPromptService prompts, InputAction action, InputAction pointerAction = null)
    {
      if (prompts == null) return string.Empty;
      var context = prompts.Context;
      if (pointerAction != null && !(context.Device is Gamepad))
      {
        string glyph = prompts.Resolve(pointerAction, InputPromptStyle.Glyph,
          context.WithUnboundBehavior(InputPromptUnboundBehavior.Hide));
        if (!string.IsNullOrEmpty(glyph)) return glyph;
      }

      if (action != null && (context.Device == null || context.Device is Keyboard || context.Device is Mouse))
      {
        for (int i = 0; i < action.bindings.Count; i++)
        {
          var binding = action.bindings[i];
          if (binding.isComposite || binding.isPartOfComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
          var layout = InputControlPath.TryGetDeviceLayout(binding.effectivePath);
          if (!string.Equals(layout, "Mouse", StringComparison.OrdinalIgnoreCase) &&
              (string.IsNullOrEmpty(layout) || !InputSystem.IsFirstLayoutBasedOnSecond(layout, "Mouse"))) continue;
          var pointerContext = new InputPromptContext(context.Device, context.BindingGroup, context.FamilyOverride,
            i, context.FontAsset, context.PlatformOverride, InputPromptUnboundBehavior.Hide);
          string glyph = prompts.Resolve(action, InputPromptStyle.Glyph, pointerContext);
          if (!string.IsNullOrEmpty(glyph)) return glyph;
        }
      }

      return action != null ? prompts.Resolve(action, InputPromptStyle.Glyph) ?? string.Empty : string.Empty;
    }

    /// <summary>The effective confirmation policy selected for the opening device.</summary>
    public MenuConfirmationPolicy Confirmation { get; private set; }
    public bool IsActivationHeld => isActivationHeld?.Invoke() ?? false;

    /// <summary>Resolves the opening control from the held gesture, independently of the current prompt device.</summary>
    public string ResolveHeldPrompt(InputPromptStyle style = InputPromptStyle.Glyph)
      => IsActivationHeld ? resolveHeldPrompt?.Invoke(style) ?? string.Empty : string.Empty;

    /// <summary>Returns a rich-text release hint for the root menu of a held release-confirm gesture.</summary>
    public string ResolveHeldConfirmation() => ResolveHeldConfirmation(0);

    /// <summary>Returns a rich-text release hint when the held gesture can confirm at the given navigation depth.</summary>
    public string ResolveHeldConfirmation(int depth)
    {
      if (Prompts == null || (Confirmation != MenuConfirmationPolicy.ReleaseToConfirm &&
          (Confirmation != MenuConfirmationPolicy.ReleaseRootLeafToConfirm || depth != 0))) return string.Empty;
      var glyph = ResolveHeldPrompt();
      return string.IsNullOrEmpty(glyph) ? string.Empty
        : Prompts.Localize("menu.prompt.releaseConfirm", "Release {0} to confirm", glyph);
    }

    internal void ConfigureConfirmation(MenuConfirmationPolicy confirmation, Func<bool> isHeld,
      Func<InputPromptStyle, string> resolvePrompt)
    {
      Confirmation = confirmation;
      isActivationHeld = isHeld;
      resolveHeldPrompt = resolvePrompt;
    }

    private void OnLabelsChanged() => LabelsChanged?.Invoke();
    public void Dispose()
    {
      isActivationHeld = null;
      resolveHeldPrompt = null;
      labels.Changed -= OnLabelsChanged; labels.Dispose(); LabelsChanged = null;
    }
  }
}
