using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Bootstrapper.Interfaces;
using MToolKit.Runtime.Core.Singletons;
using MToolKit.Runtime.ErrorSystem.Messages;
using MToolKit.Runtime.Installer;
using MToolKit.Runtime.Localization;
using MToolKit.Runtime.MessageBus;
using MToolKit.Runtime.Slog;
using MToolKit.Runtime.Settings.Interfaces;
using MToolKit.Runtime.UI.Scaling;
using R3;
using Serilog;
using Sirenix.OdinInspector;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;
using VContainer;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;
#if ENABLE_INPUT_SYSTEM
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

#endif

namespace MToolKit.Runtime.Bootstrapper
{
  public class Bootstrapper : MonoBehaviour
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext(typeof(Bootstrapper)).ForFeature("Bootstrapper"));

    private static ILogger log => logLazy.Value ?? Logger.None;

    [SerializeField]
    [Required]
    private Slider progressBar;

    [SerializeField]
    [Required]
    private TextMeshProUGUI progressText;

#if ENABLE_INPUT_SYSTEM
    [SerializeField]
    private InputActionAsset inputActionAsset;
#endif

    [FormerlySerializedAs("PressAnyKeyText")]
    [SerializeField]
    private LocalizedString pressAnyKeyText;

    [FormerlySerializedAs("LoadingText")]
    [SerializeField]
    private LocalizedString loadingText;

    [FormerlySerializedAs("ErrorText")]
    [SerializeField]
    private LocalizedString errorText;

    [FormerlySerializedAs("PreparingText")]
    [SerializeField]
    private LocalizedString preparingText;

    public readonly ReactiveProperty<bool> IsBootstrapped = new();
    public readonly ReactiveProperty<bool> IsLoading = new();
#if ENABLE_INPUT_SYSTEM
    private InputAction anyKeyAction;
    private IDisposable anyKeyEnablement;
    private IDisposable inputSourceObservation;
    private IInputActionSource boundSource;
    private HeldTransitionFence transitionFence;
    private static readonly Dictionary<InputAction, StandaloneOwnership> standaloneOwnership = new();
#endif
    private IDisposable bootstrapDisposable;
    private bool isPreloadingDependencies;

    // New properties for dependency preloading
    private bool nonUIDependenciesReady;
    private DateTime now;
    private bool userReadyToProceed;


    private void Start()
    {
      log.ForGameObject(gameObject).ForMethod().Verbose("Begin bootstrapper");
      ConfigureUiScale();
      // Intentionally NOT DontDestroyOnLoad: the target scene loads as Single,
      // so the bootstrapper is disposed with its own scene at the transition.
      progressBar.gameObject.SetActive(false);

      // Initialize input system if available
#if ENABLE_INPUT_SYSTEM
      InitializeInputSystem();
#endif

      // Wait for localization first, then start the bootstrapper process
      WaitForLocalizationAndStartAsync().Forget();
    }

    private void ConfigureUiScale()
    {
      var installer = GlobalInstaller.Instance;
      if (installer != null && installer.Container != null && installer.Container.TryResolve<ISettingsSystem>(out var settings))
        UserUiScaleCanvas.AttachToRoot(progressText, settings.GraphicsSettings.UiScale);
    }

    private void LateUpdate()
    {
      // Poll the enabled backend when no AnyKey action is configured.
#if ENABLE_INPUT_SYSTEM
      if (anyKeyAction == null && !userReadyToProceed &&
          (Keyboard.current?.anyKey.isPressed == true ||
           Mouse.current?.leftButton.isPressed == true ||
           Mouse.current?.rightButton.isPressed == true ||
           Mouse.current?.middleButton.isPressed == true))
#else
      if (Input.anyKey && !userReadyToProceed)
#endif
      {
        log.ForMethod().Verbose("Using input fallback");
        userReadyToProceed = true;
        CheckIfReadyToLoad();
      }
    }

    private void OnDestroy()
    {
      log.ForMethod().Verbose("Disposing of bootstrapper");
      bootstrapDisposable?.Dispose();

      // Clean up input system
#if ENABLE_INPUT_SYSTEM
      inputSourceObservation?.Dispose();
      inputSourceObservation = null;
      if (anyKeyAction != null)
      {
        anyKeyAction.performed -= OnAnyKeyPressed;
        anyKeyAction = null;
      }
      anyKeyEnablement?.Dispose();
      anyKeyEnablement = null;
      boundSource = null;
      transitionFence?.Dispose();
      transitionFence = null;
#endif
    }

#if ENABLE_INPUT_SYSTEM
    private void InitializeInputSystem()
    {
      inputSourceObservation ??= InputActionSourceAvailability.Observe(OnInputSourceAvailable);
      IInputActionSource source = null;
      var installer = GlobalInstaller.Instance;
      if (installer != null && installer.Container != null)
        installer.Container.TryResolve(out source);
      InitializeInputWithSource(source);
    }

    private void OnInputSourceAvailable(IInputActionSource source)
    {
      if (this == null || inputActionAsset == null) return;
      if (anyKeyAction == null)
      {
        if (source != null) InitializeInputWithSource(source);
        return;
      }

      var authored = inputActionAsset.FindActionMap("UI")?.FindAction("AnyKey");
      if (authored == null) return;
      InputAction target;
      if (source == null)
      {
        if (boundSource == null) return;
        target = authored;
      }
      else
      {
        target = source.ResolveRuntimeAction(authored);
        if (!ContainsAction(source.RuntimeActions, target)) return;
        if (ReferenceEquals(source, boundSource) && ReferenceEquals(target, anyKeyAction)) return;
      }

      transitionFence ??= new HeldTransitionFence();
      transitionFence.AddHeld(anyKeyAction);
      transitionFence.AddHeld(target);
      IDisposable nextLease = null;
      bool subscribed = false;
      try
      {
        nextLease = source is IInputOwnershipSource owned
          ? owned.Ownership.AcquireActionEnablement(target)
          : AcquireStandaloneEnablement(target);
        bool changed = !ReferenceEquals(target, anyKeyAction);
        if (changed)
        {
          target.performed += OnAnyKeyPressed;
          subscribed = true;
          anyKeyAction.performed -= OnAnyKeyPressed;
        }
        var previous = anyKeyEnablement;
        anyKeyAction = target;
        anyKeyEnablement = nextLease;
        boundSource = source;
        nextLease = null;
        subscribed = false;
        previous?.Dispose();
      }
      catch
      {
        if (subscribed) target.performed -= OnAnyKeyPressed;
        nextLease?.Dispose();
        throw;
      }
    }

    private void InitializeInputWithSource(IInputActionSource source)
    {
      if (anyKeyAction != null) return;
      if (inputActionAsset == null)
      {
        log.ForMethod().Warning("InputActionAsset not assigned, falling back to device polling");
        return;
      }

      try
      {
        InputActionMap uiActionMap = inputActionAsset.FindActionMap("UI");
        if (uiActionMap != null)
        {
          anyKeyAction = uiActionMap.FindAction("AnyKey");
          if (anyKeyAction != null)
          {
            anyKeyAction = source?.ResolveRuntimeAction(anyKeyAction) ?? anyKeyAction;
            anyKeyAction.performed += OnAnyKeyPressed;
            if (source is IInputOwnershipSource owned && ContainsAction(source.RuntimeActions, anyKeyAction))
            {
              anyKeyEnablement = owned.Ownership.AcquireActionEnablement(anyKeyAction);
              boundSource = source;
            }
            else
              anyKeyEnablement = AcquireStandaloneEnablement(anyKeyAction);
            log.ForMethod().Verbose("Input System initialized successfully");
          }
          else
          {
            log.ForMethod().Warning("AnyKey action not found in UI action map");
          }
        }
        else
        {
          log.ForMethod().Warning("UI action map not found in InputActionAsset");
        }
      }
      catch (Exception ex)
      {
        if (anyKeyAction != null) anyKeyAction.performed -= OnAnyKeyPressed;
        anyKeyAction = null;
        anyKeyEnablement?.Dispose();
        anyKeyEnablement = null;
        log.ForMethod().Error(ex, "Failed to initialize Input System, falling back to device polling");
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

    // Only real neutral state events retire held controls. Device cancellation is not a release.
    private sealed class HeldTransitionFence : IDisposable
    {
      private readonly HashSet<ButtonControl> held = new();
      private bool listening;

      internal void AddHeld(InputAction action)
      {
        if (action == null) return;
        foreach (var control in action.controls)
          if (control is ButtonControl button && button.isPressed) held.Add(button);
        if (held.Count > 0 && !listening)
        { InputState.onChange += OnStateChange; listening = true; }
      }

      internal bool Blocks(InputControl control)
      {
        foreach (var item in held)
          if (IsSameOrAncestor(item, control) || IsSameOrAncestor(control, item)) return true;
        return false;
      }

      private static bool IsSameOrAncestor(InputControl ancestor, InputControl control)
      {
        for (var item = control; item != null; item = item.parent)
          if (ReferenceEquals(item, ancestor)) return true;
        return false;
      }

      private void OnStateChange(InputDevice device, InputEventPtr eventPtr)
      {
        if (!eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())) return;
        foreach (var button in new List<ButtonControl>(held))
          if (ReferenceEquals(button.device, device) && button.ReadValueFromEvent(eventPtr, out var value) &&
              value <= 0 && !button.isPressed) held.Remove(button);
        if (held.Count == 0 && listening) { InputState.onChange -= OnStateChange; listening = false; }
      }

      public void Dispose()
      {
        if (listening) InputState.onChange -= OnStateChange;
        listening = false;
        held.Clear();
      }
    }

    private static IDisposable AcquireStandaloneEnablement(InputAction action)
    {
      if (!standaloneOwnership.TryGetValue(action, out var owner))
      {
        owner = new StandaloneOwnership();
        standaloneOwnership.Add(action, owner);
      }
      try
      {
        var lease = owner.Service.AcquireActionEnablement(action);
        owner.Count++;
        return new StandaloneLease(action, owner, lease);
      }
      catch
      {
        if (owner.Count == 0)
        {
          standaloneOwnership.Remove(action);
          owner.Service.Dispose();
        }
        throw;
      }
    }

    private sealed class StandaloneOwnership
    {
      internal readonly InputOwnershipService Service = new();
      internal int Count;
    }

    private sealed class StandaloneLease : IDisposable
    {
      private InputAction action;
      private StandaloneOwnership owner;
      private IDisposable lease;

      internal StandaloneLease(InputAction action, StandaloneOwnership owner, IDisposable lease)
      { this.action = action; this.owner = owner; this.lease = lease; }

      public void Dispose()
      {
        var current = owner;
        if (current == null) return;
        owner = null;
        try { lease.Dispose(); }
        finally
        {
          lease = null;
          if (--current.Count == 0)
          {
            standaloneOwnership.Remove(action);
            current.Service.Dispose();
          }
          action = null;
        }
      }
    }
#endif

    private async UniTask WaitForLocalizationAndStartAsync()
    {
      log.ForMethod().Verbose("Waiting for localization system to be ready");

      // Show preparing text while waiting
      progressText.SetText(GetLocalizedTextSafely(preparingText, "Preparing..."));

      // Wait for localization system to be ready
      GlobalLocalizationService localizationSystem = GlobalLocalizationService.Instance;
      if (localizationSystem != null)
      {
        if (!localizationSystem.IsInitialized)
        {
          log.ForMethod().Verbose("Waiting for LocalizationSystem to initialize");
          await UniTask.WaitUntil(() => localizationSystem.IsInitialized);
          log.ForMethod().Verbose("LocalizationSystem initialized successfully");
        }
        else
        {
          log.ForMethod().Verbose("LocalizationSystem already initialized");
        }
      }
      else
      {
        log.ForMethod().Warning("LocalizationSystem instance not found, proceeding anyway");
      }

      // Now that localization is ready, start the normal bootstrapper process
      log.ForMethod().Verbose("Localization ready, starting bootstrapper process");

      // Start preloading non-UI dependencies
      PreloadNonUIDependenciesAsync().Forget();

      // Get AutoLoad setting from GlobalConstants config
      bool autoLoad = GlobalConstantsHelper.Instance?.GlobalConstantsConfig?.AutoLoad ?? false;

      if (autoLoad)
      {
        userReadyToProceed = true;
        CheckIfReadyToLoad();
      }
      else
      {
        progressText.SetText(GetLocalizedTextSafely(pressAnyKeyText, "Press any key to continue..."));
      }
    }

    private async UniTask PreloadNonUIDependenciesAsync()
    {
      if (isPreloadingDependencies)
      {
        log.ForMethod().Verbose("Non-UI dependencies already preloading, ignoring request");
        return;
      }

      isPreloadingDependencies = true;
      log.ForMethod().Verbose("Starting non-UI dependency preloading");

      try
      {
        // Wait for non-UI required dependencies with timeout
        float timeout = GlobalConstantsHelper.Instance?.GlobalConstantsConfig?.BootstrapperTimeout ?? 5f;
        try
        {
          await WaitForNonUIRequiredDependenciesAsync().Timeout(TimeSpan.FromSeconds(timeout));
        }
        catch (TimeoutException)
        {
          log.ForMethod().Error("Non-UI required dependencies failed to initialize within {0} seconds", timeout);
          throw new Exception($"Non-UI required dependencies failed to initialize within {timeout} seconds");
        }

        nonUIDependenciesReady = true;
        ConfigureUiScale();
        log.ForMethod().Verbose("Non-UI dependencies preloaded successfully");
        CheckIfReadyToLoad();
      }
      catch (Exception e)
      {
        log.ForMethod().Error(e, "Failed to preload non-UI dependencies - treating as hard fault");
        ForceQuit();
      }
    }

    private void CheckIfReadyToLoad()
    {
      if (nonUIDependenciesReady && userReadyToProceed && !IsLoading.Value)
        LoadScene();
      else if (userReadyToProceed && !nonUIDependenciesReady)
        // User is ready but non-UI dependencies aren't - show preparing text
        progressText.SetText(GetLocalizedTextSafely(preparingText, "Preparing..."));
    }

    private void LoadScene()
    {
      if (IsLoading.Value)
      {
        log.ForMethod().Verbose("Scene load already in progress, ignoring request");
        return;
      }

      progressText.SetText(GetLocalizedTextSafely(loadingText, "Loading..."));
      now = DateTime.Now;
      IsLoading.Value = true;
      bootstrapDisposable = IsBootstrapped.Subscribe(OnBootstrapValueChangedHandler);

      // Get timeout from GlobalConstants config
      float timeout = GlobalConstantsHelper.Instance?.GlobalConstantsConfig?.BootstrapperTimeout ?? 5f;

      // Load manifest-driven content (scenes are loaded via IGameLoader from manifest.json)
      LoadSceneWithTimeout(timeout).Forget();
    }

    private void OnBootstrapValueChangedHandler(bool bootstrap)
    {
      if (bootstrap)
        OnBootstrappedAsync().Forget();
    }

    private async UniTask OnBootstrappedAsync()
    {
      // The Single-mode scene load normally destroys the bootstrapper with its
      // scene before this continuation runs; the destroy below is a fallback for
      // environments where no scene actually loaded (e.g. tests).
      if (this == null)
        return;

      progressBar.gameObject.SetActive(true);
      progressBar.value = 1.0f;
      progressText.SetText(string.Empty);

      // Delay slightly to show completion UI
      await UniTask.Delay(500);

      if (this == null)
        return;

#if UNITY_EDITOR
      if (!Application.isPlaying)
        DestroyImmediate(gameObject);
      else
        Destroy(gameObject);
#else
      Destroy(gameObject);
#endif
    }

#if ENABLE_INPUT_SYSTEM
    private void OnAnyKeyPressed(InputAction.CallbackContext context)
    {
      if (transitionFence != null && transitionFence.Blocks(context.control)) return;
      if (!userReadyToProceed)
      {
        log.ForMethod().Debug("AnyKey input received, user ready to proceed");
        userReadyToProceed = true;
        CheckIfReadyToLoad();
      }
    }
#endif

    public void OnBackgroundClicked()
    {
      userReadyToProceed = true;
      CheckIfReadyToLoad();
    }

    private async UniTask LoadSceneWithTimeout(float timeout = 10f)
    {
      try
      {
        log.ForGameObject(gameObject).ForMethod().Verbose("Starting manifest-driven content load");

        // Non-UI dependencies should already be loaded, now load UI-affecting dependencies
        if (!nonUIDependenciesReady)
        {
          log.ForMethod().Warning("Non-UI dependencies not ready, waiting for them now");
          try
          {
            await WaitForNonUIRequiredDependenciesAsync().Timeout(TimeSpan.FromSeconds(timeout));
          }
          catch (TimeoutException)
          {
            log.ForMethod().Error("Non-UI dependencies failed to initialize within {0} seconds - treating as hard fault", timeout);
            ForceQuit();
            return;
          }
        }

        // UI-affecting dependencies (like NavigationPlugin) are now loaded after scene transition
        // by GlobalInstaller.OnSceneLoaded() to avoid interfering with bootstrapper
        log.ForMethod().Verbose("Skipping UI dependencies - will be loaded after scene transition");

        // Load game assets using IGameLoader
        await LoadGameAssetsAsync(timeout);

        // Handle optional dependencies with timeout (continue on failure)
        try
        {
          await WaitForOptionalDependencies().Timeout(TimeSpan.FromSeconds(timeout));
        }
        catch (TimeoutException)
        {
          log.ForMethod().Warning("Optional dependencies did not initialize in time, continuing anyway");
        }

        log.ForMethod().Information("Bootstrap completed in {0}ms", DateTime.Now.Subtract(now).TotalMilliseconds.ToString("F3"));
        IsBootstrapped.Value = true;
      }
      catch (Exception e)
      {
        log.ForMethod().Error(e, "Required dependency failed or error loading manifest content - treating as hard fault");
        ForceQuit();
        throw; // Re-throw the exception for required dependency failures
      }
    }

    /// <summary>
    ///   Loads game assets using IGameLoader from the DI container.
    /// </summary>
    private async UniTask LoadGameAssetsAsync(float timeout)
    {
      try
      {
        log.ForMethod().Verbose("Loading game assets using IGameLoader");

        // Get GlobalInstaller instance and its container
        GlobalInstaller globalInstaller = GlobalInstaller.Instance;
        if (globalInstaller == null)
        {
          log.ForMethod().Warning("GlobalInstaller not found, skipping game asset loading");
          return;
        }

        // Resolve IGameLoader from the container
        IGameLoader gameLoader = globalInstaller.Container.Resolve<IGameLoader>();
        log.ForMethod().Verbose("Resolved IGameLoader: {Type}, calling LoadGameAsync with timeout: {Timeout}s", gameLoader.GetType().Name, timeout);

        // Load game assets with timeout
        await gameLoader.LoadGameAsync().Timeout(TimeSpan.FromSeconds(timeout));

        log.ForMethod().Verbose("Game assets loaded successfully");
      }
      catch (TimeoutException ex)
      {
        log.ForMethod().Error(ex, "Game asset loading timed out after {0} seconds", timeout);
        // Don't throw - allow bootstrapper to continue
      }
      catch (Exception ex)
      {
        log.ForMethod().Error(ex, "Failed to load game assets");
        // Don't throw - allow bootstrapper to continue
      }
    }

    /// <summary>
    ///   Safely gets localized text with fallback
    /// </summary>
    private string GetLocalizedTextSafely(LocalizedString localizedString, string fallback)
    {
      try
      {
        return localizedString.GetLocalizedString();
      }
      catch (Exception ex)
      {
        log.ForMethod().Warning(ex, "Failed to get localized text, using fallback: {0}", fallback);
        return fallback;
      }
    }

    private void ForceLoad(int sceneIndex)
    {
      IsLoading.Value = false;

      // Check if scene index is valid
      if (sceneIndex < 0 || sceneIndex >= SceneManager.sceneCountInBuildSettings)
      {
        log.ForMethod().Warning("Invalid scene index: {0}, calling ForceQuit", sceneIndex);
        ForceQuit();
        return;
      }

      log.ForMethod().Verbose("Force loading scene {0}", sceneIndex);
      progressText.SetText(GetLocalizedTextSafely(loadingText, "Loading..."));
    }

    private void ForceQuit()
    {
      log.ForMethod().Information("Halting execution due to fatal error.");
      // May run after the scene swap already destroyed this object.
      if (this != null)
        progressText.SetText(GetLocalizedTextSafely(errorText, "Error occurred"));
      IsLoading.Value = false;

      // Route fatal error through ErrorSystem if available
      try
      {
        var publisher = GlobalAsyncMessageBroker.GetPublisher<ErrorRequestMessage>();
        publisher?.Publish(new ErrorRequestMessage("Application startup failed. Please check logs for details.", fatal: true));
      }
      catch (Exception ex)
      {
        // ErrorSystem may not be initialized yet during bootstrapper failures
        log.ForMethod().Warning(ex, "Failed to route error through ErrorSystem (may not be initialized)");
      }

      // Don't actually quit during tests - just log the error
#if UNITY_INCLUDE_TESTS
      log.ForMethod().Warning("ForceQuit called during test - not actually quitting");
#else
#if UNITY_EDITOR
      EditorApplication.isPlaying = false;
#else
      Application.Quit();
#endif
#endif
    }

    private async UniTask WaitForDependencies()
    {
      log.ForMethod().Verbose("Waiting for dependencies to initialize");

      // Wait for non-UI required dependencies
      await WaitForNonUIRequiredDependenciesAsync();

      // Wait for UI required dependencies
      await WaitForUIRequiredDependenciesAsync();

      // Wait for optional dependencies
      await WaitForOptionalDependencies();

      log.ForMethod().Verbose("All dependencies initialized");
    }

    private async UniTask WaitForNonUIRequiredDependenciesAsync()
    {
      log.ForMethod().Verbose("Checking non-UI required dependencies");

      // Wait for GlobalConstants to initialize (non-UI dependency)
      GlobalConstants globalConstants = GlobalConstants.Instance;
      if (globalConstants == null || !globalConstants.IsInitialized)
      {
        log.ForMethod().Verbose("Waiting for GlobalConstants to initialize");
        await UniTask.WaitUntil(() =>
        {
          GlobalConstants gc = GlobalConstants.Instance;
          return gc != null && gc.IsInitialized;
        });
        log.ForMethod().Verbose("GlobalConstants initialized successfully");
      }
      else
      {
        log.ForMethod().Verbose("GlobalConstants already initialized");
      }

      // Wait for SlogLoader to initialize (non-UI dependency)
      if (!SlogLoader.IsInitialized)
      {
        await UniTask.WaitUntil(() =>
        {
          // Only check for FlushSlogOnQuit if SlogLoader is not yet initialized
          if (SlogLoader.IsInitialized)
            return true;

          FlushSlogOnQuit flushObject = FindFirstObjectByType<FlushSlogOnQuit>();
          return flushObject != null && SlogLoader.IsInitialized;
        });

        log.ForMethod().Verbose("Slog initialized successfully");
      }
      else
      {
        log.ForMethod().Verbose("Slog already initialized");
      }

      // LocalizationSystem is already initialized before this method is called
      log.ForMethod().Verbose("Passed non-UI required dependencies");

      // Explicitly return completed task
      await UniTask.CompletedTask;
    }

    private async UniTask WaitForUIRequiredDependenciesAsync()
    {
      log.ForMethod().Verbose("Checking UI-required dependencies");

      // NavigationPlugin is not needed in the bootstrapper scene
      // It will be loaded in the target scene after transition
      // Skip all UI-affecting dependencies during bootstrapper phase

      log.ForMethod().Verbose("Skipping UI dependencies during bootstrapper phase - will load in target scene");

      // Explicitly return completed task
      await UniTask.CompletedTask;
    }

    private UniTask WaitForOptionalDependencies()
    {
      log.ForMethod().Verbose("Checking optional dependencies");

      log.ForMethod().Verbose("Passed optional dependencies");

      return UniTask.CompletedTask;
    }
  }
}
