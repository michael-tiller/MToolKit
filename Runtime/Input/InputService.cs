using System;
using System.Linq;
using MToolKit.Runtime.Input.Interfaces;
using MToolKit.Runtime.Input.Prompts;
using Serilog;
using Serilog.Core;
using ILogger = Serilog.ILogger;
using Object = UnityEngine.Object;
using Vector2 = UnityEngine.Vector2;
using UnityEngine.InputSystem;
using VContainer;

namespace MToolKit.Runtime.Input
{
  /// <summary>
  ///   Concrete implementation of IInputService using Unity's Input System
  /// </summary>
  public class InputService : IInputService, IInputActionSource, IInputOwnershipSource, IDisposable
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<InputService>().ForFeature("Core.Services.InputService"));
    private static ILogger log => logLazy.Value ?? Logger.None;

    public event Action OnPausePressed;
    public event Action OnAnyKeyPressed;
    internal event Action<InputService> Disposed;

    private InputActionAsset sourceInputActionAsset;
    /// <summary>Ownership for this service's execution asset and its consumers.</summary>
    public InputOwnershipService Ownership { get; } = new InputOwnershipService();
    public InputActionAsset RuntimeActions => inputActionAsset as InputActionAsset;

    /// <summary>Map authored references into this service's clone; foreign execution actions retain their identity.</summary>
    public InputAction ResolveRuntimeAction(InputAction action)
    {
      var source = sourceInputActionAsset;
      var runtime = RuntimeActions;
      if (action == null || source == null || runtime == null) return action;

      // Serialized maps may have no asset back-reference. Check actual membership
      // instead: another asset can legitimately contain the same action GUID.
      foreach (var map in source.actionMaps)
      {
        if (map == null) continue;
        foreach (var candidate in map.actions)
          if (ReferenceEquals(candidate, action))
            return runtime.FindAction(action.id) ?? action;
      }

      return action;
    }

#if ENABLE_INPUT_SYSTEM
    private InputActionAsset inputActionAsset;
    private InputActionMap playerActionMap;
    private InputActionMap uiActionMap;
    private InputActionMap sharedActionMap;
    private InputAction pauseAction;
    private InputAction backAction;
    private InputAction anyKeyAction;
#else
    private object inputActionAsset;
    private object playerActionMap;
    private object uiActionMap;
    private object sharedActionMap;
    private object pauseAction;
    private object backAction;
    private object anyKeyAction;
#endif

    private bool isInitialized;
    private bool isEnabled;
    private bool isDisposed;

    private static int instanceCounter;
    private static InputService activeInstance;
    private readonly int instanceId;
    private readonly bool applicationService;

    [Inject]
    public InputService() : this(applicationService: true) { }

    /// <summary>Creates a local execution service without taking the application's input identity.</summary>
    public static InputService CreateScoped() => new InputService(applicationService: false);

    private InputService(bool applicationService)
    {
      this.applicationService = applicationService;
      if (!applicationService) return;
      instanceCounter++;
      instanceId = instanceCounter;

      if (instanceCounter > 1)
        log.ForMethod(nameof(InputService)).Warning(
          "InputService instance #{0} created, but {1} total instance(s) exist. This may indicate multiple registrations or scope issues.",
          instanceId, instanceCounter);
    }

    public void Initialize(object inputAsset)
    {
      if (isDisposed) throw new ObjectDisposedException(nameof(InputService));
      log.ForMethod().Verbose("InputService instance #{0} initializing (total instances created: {1})", instanceId, instanceCounter);
      if (isInitialized)
      {
        log.ForMethod().Warning("InputService already initialized, ignoring duplicate initialization");
        return;
      }

      if (inputAsset == null)
      {
        log.ForMethod().Error("Cannot initialize InputService with null InputActionAsset");
        throw new ArgumentNullException(nameof(inputAsset));
      }

      try
      {
#if ENABLE_INPUT_SYSTEM
      // InputService is the single entry point for all input handling.
      // We create our own clone and manage it directly - PlayerInput should not manage actions.
      InputActionAsset sourceAsset = inputAsset as InputActionAsset;
      if (sourceAsset == null)
      {
        log.ForMethod().Error("InputActionAsset is not of type InputActionAsset");
        throw new ArgumentException("InputActionAsset must be of type InputActionAsset", nameof(inputAsset));
      }

      // Create our own clone - InputService owns and manages all input actions
      sourceInputActionAsset = sourceAsset;
      inputActionAsset = Object.Instantiate(sourceAsset);
      log.ForMethod().Verbose("InputService: Created InputActionAsset clone (name: {0}). InputService is the single entry point for input.", inputActionAsset.name);

      // Get action maps from our managed asset. Keep the conventional Player name,
      // but support projects that name their gameplay map differently.
      uiActionMap = inputActionAsset.FindActionMap("UI");
      backAction = uiActionMap?.FindAction("Cancel");
      sharedActionMap = inputActionAsset.FindActionMap("Shared");
      playerActionMap = inputActionAsset.FindActionMap("Player")
        ?? inputActionAsset.actionMaps.FirstOrDefault(map =>
          map != uiActionMap && map != sharedActionMap);

      log.ForMethod().Verbose("InputService: Found gameplay action map: {0}", playerActionMap != null);
      log.ForMethod().Verbose("InputService: Found UI action map: {0}", uiActionMap != null);
      log.ForMethod().Verbose("InputService: Found Shared action map: {0}", sharedActionMap != null);

      // Shared owns actions that must remain available across gameplay and UI.
      // Preserve the older UI/Player fallback for existing package consumers.
      pauseAction = sharedActionMap?.FindAction("Pause")
        ?? uiActionMap?.FindAction("Pause")
        ?? playerActionMap?.FindAction("Pause");
      if (pauseAction != null)
      {
        Ownership.TrackGameplayAction(pauseAction);
        pauseAction.performed += OnPauseActionPerformed;
        log.ForMethod().Verbose("InputService: Pause action found and subscribed in {0} action map",
          pauseAction.actionMap?.name ?? "unknown");
      }
      else
        log.ForMethod().Warning("InputService: Pause action not found in any action map");

      // Look for AnyKey action in UI action map
      if (uiActionMap != null)
      {
        anyKeyAction = uiActionMap.FindAction("AnyKey");

        if (anyKeyAction != null)
        {
          anyKeyAction.performed += OnAnyKeyActionPerformed;
          log.ForMethod().Verbose("InputService: AnyKey action found and subscribed in UI action map");
        }
        else
        {
          log.ForMethod().Warning("InputService: AnyKey action not found in UI action map. Available actions: {0}",
            string.Join(", ", uiActionMap.actions.Select(a => a.name)));
        }
      }
      else
      {
        log.ForMethod().Warning("InputService: UI action map not found in InputActionAsset");
      }
#else
      this.inputActionAsset = inputActionAsset;
#endif

      isInitialized = true;
      log.ForMethod().Verbose("InputService initialized successfully");
      }
      catch
      {
        // Initialize can fail after creating the clone or subscribing actions.
        // Dispose also handles that partial state and releases any owner lease.
        Dispose();
        throw;
      }
    }

    public void Enable()
    {
      log.ForMethod().Verbose("InputService instance #{0} enabling", instanceId);
      if (!isInitialized)
      {
        log.ForMethod().Error("Cannot enable InputService before initialization");
        throw new InvalidOperationException("InputService must be initialized before enabling");
      }

      if (isEnabled)
      {
        log.ForMethod().Verbose("InputService already enabled");
        return;
      }

#if ENABLE_INPUT_SYSTEM
      if (inputActionAsset != null)
      {
        // InputService enables BOTH Player and UI action maps - it's the single entry point
        if (uiActionMap != null)
        {
          uiActionMap.Enable();
          log.ForMethod().Verbose("InputService: UI action map enabled");
        }
        else
        {
          log.ForMethod().Warning("InputService: UI action map is null, cannot enable");
        }

        if (playerActionMap != null)
        {
          playerActionMap.Enable();
          log.ForMethod().Verbose("InputService: Gameplay action map enabled");
        }
        else
        {
          log.ForMethod().Warning("InputService: Gameplay action map is null, cannot enable");
        }

        if (sharedActionMap != null)
        {
          sharedActionMap.Enable();
          log.ForMethod().Verbose("InputService: Shared action map enabled");
        }

        // Log pause action details for debugging
        if (pauseAction != null)
        {
          log.ForMethod().Verbose("InputService: Pause action enabled: {0}, bindings count: {1}, action map: {2}",
            pauseAction.enabled, pauseAction.bindings.Count, pauseAction.actionMap?.name ?? "null");
          foreach (InputBinding binding in pauseAction.bindings)
            log.ForMethod().Verbose("InputService: Pause binding: {0}", binding.path);
        }
      }
      else
      {
        log.ForMethod().Warning("InputService: InputActionAsset is null, cannot enable");
      }
#endif

      isEnabled = true;

      // Track the active instance - if another instance was previously active, log a warning
      if (applicationService)
      {
        if (activeInstance != null && activeInstance != this)
          log.ForMethod().Warning("InputService instance #{0} enabling, but instance #{1} is already active. This may cause input events to go to the wrong instance.",
            instanceId, activeInstance.instanceId);
        activeInstance = this;
      }

      // Final verification - log pause action status
      if (pauseAction != null)
      {
        int subscriberCount = OnPausePressed != null ? OnPausePressed.GetInvocationList().Length : 0;
        log.ForMethod().Verbose("InputService instance #{0}: Final status - Action enabled: {1}, Map enabled: {2}, Event subscribers: {3}",
          instanceId,
          pauseAction.enabled,
          pauseAction.actionMap?.enabled ?? false,
          subscriberCount);
      }

      log.ForMethod().Verbose("InputService enabled successfully");
    }

    public void Disable()
    {
      if (!isEnabled)
      {
        log.ForMethod().Verbose("InputService already disabled");
        return;
      }

#if ENABLE_INPUT_SYSTEM
      // Disable both action maps - InputService manages all input
      if (uiActionMap != null)
      {
        uiActionMap.Disable();
        log.ForMethod().Verbose("InputService: UI action map disabled");
      }

      if (playerActionMap != null)
      {
        playerActionMap.Disable();
        log.ForMethod().Verbose("InputService: Gameplay action map disabled");
      }

      if (sharedActionMap != null)
      {
        sharedActionMap.Disable();
        log.ForMethod().Verbose("InputService: Shared action map disabled");
      }
#endif

      isEnabled = false;
      log.ForMethod().Verbose("InputService disabled");
    }

    public bool IsActionPressed(object action)
    {
      if (action == null)
      {
        log.ForMethod().Warning("IsActionPressed called with null action");
        return false;
      }

#if ENABLE_INPUT_SYSTEM
      if (action is InputAction inputAction)
        return ResolveRuntimeAction(inputAction).IsPressed();
#endif

      return false;
    }

    public bool WasActionPressedThisFrame(object action)
    {
      if (action == null)
      {
        log.ForMethod().Warning("WasActionPressedThisFrame called with null action");
        return false;
      }

#if ENABLE_INPUT_SYSTEM
      if (action is InputAction inputAction)
        return ResolveRuntimeAction(inputAction).WasPressedThisFrame();
#endif

      return false;
    }

    public bool WasActionReleasedThisFrame(object action)
    {
      if (action == null)
      {
        log.ForMethod().Warning("WasActionReleasedThisFrame called with null action");
        return false;
      }

#if ENABLE_INPUT_SYSTEM
      if (action is InputAction inputAction)
        return ResolveRuntimeAction(inputAction).WasReleasedThisFrame();
#endif

      return false;
    }

    // Pointer + button + cancel edge state. Read straight off the input backend statics so the
    // production source stays framework-owned; the interface makes the whole surface mockable for
    // consumers (armed cursor tools) that must be EditMode-testable.
#if ENABLE_INPUT_SYSTEM
    public Vector2 PointerPosition => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
    public bool LeftButtonPressedThisFrame => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
    public bool LeftButtonReleasedThisFrame => Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
    public bool LeftButtonHeld => Mouse.current != null && Mouse.current.leftButton.isPressed;
    public bool RightButtonPressedThisFrame => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
    public bool RightButtonReleasedThisFrame => Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame;
    public bool RightButtonHeld => Mouse.current != null && Mouse.current.rightButton.isPressed;
    public bool CancelPressedThisFrame => backAction != null && backAction.WasPerformedThisFrame();
#else
    public Vector2 PointerPosition => Vector2.zero;
    public bool LeftButtonPressedThisFrame => false;
    public bool LeftButtonReleasedThisFrame => false;
    public bool LeftButtonHeld => false;
    public bool RightButtonPressedThisFrame => false;
    public bool RightButtonReleasedThisFrame => false;
    public bool RightButtonHeld => false;
    public bool CancelPressedThisFrame => false;
#endif

#if ENABLE_INPUT_SYSTEM
    private void OnPauseActionPerformed(InputAction.CallbackContext context)
    {
      if (Ownership.BlocksGameplay) return;
      if (Ownership.Conflicts.IsConsumed(context.action, context.control)) return;
      log.ForMethod().Verbose("InputService instance #{0}: Pause action performed! Context phase: {1}, Event subscribers: {2}, Action enabled: {3}, Action map enabled: {4}",
        instanceId, context.phase, OnPausePressed?.GetInvocationList().Length ?? 0,
        pauseAction?.enabled ?? false, pauseAction?.actionMap?.enabled ?? false);

      if (OnPausePressed == null)
      {
        log.ForMethod().Warning("InputService instance #{0}: OnPausePressed event has no subscribers!", instanceId);
      }
      else
      {
        log.ForMethod().Verbose("InputService instance #{0}: Invoking OnPausePressed event with {1} subscriber(s)",
          instanceId, OnPausePressed?.GetInvocationList().Length ?? 0);
        OnPausePressed?.Invoke();
      }
    }

    private void OnAnyKeyActionPerformed(InputAction.CallbackContext context)
    {
      log.ForMethod().Verbose("AnyKey action performed");
      OnAnyKeyPressed?.Invoke();
    }
#endif

    public void Dispose()
    {
      if (isDisposed) return;
      isDisposed = true;
      InputActionSourceAvailability.Retire(this);
      isInitialized = false;
      isEnabled = false;

      // Retire ownership before callbacks can observe or re-enter this service.
      if (activeInstance == this) activeInstance = null;
      var disposed = Disposed;
      Disposed = null;
      OnPausePressed = null;
      OnAnyKeyPressed = null;
      Ownership.Dispose();
#if ENABLE_INPUT_SYSTEM
      var runtime = inputActionAsset;
      var oldPause = pauseAction;
      var oldAnyKey = anyKeyAction;
      inputActionAsset = null;
      sourceInputActionAsset = null;
      playerActionMap = null;
      uiActionMap = null;
      sharedActionMap = null;
      pauseAction = null;
      backAction = null;
      anyKeyAction = null;
      try
      {
        if (oldPause != null) oldPause.performed -= OnPauseActionPerformed;
        if (oldAnyKey != null) oldAnyKey.performed -= OnAnyKeyActionPerformed;
      }
      finally
      {
        try
        {
          if (runtime != null)
          {
            try { runtime.Disable(); }
            finally
            {
              if (UnityEngine.Application.isPlaying) Object.Destroy(runtime);
              else Object.DestroyImmediate(runtime);
            }
          }
        }
        finally { disposed?.Invoke(this); }
      }
#else
      inputActionAsset = null;
      sourceInputActionAsset = null;
      disposed?.Invoke(this);
#endif
      log.ForMethod().Verbose("InputService disposed");
    }
  }
}
