using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Settings.BoundSettings;
using MToolKit.Runtime.Settings.Interfaces;
using R3;
using Serilog;
using Serilog.Core;
using UnityEngine.InputSystem;
using ILogger = Serilog.ILogger;
using JsonUtility = UnityEngine.JsonUtility;

namespace MToolKit.Runtime.Settings.Input
{
  /// <summary>Identifies an existing binding and its newly introduced sibling bindings.</summary>
  public sealed class InputBindingMigrationRule
  {
    public InputBindingMigrationRule(Guid actionId, Guid anchorId, IReadOnlyList<Guid> disableIds)
    {
      ActionId = actionId;
      AnchorId = anchorId;
      DisableIds = new List<Guid>(disableIds ?? throw new ArgumentNullException(nameof(disableIds))).AsReadOnly();
    }

    public Guid ActionId { get; }
    public Guid AnchorId { get; }
    public IReadOnlyList<Guid> DisableIds { get; }
  }

  public class InputSettingsModule : ISettingsModule, IInputSettings
  {
    private const int CurrentBindingFormatVersion = 1;
    private const string BindingFormatVersionProperty = "mtoolkitBindingFormatVersion";
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<InputSettingsModule>().ForFeature("Settings.Input"));
    private static ILogger log => logLazy.Value ?? Logger.None;

    private readonly InputRebinderService rebinderService;
    private readonly Dictionary<string, InputAction> registeredActions = new();
    private readonly IDisposable panValidationSubscription;
    private readonly IDisposable zoomValidationSubscription;
    private readonly IDisposable bindingSubscription;
    private readonly IReadOnlyList<InputBindingMigrationRule> legacyBindingMigrations;
    private readonly bool ownsRebinder;
    private InputActionAsset inputActionAsset;
    private bool restoringBindings;

    public InputSettingsModule(InputRebinderService rebinderService, ISettingsSystem settingsController = null,
      InputActionAsset inputActionAsset = null) : this(rebinderService, settingsController, inputActionAsset, null) { }

    public InputSettingsModule(InputRebinderService rebinderService, ISettingsSystem settingsController,
      InputActionAsset inputActionAsset, IReadOnlyList<InputBindingMigrationRule> legacyBindingMigrations)
      : this(rebinderService, settingsController, inputActionAsset, legacyBindingMigrations, false) { }

    internal InputSettingsModule(InputRebinderService rebinderService, ISettingsSystem settingsController,
      InputActionAsset inputActionAsset, IReadOnlyList<InputBindingMigrationRule> legacyBindingMigrations, bool ownsRebinder)
    {
      this.rebinderService = rebinderService ?? throw new ArgumentNullException(nameof(rebinderService));
      this.ownsRebinder = ownsRebinder;
      this.legacyBindingMigrations = legacyBindingMigrations == null
        ? Array.Empty<InputBindingMigrationRule>()
        : new List<InputBindingMigrationRule>(legacyBindingMigrations).AsReadOnly();
      CameraPanSensitivity = new ReactiveSetting<float>(1f, "Camera Pan Sensitivity", settingsController);
      CameraZoomSensitivity = new ReactiveSetting<float>(1f, "Camera Zoom Sensitivity", settingsController);
      BindingOverridesJson = new ReactiveSetting<string>(string.Empty, "Binding Overrides", settingsController);
      panValidationSubscription = CameraPanSensitivity.Property.Subscribe(value =>
        NormalizeCameraSensitivity(CameraPanSensitivity, value));
      zoomValidationSubscription = CameraZoomSensitivity.Property.Subscribe(value =>
        NormalizeCameraSensitivity(CameraZoomSensitivity, value));
      bindingSubscription = rebinderService.OnBindingChanged.Subscribe(_ =>
      {
        if (!restoringBindings) BindingOverridesJson.Value = CaptureBindings();
      });
      if (inputActionAsset != null) RegisterAsset(inputActionAsset);
    }

    /// <summary>Multiplier for camera panning; 1 preserves the authored speed.</summary>
    public ReactiveSetting<float> CameraPanSensitivity { get; }

    /// <summary>Multiplier for camera zoom input; 1 preserves the authored speed.</summary>
    public ReactiveSetting<float> CameraZoomSensitivity { get; }

    /// <summary>Current binding draft and its last applied cancellation baseline.</summary>
    public ReactiveSetting<string> BindingOverridesJson { get; }

    public InputRebinderService RebinderService => rebinderService;

    /// <summary>The action asset owned by this settings module's rebinding transaction.</summary>
    public InputActionAsset InputActions => inputActionAsset;

    /// <summary>
    ///   Get all registered input actions for the settings UI
    /// </summary>
    public IReadOnlyCollection<InputAction> RegisteredActions => registeredActions.Values;

    /// <summary>
    ///   Check if a rebinding operation is currently in progress
    /// </summary>
    public bool IsRebinding => rebinderService.IsRebinding;

    #region ISettingsModule Members

    public void RevertToDefaultSettings()
    {
      if (ownsRebinder) rebinderService.CancelRebinding();
      if (!CameraPanSensitivity.IsDefault) CameraPanSensitivity.OnRevertToDefault();
      if (!CameraZoomSensitivity.IsDefault) CameraZoomSensitivity.OnRevertToDefault();
      RestoreBindings(string.Empty);
      BindingOverridesJson.OnRevertToDefault();
      log.ForMethod().Verbose("Reverted all input settings to defaults");
    }

    public void Apply()
    {
      if (ownsRebinder) rebinderService.CancelRebinding();
      if (CameraPanSensitivity.IsDirty) CameraPanSensitivity.OnApply();
      if (CameraZoomSensitivity.IsDirty) CameraZoomSensitivity.OnApply();
      BindingOverridesJson.Value = CaptureBindings();
      BindingOverridesJson.OnApply();
      log.ForMethod().Verbose("Input settings applied");
    }

    public void Cancel()
    {
      if (ownsRebinder) rebinderService.CancelRebinding();
      CameraPanSensitivity.OnCancel();
      CameraZoomSensitivity.OnCancel();
      RestoreBindings(BindingOverridesJson.LastValue);
      BindingOverridesJson.OnCancel();
      log.ForMethod().Verbose("Input settings cancelled");
    }

    public void OnShutdown()
    {
      if (ownsRebinder) rebinderService.CancelRebinding();
      bindingSubscription.Dispose();
      panValidationSubscription.Dispose();
      zoomValidationSubscription.Dispose();
      CameraPanSensitivity.Dispose();
      CameraZoomSensitivity.Dispose();
      BindingOverridesJson.Dispose();
      registeredActions.Clear();
      log.ForMethod().Verbose("Input settings module shutdown");
    }

    #endregion

    private static void NormalizeCameraSensitivity(ReactiveSetting<float> setting, float value)
    {
      float normalized = float.IsNaN(value) || float.IsInfinity(value)
        ? setting.Default
        : Math.Clamp(value, 0.1f, 3f);
      if (value != normalized) setting.Value = normalized;
    }

    /// <summary>
    ///   Register an input action for settings management
    /// </summary>
    /// <param name="action">The input action to register</param>
    public void RegisterAction(InputAction action)
    {
      if (action == null) return;

      if (inputActionAsset == null && action.actionMap?.asset != null)
        RegisterAsset(action.actionMap.asset);

      rebinderService.RegisterAction(action);
      registeredActions[GetActionKey(action)] = action;

      log.ForMethod().Information("Registered action {ActionName} for input settings", action.name);
    }

    /// <summary>
    ///   Start interactive rebinding for an action
    /// </summary>
    /// <param name="action">The action to rebind</param>
    /// <param name="bindingIndex">The binding index</param>
    /// <param name="excludeControls">Controls to exclude from rebinding</param>
    public bool StartInteractiveRebinding(InputAction action, int bindingIndex, string[] excludeControls = null)
    {
      return rebinderService.StartInteractiveRebinding(action, bindingIndex, excludeControls);
    }

    /// <summary>
    ///   Cancel the current rebinding operation
    /// </summary>
    public void CancelRebinding()
    {
      rebinderService.CancelRebinding();
    }

    /// <summary>
    ///   Remove a binding override for an action (reset to default)
    /// </summary>
    /// <param name="action">The action to modify</param>
    /// <param name="bindingIndex">The binding index</param>
    public void RemoveBindingOverride(InputAction action, int bindingIndex)
    {
      rebinderService.RemoveBindingOverride(action, bindingIndex);
    }

    private string GetActionKey(InputAction action)
    {
      return $"{action.actionMap?.name}_{action.name}";
    }

    /// <summary>Loads persisted overrides before advancing the startup applied baseline.</summary>
    public void LoadBindingOverridesJson(string json)
    {
      RestoreBindings(json ?? string.Empty);
      BindingOverridesJson.Value = CaptureBindings();
    }

    private void RegisterAsset(InputActionAsset asset)
    {
      inputActionAsset = asset;
      foreach (InputActionMap map in asset.actionMaps)
        foreach (InputAction action in map.actions)
        {
          rebinderService.RegisterAction(action);
          registeredActions[GetActionKey(action)] = action;
        }
      string baseline = CaptureBindings();
      BindingOverridesJson.LastProperty.Value = baseline;
      BindingOverridesJson.Value = baseline;
    }

    private string CaptureBindings()
    {
      string json = inputActionAsset != null ? inputActionAsset.SaveBindingOverridesAsJson() : string.Empty;
      if (string.IsNullOrEmpty(json)) return string.Empty;
      // SaveBindingOverridesAsJson produces a Unity JSON object. An unknown
      // top-level field is ignored by Unity's loader and keeps the same store.
      int closingBrace = json.LastIndexOf('}');
      if (closingBrace < 0) throw new FormatException("Unity returned invalid binding override JSON.");
      return json.Insert(closingBrace, ",\"" + BindingFormatVersionProperty + "\":" + CurrentBindingFormatVersion);
    }

    [Serializable]
    private sealed class BindingOverridesDocument
    {
      public BindingOverrideEntry[] bindings;
      public int mtoolkitBindingFormatVersion;
    }

    [Serializable]
    private sealed class BindingOverrideEntry
    {
      public string id;
    }

    private readonly struct BindingSnapshot
    {
      public BindingSnapshot(InputBinding binding)
      {
        Path = binding.effectivePath;
        Interactions = binding.effectiveInteractions;
        Processors = binding.effectiveProcessors;
      }

      public string Path { get; }
      public string Interactions { get; }
      public string Processors { get; }
      public bool Changed(InputBinding binding)
        => Path != binding.effectivePath || Interactions != binding.effectiveInteractions || Processors != binding.effectiveProcessors;
    }

    private readonly struct ResolvedMigration
    {
      public ResolvedMigration(InputAction action, int anchor, int[] targets)
      {
        Action = action;
        Anchor = anchor;
        Targets = targets;
      }

      public InputAction Action { get; }
      public int Anchor { get; }
      public int[] Targets { get; }
    }

    private List<ResolvedMigration> ResolveLegacyMigrations()
    {
      var result = new List<ResolvedMigration>(legacyBindingMigrations.Count);
      foreach (var rule in legacyBindingMigrations)
      {
        if (rule == null || rule.ActionId == Guid.Empty || rule.AnchorId == Guid.Empty)
          throw new InvalidOperationException("A binding migration rule has an invalid action or anchor ID.");
        var action = inputActionAsset.FindAction(rule.ActionId);
        if (action == null) throw new InvalidOperationException("A binding migration action is not in the execution asset.");
        int anchor = FindBindingIndex(action, rule.AnchorId);
        if (anchor < 0) throw new InvalidOperationException("A binding migration anchor is not in its action.");
        var seen = new HashSet<Guid> { rule.AnchorId };
        var targets = new int[rule.DisableIds.Count];
        for (int i = 0; i < targets.Length; ++i)
        {
          var id = rule.DisableIds[i];
          if (id == Guid.Empty || !seen.Add(id))
            throw new InvalidOperationException("A binding migration has an invalid or duplicate target ID.");
          targets[i] = FindBindingIndex(action, id);
          if (targets[i] < 0) throw new InvalidOperationException("A binding migration target is not in its action.");
          if (action.bindings[targets[i]].isComposite)
            throw new InvalidOperationException("A binding migration target cannot be a composite header.");
        }
        result.Add(new ResolvedMigration(action, anchor, targets));
      }
      return result;
    }

    private static int FindBindingIndex(InputAction action, Guid bindingId)
    {
      for (int i = 0; i < action.bindings.Count; ++i)
        if (action.bindings[i].id == bindingId) return i;
      return -1;
    }

    private static BindingOverridesDocument ParseBindingDocument(string json)
    {
      if (string.IsNullOrEmpty(json)) return null;
      var document = JsonUtility.FromJson<BindingOverridesDocument>(json);
      if (document == null || document.bindings == null)
        throw new FormatException("Invalid binding override JSON.");
      if (document.mtoolkitBindingFormatVersion < 0 || document.mtoolkitBindingFormatVersion > CurrentBindingFormatVersion)
        throw new FormatException("Unsupported binding override format version.");
      return document;
    }

    private static void ApplyLegacyMigrations(BindingOverridesDocument document, List<ResolvedMigration> migrations)
    {
      if (document == null || document.mtoolkitBindingFormatVersion != 0 || migrations.Count == 0) return;
      var savedBindings = new HashSet<Guid>();
      foreach (var entry in document.bindings)
        if (entry != null && Guid.TryParse(entry.id, out var id)) savedBindings.Add(id);
      foreach (var migration in migrations)
      {
        var anchor = migration.Action.bindings[migration.Anchor];
        if (!savedBindings.Contains(anchor.id) || !anchor.hasOverrides) continue;
        foreach (int index in migration.Targets)
        {
          var binding = migration.Action.bindings[index];
          if (savedBindings.Contains(binding.id)) continue;
          migration.Action.ApplyBindingOverride(index, new InputBinding
          {
            overridePath = string.Empty,
            overrideInteractions = binding.overrideInteractions,
            overrideProcessors = binding.overrideProcessors
          });
        }
      }
    }

    private void RestoreBindings(string json)
    {
      if (inputActionAsset == null)
      {
        if (!string.IsNullOrEmpty(json))
          throw new InvalidOperationException("An InputActionAsset is required to load saved binding overrides.");
        return;
      }

      // Validate provenance and authored IDs before Unity can clear live overrides.
      var document = ParseBindingDocument(json);
      var migrations = document != null && document.mtoolkitBindingFormatVersion == 0
        ? ResolveLegacyMigrations()
        : new List<ResolvedMigration>();
      string previousJson = CaptureBindings();
      var previousBindings = new Dictionary<InputAction, BindingSnapshot[]>();
      foreach (InputActionMap map in inputActionAsset.actionMaps)
        foreach (InputAction action in map.actions)
        {
          var bindings = new BindingSnapshot[action.bindings.Count];
          for (int i = 0; i < bindings.Length; i++) bindings[i] = new BindingSnapshot(action.bindings[i]);
          previousBindings[action] = bindings;
        }

      restoringBindings = true;
      try
      {
        try
        {
          inputActionAsset.LoadBindingOverridesFromJson(json);
          ApplyLegacyMigrations(document, migrations);
        }
        catch
        {
          // Unity clears existing overrides before loading. Migration failures
          // must also restore the complete previous override transaction.
          inputActionAsset.LoadBindingOverridesFromJson(previousJson);
          throw;
        }

        foreach (var entry in previousBindings)
          for (int i = 0; i < entry.Value.Length; i++)
          {
            string path = entry.Key.bindings[i].effectivePath;
            if (entry.Value[i].Changed(entry.Key.bindings[i])) rebinderService.OnBindingChanged.OnNext((entry.Key, i, path));
          }
      }
      finally { restoringBindings = false; }
    }
  }
}
