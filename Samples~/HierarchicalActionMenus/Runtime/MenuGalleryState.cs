using System;
using System.Collections.Generic;
using MToolKit.ContextMenus.Widgets;
using UnityEngine;

namespace MToolKit.ContextMenus.Samples
{
  /// <summary>Per-gallery model. Reusable definition assets never store a user's checked state or inventory.</summary>
  public sealed class MenuGalleryState
  {
    public sealed class StockEntry
    {
      public StockEntry(string id, string label, int count) { Id = id; Label = label; Remaining = count; }
      public string Id { get; }
      public string Label { get; }
      public int Remaining { get; private set; }
      internal bool Take() { if (Remaining <= 0) return false; Remaining--; return true; }
      internal void Restore() => Remaining = 3;
    }

    public sealed class Details : IMenuActionDetails, IMenuOptionList, IMenuActionVisuals, IMenuActionDisplayLabel
    {
      private readonly MenuGalleryState state;
      private readonly string cost;
      private readonly string slot;
      private readonly string[] weaponTypes;
      private readonly Sprite[] weaponImages;
      public Details(MenuGalleryState state, string cost, string slot = null, string[] weaponTypes = null,
        Sprite[] ammunitionIcons = null, Sprite[] weaponImages = null)
      {
        this.state = state;
        this.cost = cost;
        this.slot = slot;
        this.weaponTypes = weaponTypes ?? Array.Empty<string>();
        this.weaponImages = weaponImages?.Length == this.weaponTypes.Length ? weaponImages : Array.Empty<Sprite>();
        var options = Array.Empty<MenuOption>();
        if (this.weaponTypes.Length > 0 && ammunitionIcons?.Length == Variants.Length)
        {
          options = new MenuOption[Variants.Length];
          for (int i = 0; i < options.Length; i++)
            options[i] = new MenuOption(new MenuLabel(Variants[i]), ammunitionIcons[i], new MenuLabel(VariantCounts[i]));
        }
        Options = options;
      }
      public MenuLabel? DisplayLabel => weaponTypes.Length > 0 ? new MenuLabel(state.ActiveWeapon(slot, weaponTypes)) : null;
      public string CostText => DisplayLabel?.Fallback ?? cost ?? string.Empty;
      public string VariantText => weaponTypes.Length > 0 ? state.Variant : string.Empty;
      public float? Progress => null;
      public IReadOnlyList<MenuOption> Options { get; }
      public int SelectedIndex => state.variant;
      public int PreviousSecondaryIndex => 2;
      public int NextSecondaryIndex => 3;
      public Sprite Icon => null;
      public Sprite Image => weaponImages.Length == 0 ? null : weaponImages[state.WeaponIndex(slot, weaponImages.Length)];
    }

    private readonly HashSet<string> toggles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> choices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> weaponIndexes = new(StringComparer.Ordinal);
    private readonly StockEntry[] stock =
    {
      new("sample.stock.timber", "Timber", 3), new("sample.stock.stone", "Stone", 3),
      new("sample.stock.fabric", "Fabric", 3)
    };
    private static readonly string[] Variants = { "Normal", "Incendiary", "Explosive" };
    private static readonly string[] VariantCounts = { "24 / 60", "12 / 30", "6 / 12" };
    private int variant;
    public bool IsValid { get; private set; } = true;
    public bool CommandsEnabled { get; private set; } = true;
    public bool VariantsEnabled { get; private set; } = true;
    public int CommandsExecuted { get; private set; }
    public int VariantChanges { get; private set; }
    public int GameplayFireEvents { get; private set; }
    public int GameplayMoveEvents { get; private set; }
    public string LastCommand { get; private set; } = "None";
    public string Variant => Variants[variant];
    public IReadOnlyList<StockEntry> Stock => stock;
    public event Action Changed;

    public bool IsChecked(string id) => toggles.Contains(id);
    public bool IsChoice(string group, string value) => choices.TryGetValue(group, out var selected) && selected == value;
    public void Record(string id, string label)
    {
      if (!IsValid || !CommandsEnabled) return;
      CommandsExecuted++; LastCommand = label + " (" + id + ")"; Changed?.Invoke();
    }
    public void Toggle(string id, string label)
    {
      if (!IsValid || !CommandsEnabled) return;
      if (!toggles.Add(id)) toggles.Remove(id);
      Record(id, label);
    }
    public void Choose(string group, string value, string id, string label)
    {
      if (!IsValid || !CommandsEnabled) return;
      choices[group] = value; Record(id, label);
    }
    internal string ActiveWeapon(string slot, string[] weaponTypes) => weaponTypes[WeaponIndex(slot, weaponTypes.Length)];

    private int WeaponIndex(string slot, int count)
    {
      weaponIndexes.TryGetValue(slot, out int index);
      return index % count;
    }

    internal void CycleWeapon(string slot, string[] weaponTypes, int direction)
    {
      if (!IsValid || !VariantsEnabled || weaponTypes.Length < 2) return;
      weaponIndexes.TryGetValue(slot, out int index);
      weaponIndexes[slot] = (index + direction + weaponTypes.Length) % weaponTypes.Length;
      Changed?.Invoke();
    }

    public void CycleVariant(bool backwards = false)
    {
      if (!IsValid || !VariantsEnabled) return;
      variant = (variant + (backwards ? Variants.Length - 1 : 1)) % Variants.Length;
      VariantChanges++;
      Changed?.Invoke();
    }
    public void Take(StockEntry entry)
    {
      if (IsValid && CommandsEnabled && entry != null && entry.Take()) Record(entry.Id, "Take " + entry.Label);
    }
    public void ToggleCommands() { CommandsEnabled = !CommandsEnabled; Changed?.Invoke(); }
    public void ToggleVariants() { VariantsEnabled = !VariantsEnabled; Changed?.Invoke(); }
    public void Invalidate() { IsValid = false; Changed?.Invoke(); }
    public void Restore()
    {
      IsValid = CommandsEnabled = VariantsEnabled = true;
      foreach (var entry in stock) entry.Restore();
      Changed?.Invoke();
    }
    public void RecordGameplayFire() { GameplayFireEvents++; Changed?.Invoke(); }
    public void RecordGameplayMove() { GameplayMoveEvents++; Changed?.Invoke(); }
  }
}
