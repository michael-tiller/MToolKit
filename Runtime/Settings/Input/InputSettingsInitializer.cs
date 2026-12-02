using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Components;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Settings.Interfaces;
using MToolKit.Runtime.Settings.UI.Abstract;
using Serilog;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;

namespace MToolKit.Runtime.Settings.Input
{
  public class InputSettingsInitializer : AbstractSettingsInitializer
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<InputSettingsInitializer>().ForFeature("Settings.Input"));
    private static ILogger log => logLazy.Value ?? Logger.None;

    [SerializeField]
    [Required]
    private KeybindListElement keybindListElementPrefab;

    [SerializeField]
    [Required]
    private BindingComponentElement bindingComponentElementPrefab;

    [SerializeField]
    [Required]
    private Transform keybindContainer;

    [SerializeField]
    [Required]
    private InputActionAsset inputActionAsset;

    [SerializeField]
    [Tooltip("Optional standalone configuration when no IInputPromptService is registered in VContainer.")]
    private InputPromptSettings inputPromptSettings;

    private readonly List<BindingComponentElement> bindingComponentElements = new();

    private readonly List<KeybindListElement> keybindListElements = new();
    private InputRebinderService inputRebinderService;
    private bool ownsRebinder;
    private IInputPromptService inputPrompts;
    private InputPromptService ownedPrompts;
    private readonly List<InputActionReference> ownedActionReferences = new();

    [Inject]
    private ISettingsSystem settingsController;

    [Inject]
    private void BindInputPrompts(IObjectResolver resolver)
    {
      resolver.TryResolve<IInputPromptService>(out inputPrompts);
    }

    public override UniTask ConfigureAsync()
    {
      if (inputActionAsset == null)
      {
        log.ForGameObject(gameObject).ForMethod().Warning("InputActionAsset is not assigned");
        return UniTask.CompletedTask;
      }

      ClearElements();
      DisposeOwnedServices();

      // Borrow only when every configured action resolves by object membership to
      // the settings transaction. Equal GUIDs in a foreign asset are insufficient.
      var transaction = settingsController?.InputSettings;
      var source = transaction?.RebinderService?.ActionSource;
      var executionAsset = transaction?.InputActions;
      bool useTransaction = BelongsToTransaction(inputActionAsset, executionAsset, source);
      var displayAsset = useTransaction ? executionAsset : inputActionAsset;
      inputRebinderService = useTransaction ? transaction.RebinderService : new InputRebinderService();
      ownsRebinder = !useTransaction;
      if (inputPrompts == null)
        ownedPrompts = new InputPromptService(inputPromptSettings, bindingChanges: inputRebinderService,
          actions: displayAsset);
      var prompts = ownedPrompts ?? inputPrompts;
      // Log control schemes for debugging
      List<string> controlSchemes = CompositeBindingHelper.GetControlSchemeNames(displayAsset);
      log.ForGameObject(gameObject).ForMethod().Verbose("Available control schemes: {ControlSchemes}", string.Join(", ", controlSchemes));

      // Register all actions from the input action asset
      foreach (InputActionMap actionMap in displayAsset.actionMaps)
        foreach (InputAction action in actionMap.actions)
        {
          if (action.name == "Look") continue;
          inputRebinderService.RegisterAction(action);
          log.ForGameObject(gameObject).ForMethod().Verbose("Registered action {ActionName} from {ActionMap}", action.name, actionMap.name);
        }

      // Create keybind elements for each registered action
      foreach (InputActionMap actionMap in displayAsset.actionMaps)
      foreach (InputAction action in actionMap.actions)
      {
        if (action.name == "Look") continue;
        // Check if this action has bindings that should be grouped by logical name
        if (CompositeBindingHelper.HasGroupableBindings(action))
        {
          // Create individual components for grouped bindings
          List<CompositeBindingHelper.BindingComponent> components = CompositeBindingHelper.GetGroupedBindingComponents(action);

          foreach (CompositeBindingHelper.BindingComponent component in components)
          {
            BindingComponentElement element = Instantiate(bindingComponentElementPrefab, keybindContainer);
            element.gameObject.SetActive(true);
            bindingComponentElements.Add(element);

            element.Initialize(component, inputRebinderService, prompts);
            log.ForGameObject(gameObject).ForMethod().Verbose("Created binding component element for {ActionName}.{ComponentName}",
              action.name, component.DisplayName);
          }
        }
        else
        {
          // Create regular keybind element for actions without groupable bindings
          KeybindListElement element = Instantiate(keybindListElementPrefab, keybindContainer);
          element.gameObject.SetActive(true);
          keybindListElements.Add(element);

          // Use the explicit asset overload: map.asset can be null in serialized assets.
          var reference = ScriptableObject.CreateInstance<InputActionReference>();
          try
          {
            reference.Set(displayAsset, actionMap.id.ToString(), action.id.ToString());
            if (!ReferenceEquals(reference.action, action))
              throw new InvalidOperationException("Input action reference resolved a different object.");
            ownedActionReferences.Add(reference);
            element.Initialize(reference, inputRebinderService, prompts);
          }
          catch
          {
            DestroyImmediate(reference);
            throw;
          }
        }
      }

      log.ForGameObject(gameObject).ForMethod().Information(
        "Configured {KeybindCount} keybind elements and {ComponentCount} binding component elements from {ActionMaps} action maps",
        keybindListElements.Count, bindingComponentElements.Count, displayAsset.actionMaps.Count);
      return UniTask.CompletedTask;
    }

    private static bool BelongsToTransaction(InputActionAsset configured, InputActionAsset transaction,
      IInputActionSource source)
    {
      if (configured == null || transaction == null) return false;
      if (ReferenceEquals(configured, transaction)) return true;
      if (source == null) return false;
      int count = 0;
      foreach (var map in configured.actionMaps)
        foreach (var action in map.actions)
        {
          count++;
          var resolved = source.ResolveRuntimeAction(action);
          bool contained = false;
          foreach (var transactionMap in transaction.actionMaps)
            foreach (var candidate in transactionMap.actions)
              if (ReferenceEquals(candidate, resolved)) contained = true;
          if (!contained) return false;
        }
      if (count == 0) return false;
      int transactionCount = 0;
      foreach (var map in transaction.actionMaps) transactionCount += map.actions.Count;
      return count == transactionCount;
    }
    private void ClearElements()
    {
      foreach (var element in keybindListElements)
        if (element != null) DestroyImmediate(element.gameObject);
      keybindListElements.Clear();
      foreach (var element in bindingComponentElements)
        if (element != null) DestroyImmediate(element.gameObject);
      bindingComponentElements.Clear();
      ReleaseActionReferences();
    }

    private void ReleaseActionReferences()
    {
      foreach (var reference in ownedActionReferences)
        if (reference != null) DestroyImmediate(reference);
      ownedActionReferences.Clear();
    }

    private void DisposeOwnedServices()
    {
      ownedPrompts?.Dispose();
      ownedPrompts = null;
      if (ownsRebinder) inputRebinderService?.Dispose();
      ownsRebinder = false;
      inputRebinderService = null;
    }

    private void OnDestroy()
    {
      ClearElements();
      DisposeOwnedServices();
    }
  }
}
