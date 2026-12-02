using System;
using System.Collections.Generic;
using MToolKit.ContextMenus.Configuration;
using MToolKit.Theme;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.ContextMenus.Widgets
{
  /// <summary>The same snapshot binds list rows, radial content, centers and completely custom widgets.</summary>
  public interface IMenuWidget
  {
    void Bind(MenuWidgetState state);
    void Unbind();
  }

  /// <summary>Optional game adapter for existing tooltip/resource/variant data; MTK owns no business rules.</summary>
  public interface IMenuActionDetails
  {
    string CostText { get; }
    string VariantText { get; }
    float? Progress { get; }
  }

  public readonly struct MenuOption
  {
    public MenuOption(MenuLabel label, Sprite icon) : this(label, icon, default) { }
    public MenuOption(MenuLabel label, Sprite icon, MenuLabel detail) { Label = label; Icon = icon; Detail = detail; }
    public MenuLabel Label { get; }
    public Sprite Icon { get; }
    public MenuLabel Detail { get; }
  }

  /// <summary>Optional selected-action metadata for a row of states. Step indices refer to the owner's secondary actions.</summary>
  public interface IMenuOptionList
  {
    IReadOnlyList<MenuOption> Options { get; }
    int SelectedIndex { get; }
    int PreviousSecondaryIndex { get; }
    int NextSecondaryIndex { get; }
  }

  /// <summary>Optional current label for a list row, independently of the action's stable identity.</summary>
  public interface IMenuActionDisplayLabel
  {
    MenuLabel? DisplayLabel { get; }
  }

  /// <summary>Optional per-state artwork. A missing sprite falls back to the action's authored sprite.</summary>
  public interface IMenuActionVisuals
  {
    Sprite Icon { get; }
    Sprite Image { get; }
  }

  public sealed class MenuWidgetState
  {
    public MenuWidgetState(MenuAction action, MenuActionState availability, bool selected = false,
      string label = null, string description = null, MenuSkin skin = null, IThemeService themeService = null,
      Action activate = null, Action select = null, string bindingHint = null,
      IReadOnlyList<MenuWidgetState> secondaryStates = null, IInputPromptService promptService = null,
      InputAction bindingAction = null, bool isHovered = false, Action<bool> hoverChanged = null, MenuThemeContext? theme = null,
      Action<Vector2> pointerExited = null)
    {
      Action = action;
      Availability = availability;
      IsSelected = selected;
      Label = label ?? action?.Label.ToString() ?? string.Empty;
      Description = description ?? action?.Description.ToString() ?? string.Empty;
      Skin = skin != null ? skin : theme?.Skin;
      ThemeService = themeService ?? theme?.ThemeService;
      Theme = new MenuThemeContext(Skin, theme?.SharedOverrides, theme?.Overrides, ThemeService);
      Activate = activate;
      Select = select;
      BindingHint = bindingHint ?? string.Empty;
      SecondaryStates = secondaryStates ?? Array.Empty<MenuWidgetState>();
      PromptService = promptService;
      BindingAction = bindingAction;
      IsHovered = isHovered;
      HoverChanged = hoverChanged;
      PointerExited = pointerExited;
    }

    public MenuAction Action { get; }
    public MenuActionState Availability { get; }
    public bool IsSelected { get; }
    public bool IsHovered { get; }
    public Action<bool> HoverChanged { get; }
    public Action<Vector2> PointerExited { get; }
    public string Label { get; }
    public string Description { get; }
    public string BindingHint { get; }
    public Sprite Icon => (Action?.Metadata as IMenuActionVisuals)?.Icon ?? Action?.Icon;
    public Sprite Image => (Action?.Metadata as IMenuActionVisuals)?.Image ?? Action?.Image;
    public IMenuActionDetails Details => Action?.Metadata as IMenuActionDetails;
    public IMenuOptionList OptionList => Action?.Metadata as IMenuOptionList;
    public MenuSkin Skin { get; }
    public IThemeService ThemeService { get; }
    public MenuThemeContext Theme { get; }
    public MenuThemeState ThemeState => MenuThemeContext.SelectState(Availability, IsSelected, IsHovered);
    public Action Activate { get; }
    public Action Select { get; }
    public IReadOnlyList<MenuWidgetState> SecondaryStates { get; }
    public IInputPromptService PromptService { get; }
    public InputAction BindingAction { get; }
    public bool PreferSingleArtwork { get; internal set; }
    internal Func<string> ResolveBindingHint { get; set; }
    public MenuWidgetState WithLabel(string label)
      => new MenuWidgetState(Action, Availability, IsSelected, label, Description, Skin, ThemeService,
        Activate, Select, BindingHint, SecondaryStates, PromptService, BindingAction, IsHovered, HoverChanged, Theme,
        PointerExited) { ResolveBindingHint = ResolveBindingHint, PreferSingleArtwork = PreferSingleArtwork };
  }
}
