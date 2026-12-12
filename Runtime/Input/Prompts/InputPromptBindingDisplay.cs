using MToolKit.Runtime.Input.Config;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Prompts
{
  /// <summary>Shared settings-row presentation. An explicit slot is independent of the active input scheme.</summary>
  internal static class InputPromptBindingDisplay
  {
    public static string Resolve(IInputPromptService prompts, InputAction action, int index,
      InputBinding.DisplayStringOptions options, TMP_FontAsset font, GamepadIconsData icons)
    {
      if (action == null || index < 0 || index >= action.bindings.Count) return "-";
      var binding = action.bindings[index];
      string path = (options & InputBinding.DisplayStringOptions.IgnoreBindingOverrides) != 0
        ? binding.path : binding.effectivePath;
      if (string.IsNullOrEmpty(path)) return "-";

      // These explicit options require Unity's original formatting.
      if ((options & (InputBinding.DisplayStringOptions.DontOmitDevice
        | InputBinding.DisplayStringOptions.IgnoreBindingOverrides)) != 0)
        return InputPromptRichText.Escape(action.GetBindingDisplayString(index, options));

      var context = Context(prompts, index, font, icons);
      string glyph = prompts?.Resolve(action, InputPromptStyle.Glyph, context);
      bool showInteractions = (options & InputBinding.DisplayStringOptions.DontIncludeInteractions) == 0
        && !string.IsNullOrEmpty(binding.effectiveInteractions);
      if (showInteractions)
      {
        string native = action.GetBindingDisplayString(index, options);
        if (!UsesSprite(glyph)) return InputPromptRichText.Escape(native);
        string key = action.GetBindingDisplayString(index, options | InputBinding.DisplayStringOptions.DontIncludeInteractions);
        if (key.Length == 0 || !native.EndsWith(key, System.StringComparison.Ordinal))
          return InputPromptRichText.Escape(native);
        return InputPromptRichText.Escape(native.Substring(0, native.Length - key.Length)) + glyph;
      }

      var style = (options & InputBinding.DisplayStringOptions.DontUseShortDisplayNames) != 0
        ? InputPromptStyle.LocalizedName : InputPromptStyle.Character;
      if (UsesSprite(glyph) || (style == InputPromptStyle.LocalizedName && glyph != null)) return glyph;
      return prompts != null ? prompts.Resolve(action, style, context)
        : new InputPromptResolver().Resolve(action, style, context);
    }

    internal static bool UsesSprite(string text)
      => text != null && text.IndexOf("<sprite", System.StringComparison.Ordinal) >= 0;

    public static Sprite Icon(IInputPromptService prompts, GamepadIconsData icons, string layout, string path)
    {
      if (icons == null || string.IsNullOrEmpty(layout) || string.IsNullOrEmpty(path)
        || InputBindingResolver.IsKeyboardOrMouse(layout)) return null;
      var family = PresentationFamily(prompts, icons);
      return family.HasValue ? icons.GetIcon(family.Value, path) : icons.GetIcon(layout, path);
    }

    private static InputPromptContext Context(IInputPromptService prompts, int index, TMP_FontAsset font, GamepadIconsData icons)
      => new InputPromptContext(null, null, PresentationFamily(prompts, icons), index, font,
        prompts?.Context.PlatformOverride);

    private static InputGlyphFamily? PresentationFamily(IInputPromptService prompts, GamepadIconsData icons)
    {
      var context = prompts?.Context ?? default;
      if (context.FamilyOverride.HasValue) return context.FamilyOverride;
      if (context.Device == null || InputBindingResolver.IsKeyboardOrMouse(context.Device.layout)) return null;
      return icons?.Catalog != null ? icons.Catalog.ResolveFamily(context.Device.layout)
        : InputGlyphCatalog.FamilyForLayout(context.Device.layout);
    }
  }
}
