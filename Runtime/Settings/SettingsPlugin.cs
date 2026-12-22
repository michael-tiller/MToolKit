using System;
using System.Collections.Generic;
using MToolKit.Runtime.Core.Abstractions;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Installer;
using MToolKit.Runtime.Settings.Ini;
using MToolKit.Runtime.Settings.Interfaces;
using MToolKit.Runtime.Settings.Input;
using Serilog;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;

namespace MToolKit.Runtime.Settings
{
  public class SettingsPlugin : DomainPlugin<SettingsSystem, ISettingsSystem>
  {
    [SerializeField]
    private InputActionAsset inputActionAsset;

    [SerializeField]
    private InputBindingMigrationProfile legacyBindingMigrationProfile;

    [SerializeField]
    private InputContextProfile[] inputContextProfiles = Array.Empty<InputContextProfile>();

    [SerializeField]
    private InputCoexistenceCatalog inputCoexistenceCatalog;

    [ShowInInspector]
    [ReadOnly]
    private SettingsSystem settingsSystem => GetService();

    /// <summary>
    ///   Required services for dependency validation.
    /// </summary>
    public override IEnumerable<Type> RequiredServices => Array.Empty<Type>();

    /// <summary>
    ///   Optional services for dependency validation.
    /// </summary>
    public override IEnumerable<Type> OptionalServices => new[] { typeof(IIniService), typeof(IInputActionSource), typeof(InputRebinderService) };

    protected override SettingsSystem CreateService(IObjectResolver resolver)
    {
      var executionAsset = ResolveExecutionAsset(resolver);
      var migrations = legacyBindingMigrationProfile != null
        ? legacyBindingMigrationProfile.ResolveFor(inputActionAsset)
        : null;

      IIniService iniService = null;
      try
      {
        iniService = resolver.Resolve<IIniService>();
      }
      catch (VContainerException)
      {
        log.ForGameObject(gameObject).ForMethod().Verbose("IIniService not available, SettingsSystem will work without INI integration");
      }

      resolver.TryResolve(out IInputActionSource inputSource);
      bool ownsRebinder = !resolver.TryResolve(out InputRebinderService inputRebinderService) || inputRebinderService == null;
      if (ownsRebinder) inputRebinderService = new InputRebinderService(inputSource);
      else if (!ReferenceEquals(inputRebinderService.ActionSource, inputSource))
        throw new InvalidOperationException("The shared rebinder must use the settings execution source.");

      var policies = new List<IDisposable>();
      try
      {
        if (inputCoexistenceCatalog != null)
        {
          if (inputSource == null)
            throw new InvalidOperationException("An input execution source is required for the coexistence catalog.");
          policies.Add(inputRebinderService.RegisterConflictPolicy(
            new AuthoredInputConflictPolicy(inputSource, inputCoexistenceCatalog)));
        }
        if (inputContextProfiles != null)
          foreach (var profile in inputContextProfiles)
          {
            if (profile == null || inputSource == null || !profile.TryResolveAll(inputSource, out var bindings))
              throw new InvalidOperationException("A settings input profile could not be resolved against the execution source.");
            foreach (var binding in bindings)
              if (ContainsAction(executionAsset, binding.Action))
                policies.Add(inputRebinderService.RegisterBindingPolicy(binding.Action, binding.Policy));
          }
        SettingsSystem instance = new(inputRebinderService, iniService, executionAsset, migrations, policies, ownsRebinder);
        log.ForGameObject(gameObject).ForMethod().Verbose("Created SettingsSystem instance with HashCode: {HashCode}", instance.GetHashCode());
        return instance;
      }
      catch
      {
        foreach (var policy in policies) policy.Dispose();
        if (ownsRebinder) inputRebinderService.Dispose();
        throw;
      }
    }

    private static bool ContainsAction(InputActionAsset asset, InputAction action)
    {
      if (asset == null || action == null) return false;
      foreach (var map in asset.actionMaps)
        foreach (var candidate in map.actions)
          if (ReferenceEquals(candidate, action)) return true;
      return false;
    }

    private InputActionAsset ResolveExecutionAsset(IObjectResolver resolver)
    {
      if (!resolver.TryResolve(out IInputActionSource source) || source == null)
      {
        if (legacyBindingMigrationProfile != null)
          throw new InvalidOperationException("An initialized input execution source is required for a binding migration profile.");
        return inputActionAsset; // Preserve standalone package consumers without a profile.
      }
      var runtime = source.RuntimeActions;
      if (runtime == null)
        throw new InvalidOperationException("The input execution source must be initialized before settings are constructed.");
      if (inputActionAsset == null || ReferenceEquals(inputActionAsset, runtime)) return inputActionAsset;

      // Exact action-object resolution determines ownership; equal GUIDs alone do not.
      bool owned = false;
      foreach (var map in inputActionAsset.actionMaps)
        foreach (var action in map.actions)
          if (!ReferenceEquals(source.ResolveRuntimeAction(action), action)) owned = true;
      if (!owned) return inputActionAsset;

      foreach (var map in inputActionAsset.actionMaps)
        foreach (var action in map.actions)
          if (!ReferenceEquals(source.ResolveRuntimeAction(action), runtime.FindAction(action.id)))
            throw new InvalidOperationException("The input execution asset does not match its authored source.");
      return runtime;
    }

    /// <summary>
    ///   Gets the service, ensuring it's properly resolved for this instance.
    ///   This ensures the Inspector shows the correct service even if this instance
    ///   wasn't properly initialized during the normal flow.
    /// </summary>
    private SettingsSystem GetService()
    {
      // If this instance has a service, return it
      if (service != null)
        return service;

      // Try to resolve the service from the container if this instance doesn't have one
      // This can happen if the scene instance wasn't properly initialized
      try
      {
        // Find the GlobalInstaller to get access to the container
        GlobalInstaller globalInstaller = FindFirstObjectByType<GlobalInstaller>();
        if (globalInstaller != null)
        {
          // Try to resolve the service from the container
          IObjectResolver resolver = globalInstaller.Container.Resolve<IObjectResolver>();
          if (resolver.Resolve<ISettingsSystem>() is SettingsSystem resolvedService)
          {
            // Cache it for future use
            service = resolvedService;
            return resolvedService;
          }
        }
      }
      catch (Exception ex)
      {
        log.ForGameObject(gameObject).ForMethod().Warning(ex, "Failed to resolve SettingsSystem from container: {Message}", ex.Message);
      }

      // Fallback to null if we can't resolve
      return null;
    }
  }
}
