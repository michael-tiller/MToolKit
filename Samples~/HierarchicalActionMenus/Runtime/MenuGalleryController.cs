using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus.Authoring;
using MToolKit.ContextMenus.Hosting;
using MToolKit.Runtime.Core;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Settings.BoundSettings;
using MToolKit.Runtime.UI.Scaling;
using MToolKit.Theme;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using VContainer;
using ThemeAsset = MToolKit.Theme.Theme;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Samples
{
  /// <summary>Gallery-local semantic roles; gameplay projects define their own roles where needed.</summary>
  public static class MenuGalleryInputRoles
  {
    public static readonly InputRoleId Hold = new InputRoleId(new Guid("dc9a59fa-ae31-4915-887a-2c1983eab968"));
    public static readonly InputRoleId Theme = new InputRoleId(new Guid("5d8ad225-a18a-4a20-b770-ae571c406381"));
    public static readonly InputRoleId ScaleUp = new InputRoleId(new Guid("8e2a5594-90a2-4464-a82b-55f8a59eb45e"));
    public static readonly InputRoleId ScaleDown = new InputRoleId(new Guid("3dba6108-2d1e-4b8c-98cc-b3b54ddfb0d7"));
    public static readonly InputRoleId NextStyle = new InputRoleId(new Guid("6dcd5609-1b9c-4dd7-908a-8b9cdd36da1c"));
    public static readonly InputRoleId ResetScale = new InputRoleId(new Guid("172a4518-c291-4b58-bcb6-3dd2c077048a"));
  }
  /// <summary>Standalone, event-driven gallery for one shared action hierarchy and interchangeable presentations.</summary>
  public sealed class MenuGalleryController : MonoBehaviour
  {
    public const string WheelContextMenu = "WheelContextMenu", PieContextMenu = "PieContextMenu",
      ListContextMenu = "ListContextMenu", NestedWheelContextMenu = "NestedWheelContextMenu";
    [field: SerializeField] public ContextMenuHost Host { get; set; }
    [field: SerializeField] public MenuHostConfig HostConfig { get; set; }
    [field: SerializeField] public MenuActionSetSO ActionSet { get; set; }
    [field: SerializeField] public MenuActionSetSO WorkshopActions { get; set; }
    [field: SerializeField] public MenuActionSetSO EquipmentActions { get; set; }
    [field: SerializeField] public InputActionAsset InputActions { get; set; }
    [field: SerializeField] public InputContextProfile OpeningInputProfile { get; set; }
    [field: SerializeField] public InputPromptSettings PromptSettings { get; set; }
    [field: SerializeField] public Canvas Canvas { get; set; }
    [field: SerializeField] public InputSystemUIInputModule InputModule { get; set; }
    [field: SerializeField] public TMP_Text Status { get; set; }
    [field: SerializeField] public TMP_Text Hints { get; set; }
    [field: SerializeField] public MenuGalleryCommandHud CommandHud { get; set; }
    [field: SerializeField] public GlyphInputActionStrip ScaleActions { get; set; }
    [field: SerializeField] public InputHoldActivation ResetScaleActivation { get; set; }
    [field: SerializeField] public UserUiScaleCanvas ScaleCanvas { get; set; }
    [field: SerializeField] public MenuGalleryTheme StandaloneTheme { get; set; }
    [field: SerializeField] public bool OwnStandaloneTheme { get; set; }
    [field: SerializeField] public ThemeAsset DarkTheme { get; set; }
    [field: SerializeField] public ThemeAsset LightTheme { get; set; }

    private readonly List<InputActionReference> runtimeReferences = new();
    private readonly List<EventSystem> displacedEventSystems = new();
    private readonly MenuGalleryState state = new();
    private InputService input;
    private ContextualInputCoordinator coordinator;
    private NativeUiInputBoundary nativeBoundary;
    private NativeTextFocusViewInstaller focusInstaller;
    private IInputContextLease openingLease;
    private IInputContextLease resetScaleLease;
    private ResolvedInputActionSet resetScaleCommands;
    private IInputContextLease applicationInputLease;
    private IContextualInputCoordinator injectedCoordinator;
    private EventSystem previousEventSystem;
    private GameObject previousSelection;
    private IInputPromptService prompts, injectedPrompts;
    private InputPromptService ownedPrompts;
    private IThemeService themes, injectedThemes;
    private ThemeAsset priorTheme;
    private ContextMenuHostService service;
    private ReactiveSetting<float> scale;
    private InputAction point, fire, move, themeAction, scaleUpAction, scaleDownAction, styleAction;
    private bool initialized, changedTheme;
    private string selectedStyle = NestedWheelContextMenu;
    private MenuContext currentContext;
    public MenuGalleryState State => state;
    public IContextMenuHostService MenuService => service;
    public InputActionAsset RuntimeActions => input?.RuntimeActions;
    public IInputPromptService PromptService => prompts;

    [Inject]
    public void Construct(IInputPromptService prompts = null, IThemeService themes = null,
      IContextualInputCoordinator applicationInput = null)
    {
      injectedPrompts = prompts;
      injectedThemes = themes;
      injectedCoordinator = applicationInput;
    }

    private void Start() => StartAsync().Forget(Report);

    private async UniTask StartAsync()
    {
      Initialize();
      await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, this.GetCancellationTokenOnDestroy());
      await OpenAsync(NestedWheelContextMenu, ScreenCenter());
    }

    private void Initialize()
    {
      if (initialized) return;
      if (Host == null || HostConfig == null || ActionSet == null || InputActions == null || Canvas == null || OpeningInputProfile == null)
        throw new InvalidOperationException("The action-menu gallery requires its generated host, action set, input asset, opening profile and canvas references.");
      input = InputService.CreateScoped();
      input.Initialize(InputActions);
      input.Ownership.TrackGameplayMap(input.RuntimeActions.FindActionMap("Player", true));
      coordinator = new ContextualInputCoordinator(input);
      ConfigureEventSystem();
      if (InputModule != null)
      {
        var events = InputModule.GetComponent<EventSystem>();
        if (events == null) throw new InvalidOperationException("The gallery input module requires its own EventSystem.");
        if (!NativeUiInputBoundary.TryGet(events, out _)) nativeBoundary = new NativeUiInputBoundary(events, InputModule, input);
      }
      focusInstaller = new NativeTextFocusViewInstaller(coordinator);
      themes = injectedThemes ?? (IThemeService)StandaloneTheme;
      priorTheme = themes?.Current;
      prompts = injectedPrompts;
      if (prompts == null) prompts = ownedPrompts = new InputPromptService(PromptSettings, actionSource: input, actions: input.RuntimeActions);
      service = new ContextMenuHostService(HostConfig, actions: input, prompts: prompts, themes: themes,
        focusInstaller: focusInstaller, coordinator: coordinator);
      Host.Construct(service);
      point = Required("UI/Point");
      fire = Required("Player/Fire"); move = Required("Player/Move");
      themeAction = Required("Shared/Theme"); scaleUpAction = Required("Shared/ScaleUp");
      scaleDownAction = Required("Shared/ScaleDown"); styleAction = Required("Shared/NextStyle");
      ActivateInput();
      fire.performed += OnGameplayFire; move.performed += OnGameplayMove;
      themeAction.performed += OnTheme; scaleUpAction.performed += OnScaleUp; scaleDownAction.performed += OnScaleDown;
      styleAction.performed += OnNextStyle;
      state.Changed += RefreshStatus;
      scale = new ReactiveSetting<float>(1, "ActionMenuGallery.UiScale");
      if (ScaleCanvas != null) ScaleCanvas.Configure(scale);
      if (Hints != null) { Hints.text = string.Empty; Hints.gameObject.SetActive(false); }
      BindHud();
      BindScaleActions();
      initialized = true;
      RefreshStatus();
    }

    private InputAction Required(string path)
      => input.RuntimeActions.FindAction(path) ?? throw new InvalidOperationException("The gallery input asset is missing '" + path + "'.");

    private InputActionReference Reference(string path)
    {
      var reference = InputActionReference.Create(Required(path));
      runtimeReferences.Add(reference); return reference;
    }

    private void ConfigureEventSystem()
    {
      if (InputModule == null) return;
      InputModule.actionsAsset = input.RuntimeActions;
      InputModule.point = Reference("UI/Point"); InputModule.leftClick = Reference("UI/Click");
      InputModule.rightClick = Reference("UI/RightClick"); InputModule.scrollWheel = Reference("UI/Scroll");
      InputModule.move = Reference("UI/Navigate"); InputModule.submit = Reference("UI/Submit"); InputModule.cancel = Reference("UI/Cancel");
    }

    private void RegisterOpeningInput()
    {
      if (!OpeningInputProfile.TryResolve(input, InputStandardRoles.OpenContext, out var open) ||
          !OpeningInputProfile.TryResolve(input, MenuGalleryInputRoles.Hold, out var hold))
        throw new InvalidOperationException("The gallery opening profile must resolve its open and hold roles against the shared execution source.");
      InputContextClaim Claim(InputResolvedProfileBinding binding, Action<InputCommandInvocationContext> invoke)
      {
        var command = InputCommand.CreateWithContext(new InputCommandId(Guid.NewGuid()), invoke, new InputCommandState(true, true),
          (callback, context, cancellation) => { callback(context); return UniTask.FromResult(InputInvocationResult.Invoked); });
        return new InputContextClaim(binding.Role, binding.Action, command, binding.Gesture, binding.Activation, binding.Conflicts);
      }
      var openClaim = Claim(open, context =>
      {
        if (service.IsOpen) { Host.Close(); return; }
        var position = ScreenCenter();
        if (context.Origin == InputCommandOrigin.Pointer || context.Origin == InputCommandOrigin.Touch)
        {
          bool foundTouch = false;
          for (var current = context.Control; current != null && !(current is InputDevice); current = current.parent)
          {
            if (!(current is TouchControl touch)) continue;
            position = touch.position.ReadValue(); foundTouch = true; break;
          }
          if (!foundTouch)
            position = context.Control?.device is Pointer pointer ? pointer.position.ReadValue() : point.ReadValue<Vector2>();
        }
        if (context.Origin == InputCommandOrigin.Pointer || context.Origin == InputCommandOrigin.Touch)
          OpenFromPointerAsync(position, context.Control?.device).Forget(Report);
        else OpenAsync(selectedStyle, position, openingDevice: context.Control?.device).Forget(Report);
      });
      var holdClaim = Claim(hold, context =>
      {
        if (!service.IsOpen) OpenAsync(WheelContextMenu, ScreenCenter(), openingOwner: openingLease,
          openingGesture: hold.Gesture, openingAction: hold.Action, openingControl: context.Control).Forget(Report);
      });
      openingLease = coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
        0, false, false, new[] { openClaim, holdClaim }));
    }
    private async UniTask OpenFromPointerAsync(Vector2 position, InputDevice device)
    {
      // Let Input System finish dispatching this click before taking ownership of a shared control.
      await UniTask.Yield(PlayerLoopTiming.Update);
      if (this == null || !isActiveAndEnabled || service.IsOpen) return;
      if (device is Touchscreen && ScaleActions != null)
        foreach (var action in ScaleActions.Actions)
          if (action.isActiveAndEnabled && action.Button.IsInteractable() &&
              RectTransformUtility.RectangleContainsScreenPoint((RectTransform)action.transform, position, Canvas.worldCamera))
            return;
      await OpenAsync(selectedStyle, position, openingDevice: device);
    }

    private void OnGameplayFire(InputAction.CallbackContext _) => state.RecordGameplayFire();
    private void OnGameplayMove(InputAction.CallbackContext _) => state.RecordGameplayMove();
    private void OnTheme(InputAction.CallbackContext _) => ToggleTheme();
    private void OnScaleUp(InputAction.CallbackContext _) => IncreaseScale();
    private void OnScaleDown(InputAction.CallbackContext _) => DecreaseScale();
    private void OnNextStyle(InputAction.CallbackContext _) => NextStyle();

    public void NextStyle()
    {
      string[] styles = { WheelContextMenu, PieContextMenu, ListContextMenu, NestedWheelContextMenu };
      int index = Array.IndexOf(styles, selectedStyle);
      OpenStyle(styles[(index + 1) % styles.Length]);
    }

    public void OpenStyle(string style)
    {
      Initialize();
      OpenAsync(style, ScreenCenter()).Forget(Report);
    }
    public void OpenAtEdge()
    {
      Initialize();
      OpenAsync(selectedStyle, new Vector2(Screen.width - 8, Screen.height - 8)).Forget(Report);
    }
    public async UniTask OpenAsync(string style, Vector2 position, bool activationHeld = false,
      IInputContextLease openingOwner = null, InputGestureId openingGesture = default, InputDevice openingDevice = null,
      InputAction openingAction = null, InputControl openingControl = null)
    {
      Initialize();
      selectedStyle = style;
      currentContext = new MenuContext(state, () => this != null && isActiveAndEnabled && state.IsValid,
        cancellationToken: this.GetCancellationTokenOnDestroy());
      var actions = ActionSet.Create(currentContext);
      MenuWheelGroup wheelGroup = null;
      if (style == WheelContextMenu && WorkshopActions != null && EquipmentActions != null)
        wheelGroup = new MenuWheelGroup(new[]
        {
          new MenuWheelSet("actions", new MenuLabel("Actions"), actions),
          new MenuWheelSet("workshop", new MenuLabel("Workshop"), WorkshopActions.Create(currentContext)),
          new MenuWheelSet("equipment", new MenuLabel("Equipment"), EquipmentActions.Create(currentContext))
        }, initialWheelId: null, forwardOnly: true);
      await Host.OpenAsync(new MenuOpenRequest(actions, currentContext, Canvas,
        position, profileName: style, activationHeld: activationHeld, openingOwner: openingOwner,
        openingGesture: openingGesture, openingDevice: openingDevice, wheelGroup: wheelGroup,
        openingAction: openingAction, openingControl: openingControl)
        { SelectionPreservingControl = CommandHud?.ConfirmationControl },
        this.GetCancellationTokenOnDestroy());
      RefreshStatus();
    }
    public void ToggleCommands() { state.ToggleCommands(); RefreshMenu(); }
    public void ToggleSecondary() { state.ToggleVariants(); RefreshMenu(); }
    public void InvalidateTarget() { state.Invalidate(); currentContext?.Invalidate(); }
    public void RestoreTarget() => state.Restore();
    public void IncreaseScale() => SetScale(.25f);
    public void DecreaseScale() => SetScale(-.25f);
    private void SetScale(float delta)
    {
      Initialize(); scale.Value = UiScalePolicy.Normalize(scale.Value + delta); RefreshStatus();
    }
    public void ToggleTheme()
    {
      Initialize();
      if (themes == null || DarkTheme == null || LightTheme == null) return;
      themes.SetTheme(themes.Current == LightTheme ? DarkTheme : LightTheme);
      changedTheme = true;
    }
    private void RefreshMenu()
    {
      if (service?.Session?.IsOpen == true) service.Session.RefreshAsync().Forget(Report);
    }
    private Vector2 ScreenCenter() => new(Screen.width * .5f, Screen.height * .5f);
    private void BindHud()
    {
      if (CommandHud != null && prompts != null && input != null)
      {
        var glyphTypeset = HostConfig.Resolve(WheelContextMenu)?.GetTheme(themes).GetBindingHintTypeset();
        CommandHud.Bind(prompts, input.RuntimeActions, () => service?.Presenter?.Back(), service, glyphTypeset,
          hold: () => { if (!service.IsOpen) OpenAsync(WheelContextMenu, ScreenCenter()).Forget(Report); },
          confirm: () => service?.Presenter?.Confirm());
      }
    }
    private void RefreshStatus()
    {
      if (Status == null) return;
      Status.text = "Style: " + selectedStyle + "\nTarget: " + (state.IsValid ? "valid" : "invalid")
        + "  |  Commands: " + (state.CommandsEnabled ? "enabled" : "disabled")
        + "\nCommands executed: " + state.CommandsExecuted + "  |  Variant changes: " + state.VariantChanges
        + "  |  UI scale requested/applied: " + (scale != null ? UiScalePolicy.Percentage(scale.Value) : 100) + "%/"
        + (ScaleCanvas != null ? UiScalePolicy.Percentage(ScaleCanvas.EffectiveUserScale) : 100) + "%"
        + "\nGameplay callbacks while menus are closed — Fire: " + state.GameplayFireEvents + ", Move: " + state.GameplayMoveEvents
        + "\nLast action: " + state.LastCommand;
    }
    private static void Report(Exception exception)
    {
      if (!(exception is OperationCanceledException)) Debug.LogException(exception);
    }
    private void BindScaleActions()
    {
      if (ScaleActions == null) return;
      if (ScaleActions.Actions.Count != 3 || ResetScaleActivation == null)
        throw new InvalidOperationException("The gallery scale strip needs Decrease, Increase, and an authored Reset hold.");

      var decrease = ScaleActions.Actions[0];
      var increase = ScaleActions.Actions[1];
      decrease.BindNative(prompts, scaleDownAction, "UI scale -");
      increase.BindNative(prompts, scaleUpAction, "UI scale +");
      decrease.Button.onClick.AddListener(DecreaseScale);
      increase.Button.onClick.AddListener(IncreaseScale);

      // Menu paging retains its gamepad shortcut while the menu has modal focus.
      var role = MenuGalleryInputRoles.ResetScale;
      var id = new InputCommandId(role.Value);
      var reset = InputCommand.Create(id, this, new InputCommandState(true, true, "Reset scale"),
        (gallery, _, __) =>
        {
          gallery.scale.Value = 1f;
          gallery.RefreshStatus();
          return UniTask.FromResult(InputInvocationResult.Invoked);
        });
      var claim = new InputContextClaim(role, Required("Shared/ResetScale"), reset,
        new InputGestureId(role.Value), ResetScaleActivation);
      resetScaleLease = coordinator.Register(new InputContextSpec(this, new InputContextId(role.Value),
        priority: 0, modal: false, focused: false, claims: new[] { claim }));
      resetScaleCommands = new ResolvedInputActionSet(coordinator, resetScaleLease, prompts, style: InputPromptStyle.Glyph);
      ScaleActions.Actions[2].Bind(resetScaleCommands, id, new InputDirectGestureRouter(coordinator), resetScaleLease);
    }

    private void UnbindScaleActions()
    {
      if (ScaleActions != null && ScaleActions.Actions.Count == 3)
      {
        ScaleActions.Actions[0].Button.onClick.RemoveListener(DecreaseScale);
        ScaleActions.Actions[1].Button.onClick.RemoveListener(IncreaseScale);
        foreach (var action in ScaleActions.Actions) action.Clear();
      }
      resetScaleCommands?.Dispose();
      resetScaleCommands = null;
      resetScaleLease?.Dispose();
      resetScaleLease = null;
    }

    private void OnEnable()
    {
      if (initialized) { ActivateInput(); BindHud(); BindScaleActions(); }
    }
    private void OnDisable()
    {
      CommandHud?.Unbind();
      service?.Close();
      DeactivateInput();
    }

    private void ActivateInput()
    {
      var applicationInput = injectedCoordinator;
      if (applicationInput == null && GameRoot.Resolver != null)
        GameRoot.Resolver.TryResolve(out applicationInput);
      applicationInputLease = applicationInput?.Register(new InputContextSpec(this,
        new InputContextId(Guid.NewGuid()), int.MaxValue, modal: true, focused: true,
        claims: Array.Empty<InputContextClaim>()));

      try
      {
        if (InputModule != null)
        {
          var localEvents = InputModule.GetComponent<EventSystem>();
          previousEventSystem = EventSystem.current;
          if (previousEventSystem == localEvents) previousEventSystem = null;
          previousSelection = previousEventSystem != null ? previousEventSystem.currentSelectedGameObject : null;
          foreach (var other in Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None))
          {
            if (other == localEvents || !other.isActiveAndEnabled) continue;
            displacedEventSystems.Add(other);
            other.enabled = false;
          }
          localEvents.enabled = true;
          EventSystem.current = localEvents;
          InputModule.enabled = true;
        }
        input.Enable();
        input.Ownership.SetDesiredMap(input.RuntimeActions.FindActionMap("Player", true), true);
        RegisterOpeningInput();
      }
      catch
      {
        DeactivateInput();
        throw;
      }
    }

    private void DeactivateInput()
    {
      UnbindScaleActions();
      openingLease?.Dispose();
      openingLease = null;
      if (InputModule != null)
      {
        InputModule.enabled = false;
        if (InputModule.TryGetComponent<EventSystem>(out var localEvents)) localEvents.enabled = false;
      }
      input?.Disable();
      foreach (var other in displacedEventSystems)
        if (other != null) other.enabled = true;
      displacedEventSystems.Clear();
      if (previousEventSystem != null && previousEventSystem.isActiveAndEnabled)
      {
        EventSystem.current = previousEventSystem;
        if (previousSelection != null && previousSelection.activeInHierarchy)
          previousEventSystem.SetSelectedGameObject(previousSelection);
      }
      previousEventSystem = null;
      previousSelection = null;
      applicationInputLease?.Dispose();
      applicationInputLease = null;
    }
    private void OnDestroy()
    {
      DeactivateInput();
      state.Changed -= RefreshStatus;
      if (fire != null) fire.performed -= OnGameplayFire;
      if (move != null) move.performed -= OnGameplayMove;
      if (themeAction != null) themeAction.performed -= OnTheme;
      if (scaleUpAction != null) scaleUpAction.performed -= OnScaleUp;
      if (scaleDownAction != null) scaleDownAction.performed -= OnScaleDown;
      if (styleAction != null) styleAction.performed -= OnNextStyle;
      service?.Dispose(); service = null;
      focusInstaller?.Dispose(); focusInstaller = null;
      nativeBoundary?.Dispose(); nativeBoundary = null;
      coordinator?.Dispose(); coordinator = null;
      CommandHud?.Unbind(); ownedPrompts?.Dispose();
      if (ScaleCanvas != null) ScaleCanvas.Configure(null);
      scale?.Dispose();
      foreach (var reference in runtimeReferences) if (reference != null) Object.Destroy(reference);
      runtimeReferences.Clear();
      input?.Dispose();
      if (changedTheme && injectedThemes != null && priorTheme != null) injectedThemes.SetTheme(priorTheme);
      if (OwnStandaloneTheme && StandaloneTheme != null) Object.Destroy(StandaloneTheme.gameObject);
    }
  }
}
