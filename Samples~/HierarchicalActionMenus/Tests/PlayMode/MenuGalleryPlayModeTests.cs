#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus.Authoring;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Geometry;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Presentation;
using MToolKit.ContextMenus.Rendering;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Theme;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.ContextMenus.Samples.Tests
{
  /// <summary>
  /// Runs the saved gallery and its real input asset. Generate the sample with
  /// Tools/MToolKit/Samples/Create Action Menu Gallery before running this assembly.
  /// A 1600 x 1000 viewport accommodates the authored two-ring composition.
  /// </summary>
  public sealed class MenuGalleryPlayModeTests
  {
    private const float Timeout = 8;
    private readonly List<EventSystem> disabledEventSystems = new();
    private readonly List<MenuGalleryController> suspendedGalleries = new();
    private readonly HashSet<GamepadButton> heldButtons = new();
    private MenuGalleryController gallery;
    private Scene galleryScene, priorActiveScene;
    private Gamepad gamepad;
    private Mouse mouse;
    private Keyboard keyboard;
    private Touchscreen hudTouchscreen;
    private readonly List<Object> ownedObjects = new();
    private Vector2 stick;
    private Vector2 rightStick;
    private InputSettings.UpdateMode priorUpdateMode;
    private InputSettings.EditorInputBehaviorInPlayMode priorEditorInputBehavior;
    private InputSettings.BackgroundBehavior priorBackgroundBehavior;
    private bool priorRunInBackground;
    private GameObject priorSelection;
    private EventSystem priorEvents;
    private bool capturedInputSettings;
    private CurrentTheme previousGlobalTheme;
    private string pointerTrace;
    // The regression is a second process-wide InputService owner. The public action
    // API also checks that the owners' independently authored bindings still work.
    private static readonly FieldInfo ActiveInputOwner = typeof(InputService)
      .GetField("activeInstance", BindingFlags.Static | BindingFlags.NonPublic);
    private InputService priorInputOwner, hostInputOwner, ownedHostInput;
    private ContextualInputCoordinator hostInputCoordinator;
    private IInputContextLease hostInputLease;
    private int hostInputCalls;

    [UnitySetUp]
    public IEnumerator LoadSavedGallery()
    {
      previousGlobalTheme = CurrentTheme.HasInstance ? CurrentTheme.Instance : null;
      string[] scenes = AssetDatabase.FindAssets("ActionMenuGallery t:Scene", new[] { "Assets/Samples" });
      Assert.That(scenes.Length, Is.EqualTo(1),
        "Generate exactly one persisted ActionMenuGallery scene with the sample builder before running PlayMode tests.");
      string scenePath = AssetDatabase.GUIDToAssetPath(scenes[0]);
      priorActiveScene = SceneManager.GetActiveScene();
      priorEvents = EventSystem.current;
      priorSelection = priorEvents != null ? priorEvents.currentSelectedGameObject : null;
      // The runner may enter PlayMode from this same saved gallery. Suspend that
      // pre-existing controller's owned input before loading the test instance.
      foreach (var existing in Object.FindObjectsByType<MenuGalleryController>(FindObjectsSortMode.None))
        if (existing.enabled) { suspendedGalleries.Add(existing); existing.enabled = false; }
      foreach (var events in Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None))
        if (events.enabled) { disabledEventSystems.Add(events); events.enabled = false; }
      priorUpdateMode = InputSystem.settings.updateMode;
      priorEditorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
      priorBackgroundBehavior = InputSystem.settings.backgroundBehavior;
      priorRunInBackground = Application.runInBackground;
      capturedInputSettings = true;
      Application.runInBackground = true;
      InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
      InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
      // Tests inject only the devices assigned to their owned asset. Route those
      // events to PlayMode even when automation leaves an Inspector tab focused.
      InputSystem.settings.editorInputBehaviorInPlayMode =
        InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
      gamepad = InputSystem.AddDevice<Gamepad>();
      if (TestContext.CurrentContext.Test.MethodName == nameof(Gallery_keeps_the_existing_input_owner))
      {
        PreparePriorInputOwner();
        yield return Tap(GamepadButton.RightShoulder);
        Assert.That(hostInputCalls, Is.EqualTo(1), "The prior input owner must handle the shared binding before the gallery loads.");
        SceneManager.sceneLoaded += InjectPriorInputOwner;
      }
      var load = EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath, new LoadSceneParameters(LoadSceneMode.Additive));
      yield return WaitFor(() => load.isDone, "Saved gallery scene did not load");
      SceneManager.sceneLoaded -= InjectPriorInputOwner;
      galleryScene = SceneManager.GetSceneByPath(scenePath);
      Assert.That(galleryScene.IsValid() && galleryScene.isLoaded, Is.True);
      SceneManager.SetActiveScene(galleryScene);
      foreach (var root in galleryScene.GetRootGameObjects())
      {
        gallery = root.GetComponentInChildren<MenuGalleryController>(true);
        if (gallery != null) break;
      }
      Assert.That(gallery, Is.Not.Null, "Saved scene has no gallery controller");
      int activeGalleries = 0;
      foreach (var candidate in Object.FindObjectsByType<MenuGalleryController>(FindObjectsSortMode.None))
        if (candidate.isActiveAndEnabled) activeGalleries++;
      Assert.That(activeGalleries, Is.EqualTo(1), "The test must own exactly one enabled gallery/input source");
      yield return WaitFor(() => gallery.MenuService?.IsOpen == true, "Gallery did not open its initial menu");
      Assert.That(CurrentTheme.HasInstance, Is.EqualTo(previousGlobalTheme != null), "The gallery changed global theme ownership");
      if (previousGlobalTheme != null) Assert.That(CurrentTheme.Instance, Is.SameAs(previousGlobalTheme));
      Assert.That(gallery.InputModule.actionsAsset, Is.Not.SameAs(gallery.InputActions),
        "The sample must route the InputService runtime clone rather than mutate the authored asset");
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad };
      yield return Neutral();
    }

    [UnityTearDown]
    public IEnumerator RestoreOwnedState()
    {
      SceneManager.sceneLoaded -= InjectPriorInputOwner;
      if (gallery != null) gallery.Host.Close();
      if (gamepad != null && gamepad.added)
      {
        InputSystem.QueueStateEvent(gamepad, new GamepadState());
        yield return null;
      }
      if (priorActiveScene.IsValid() && priorActiveScene.isLoaded) SceneManager.SetActiveScene(priorActiveScene);
      if (galleryScene.IsValid() && galleryScene.isLoaded)
      {
        var unload = SceneManager.UnloadSceneAsync(galleryScene);
        if (unload != null) yield return WaitFor(() => unload.isDone, "Gallery scene did not unload");
      }
      // The controller owns the gallery's DontDestroyOnLoad theme and cloned input asset.
      yield return null;
      if (hostInputOwner != null)
      {
        hostInputLease?.Dispose();
        hostInputCoordinator?.Dispose();
        ownedHostInput?.Dispose();
        // Restore the exact prior owner even on RED, where the gallery displaced it.
        var active = ActiveInputOwner.GetValue(null);
        if (active == null || ReferenceEquals(active, hostInputOwner))
          ActiveInputOwner.SetValue(null, priorInputOwner);
      }
      hostInputOwner = priorInputOwner = ownedHostInput = null;
      hostInputCoordinator = null;
      hostInputLease = null;
      hostInputCalls = 0;
      if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
      if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
      if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
      if (hudTouchscreen != null && hudTouchscreen.added) InputSystem.RemoveDevice(hudTouchscreen);
      hudTouchscreen = null;
      mouse = null;
      keyboard = null;
      foreach (var owned in ownedObjects) if (owned != null) Object.Destroy(owned);
      ownedObjects.Clear();
      gamepad = null; heldButtons.Clear(); stick = rightStick = Vector2.zero;
      if (capturedInputSettings)
      {
        InputSystem.settings.updateMode = priorUpdateMode;
        InputSystem.settings.editorInputBehaviorInPlayMode = priorEditorInputBehavior;
        InputSystem.settings.backgroundBehavior = priorBackgroundBehavior;
        Application.runInBackground = priorRunInBackground;
      }
      capturedInputSettings = false;
      foreach (var existing in suspendedGalleries) if (existing != null) existing.enabled = true;
      suspendedGalleries.Clear();
      foreach (var events in disabledEventSystems) if (events != null) events.enabled = true;
      disabledEventSystems.Clear();
      if (priorEvents != null && priorEvents.isActiveAndEnabled)
      {
        EventSystem.current = priorEvents;
        priorEvents.SetSelectedGameObject(priorSelection);
      }
      gallery = null; galleryScene = default;
    }

    private void PreparePriorInputOwner()
    {
      Assert.That(ActiveInputOwner, Is.Not.Null, "The regression must observe the global InputService owner.");
      priorInputOwner = (InputService)ActiveInputOwner.GetValue(null);
      var authored = ScriptableObject.CreateInstance<InputActionAsset>();
      ownedObjects.Add(authored);
      var action = authored.AddActionMap("Player").AddAction("HostConfirm", InputActionType.Button,
        "<Gamepad>/rightShoulder");
      _ = action.id;
      authored.devices = new InputDevice[] { gamepad };
      hostInputOwner = priorInputOwner;
      if (hostInputOwner?.RuntimeActions?.enabled != true)
      {
        hostInputOwner = ownedHostInput = new InputService();
        hostInputOwner.Initialize(authored);
        hostInputOwner.RuntimeActions.devices = new InputDevice[] { gamepad };
        hostInputOwner.Enable();
      }
      var runtime = hostInputOwner.ResolveRuntimeAction(action);
      if (ownedHostInput != null) Assert.That(runtime, Is.Not.SameAs(action), "The host must use its own action clone.");
      runtime.Enable();
      hostInputCoordinator = new ContextualInputCoordinator(hostInputOwner);
      var command = InputCommand.Create(new InputCommandId(Guid.NewGuid()), this, new InputCommandState(true, true),
        (fixture, _, __) =>
        {
          fixture.hostInputCalls++;
          return UniTask.FromResult(InputInvocationResult.Invoked);
        });
      hostInputLease = hostInputCoordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
        0, false, true, new[] { new InputContextClaim(InputStandardRoles.Submit, runtime, command) }));
    }

    private void InjectPriorInputOwner(Scene scene, LoadSceneMode mode)
    {
      // The existing controller has no host argument. Keep this regression executable
      // on the old code so it can reproduce the duplicate before the fix.
      var construct = typeof(MenuGalleryController).GetMethod(nameof(MenuGalleryController.Construct),
        new[] { typeof(IInputPromptService), typeof(IThemeService), typeof(IContextualInputCoordinator) });
      if (construct == null) return;
      foreach (var root in scene.GetRootGameObjects())
      {
        var controller = root.GetComponentInChildren<MenuGalleryController>(true);
        if (controller != null) construct.Invoke(controller, new object[] { null, null, hostInputCoordinator });
      }
    }

    [UnityTest]
    public IEnumerator Gallery_keeps_the_existing_input_owner()
    {
      var hostRuntime = hostInputOwner.RuntimeActions;
      Assert.That(gallery.RuntimeActions, Is.Not.SameAs(hostRuntime));
      Assert.That(gallery.RuntimeActions, Is.SameAs(gallery.InputModule.actionsAsset));
      Assert.That(ActiveInputOwner.GetValue(null), Is.SameAs(hostInputOwner),
        "Loading the gallery displaced the prior InputService.");

      var session = gallery.MenuService.Session;
      Assert.That(session.Select("gallery.build"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => session.Path.Count == 1, "The gallery did not handle its own confirm binding.");
      Assert.That(hostInputCalls, Is.EqualTo(1), "The gallery also sent confirm to the prior input owner.");

      var galleryEvents = gallery.InputModule.GetComponent<EventSystem>();
      gallery.enabled = false;
      Assert.That(galleryEvents.enabled, Is.False, "A disabled gallery must relinquish its EventSystem.");
      gallery.enabled = true;
      Assert.That(EventSystem.current, Is.SameAs(galleryEvents));

      if (priorActiveScene.IsValid() && priorActiveScene.isLoaded) SceneManager.SetActiveScene(priorActiveScene);
      var unload = SceneManager.UnloadSceneAsync(galleryScene);
      Assert.That(unload, Is.Not.Null, "Unable to unload the gallery scene.");
      yield return WaitFor(() => unload.isDone, "Gallery scene did not unload.");
      Assert.That(ActiveInputOwner.GetValue(null), Is.SameAs(hostInputOwner));
      Assert.That(hostInputOwner.RuntimeActions, Is.SameAs(hostRuntime));
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(hostInputCalls, Is.EqualTo(2), "The prior input owner did not resume after the gallery unloaded.");
    }

    [UnityTest]
    public IEnumerator Four_saved_profiles_and_a_custom_center_configuration_create_native_presentations()
    {
      string[] styles = { MenuGalleryController.WheelContextMenu, MenuGalleryController.PieContextMenu,
        MenuGalleryController.ListContextMenu, MenuGalleryController.NestedWheelContextMenu };
      foreach (string style in styles)
      {
        yield return Open(style);
        var profile = gallery.HostConfig.Resolve(style);
        Assert.That(AssetDatabase.GetAssetPath(profile), Does.EndWith(".asset"));
        Assert.That(AssetDatabase.GetAssetPath(profile.PresenterPrefab), Does.EndWith(".prefab"));
        Assert.That(AssetDatabase.GetAssetPath(profile.ItemPrefab), Does.EndWith(".prefab"));
        var presenter = gallery.MenuService.Presenter;
        if (style == MenuGalleryController.ListContextMenu) Assert.That(presenter, Is.TypeOf<ListMenuPresenter>());
        else Assert.That(presenter, Is.TypeOf<RadialMenuPresenter>(),
          style + " fell back to a list; run with enough viewport space for the authored radial profile");
        AssertContained();
        var widgets = presenter.Root.GetComponentsInChildren<MenuActionWidget>();
        int actionWidgetCount = 0;
        bool anyLabel = false, anyIcon = false;
        foreach (var widget in widgets)
        {
          if (widget is MenuCenterWidget || widget.BackgroundRole == MenuVisualRole.Auxiliary) continue;
          actionWidgetCount++;
          anyLabel |= widget.Label != null && !string.IsNullOrEmpty(widget.Label.text);
          anyIcon |= widget.Icon != null && widget.Icon.enabled && widget.Icon.sprite != null;
        }
        Assert.That(actionWidgetCount, Is.GreaterThanOrEqualTo(5), style + " has no authored action widgets");
        Assert.That(anyIcon, Is.True, style);
        if (style == MenuGalleryController.WheelContextMenu || style == MenuGalleryController.NestedWheelContextMenu)
          Assert.That(anyLabel, Is.False, style + " sector item prefab is deliberately icon-only");
        else Assert.That(anyLabel, Is.True, style);
        var graphics = presenter.Root.GetComponentsInChildren<NativeRadialGraphic>();
        if (style == MenuGalleryController.PieContextMenu || style == MenuGalleryController.ListContextMenu)
          Assert.That(graphics.Length, Is.Zero, style + " should not render background wedges");
        else
        {
          Assert.That(graphics.Length, Is.EqualTo(5), style);
          var mesh = graphics[0].canvasRenderer.GetMesh();
          Assert.That(mesh, Is.Not.Null, style + " produced no uGUI sector mesh");
          Assert.That(mesh.vertexCount, Is.GreaterThan(0), style + " produced an empty uGUI sector mesh");
        }
      }
      // Richer center information is a configuration of the canonical wheel, not another root style.
      var canonicalWheel = gallery.HostConfig.Resolve(MenuGalleryController.WheelContextMenu);
      string profilePath = AssetDatabase.GetAssetPath(canonicalWheel);
      int profileFolder = profilePath.LastIndexOf("/Profiles/", StringComparison.Ordinal);
      Assert.That(profileFolder, Is.GreaterThanOrEqualTo(0));
      var customCenter = AssetDatabase.LoadAssetAtPath<GameObject>(profilePath.Substring(0, profileFolder) + "/Prefabs/CustomCenter.prefab");
      Assert.That(customCenter, Is.Not.Null);
      var configuredWheel = Object.Instantiate(canonicalWheel);
      ownedObjects.Add(configuredWheel);
      configuredWheel.CenterPrefab = customCenter;
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(gallery.ActionSet.Create(context), context,
        gallery.Canvas, new Vector2(Screen.width * .5f, Screen.height * .5f), profile: configuredWheel)).ToCoroutine();
      yield return gallery.MenuService.Session.EnterSubmenuAsync("gallery.build").ToCoroutine();
      Assert.That(gallery.MenuService.Session.Select("gallery.build/gallery.wall"), Is.True);
      yield return null; yield return null;
      var boundCenter = gallery.MenuService.Presenter.Root.GetComponentInChildren<GalleryCenterWidget>();
      Assert.That(boundCenter, Is.Not.Null);
      Assert.That(boundCenter.BoundAction, Is.EqualTo("gallery.build/gallery.wall"));
      Assert.That(boundCenter.Title.text, Is.EqualTo("Wall"));
      Assert.That(boundCenter.Details.text, Does.Contain("Cost: 2 stone"));
      AssertContained();
    }

    [UnityTest]
    public IEnumerator Independent_icons_and_images_bind_across_four_styles_dynamic_children_and_auxiliaries()
    {
      var imageProperty = typeof(MenuActionWidget).GetProperty("ActionImage");
      Assert.That(imageProperty, Is.Not.Null, "The default widget must expose its artwork target.");
      var actionImage = typeof(MenuAction).GetProperty("Image");
      Assert.That(actionImage, Is.Not.Null, "Action artwork must be independent of the compact icon.");
      string[] expectedIds = { "gallery.build", "gallery.equipment", "gallery.interactions", "gallery.settings", "gallery.unavailable" };
      foreach (string style in new[] { MenuGalleryController.WheelContextMenu, MenuGalleryController.PieContextMenu,
        MenuGalleryController.ListContextMenu, MenuGalleryController.NestedWheelContextMenu })
      {
        yield return Open(style);
        var session = gallery.MenuService.Session;
        Assert.That(session.Actions.Count, Is.EqualTo(expectedIds.Length), style);
        for (int i = 0; i < expectedIds.Length; i++)
          Assert.That(session.Actions[i].Id.Value, Is.EqualTo(expectedIds[i]), style);
        int iconOnly = 0, imageOnly = 0, both = 0, neither = 0;
        foreach (var widget in gallery.MenuService.Presenter.Root.GetComponentsInChildren<MenuActionWidget>())
        {
          if (widget is MenuCenterWidget || widget.BackgroundRole == MenuVisualRole.Auxiliary) continue;
          var image = imageProperty.GetValue(widget) as Image;
          Assert.That(image, Is.Not.Null, style + "/" + widget.name);
          bool hasIcon = widget.Icon != null && widget.Icon.enabled && widget.Icon.sprite != null;
          bool hasImage = image.enabled && image.gameObject.activeSelf && image.sprite != null;
          if (hasIcon && hasImage) both++;
          else if (hasIcon) iconOnly++;
          else if (hasImage) imageOnly++;
          else neither++;
        }
        bool singleArtwork = style == MenuGalleryController.WheelContextMenu
          || style == MenuGalleryController.NestedWheelContextMenu;
        var expected = singleArtwork
          ? new[] { 4, 1, 0, 0 }
          : new[] { 2, 1, 2, 0 };
        Assert.That(new[] { iconOnly, imageOnly, both, neither }, Is.EqualTo(expected), style);
        AssertContained();
      }

      var legacyCenterProfile = Object.Instantiate(gallery.HostConfig.Resolve(MenuGalleryController.NestedWheelContextMenu));
      ownedObjects.Add(legacyCenterProfile);
      legacyCenterProfile.UseRadialPromptLayout = false;
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(gallery.ActionSet.Create(context), context,
        gallery.Canvas, new Vector2(Screen.width * .5f, Screen.height * .5f), profile: legacyCenterProfile)).ToCoroutine();
      var active = gallery.MenuService.Session;
      yield return active.EnterSubmenuAsync("gallery.equipment").ToCoroutine();
      Assert.That(active.Select("gallery.equipment/gallery.equip-revolver"), Is.True);
      yield return null; yield return null;
      var center = gallery.MenuService.Presenter.Root.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center, Is.Not.Null);
      var centerImage = imageProperty.GetValue(center) as Image;
      Assert.That(centerImage, Is.Not.Null);
      Assert.That(centerImage.enabled && centerImage.sprite != null, Is.True, "Selected artwork did not reach the center.");
      bool auxiliaryImage = false;
      foreach (var widget in center.SecondaryContainer.GetComponentsInChildren<MenuActionWidget>())
      {
        var image = imageProperty.GetValue(widget) as Image;
        auxiliaryImage |= image != null && image.enabled && image.gameObject.activeSelf && image.sprite != null;
      }
      Assert.That(auxiliaryImage, Is.True, "An independent secondary action image was lost.");

      yield return Open(MenuGalleryController.ListContextMenu);
      active = gallery.MenuService.Session;
      yield return active.EnterSubmenuAsync("gallery.settings").ToCoroutine();
      yield return null; yield return null;
      var stateProperty = typeof(MenuActionWidget).GetProperty("State", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
      Assert.That(stateProperty, Is.Not.Null);
      MenuActionWidget header = null;
      foreach (var widget in gallery.MenuService.Presenter.Root.GetComponentsInChildren<MenuActionWidget>())
      {
        var state = stateProperty.GetValue(widget) as MenuWidgetState;
        if (state?.Action?.Id.Value == "gallery.settings/gallery.preferences-header") { header = widget; break; }
      }
      Assert.That(header, Is.Not.Null, "Preferences header must be visible in the list.");
      var headerImage = imageProperty.GetValue(header) as Image;
      Assert.That(header.isActiveAndEnabled, Is.True, "Preferences header must be active.");
      Assert.That(header.Icon, Is.Not.Null, "The list widget must provide an icon target.");
      Assert.That(headerImage, Is.Not.Null, "The list widget must provide an artwork target.");
      Assert.That(!header.Icon.enabled || header.Icon.sprite == null, Is.True, "Header must not show an icon.");
      Assert.That(!headerImage.enabled || headerImage.sprite == null, Is.True, "Header must not show artwork.");
      yield return active.EnterSubmenuAsync("gallery.settings/gallery.inventory").ToCoroutine();
      Assert.That(active.Actions.Count, Is.GreaterThan(0));
      foreach (var action in active.Actions)
      {
        Assert.That(action.Icon, Is.Not.Null);
        Assert.That(actionImage.GetValue(action) as Sprite, Is.Not.Null, "Dynamic children dropped their image.");
      }
      AssertContained();
    }

    [UnityTest]
    public IEnumerator NestedWheel_sectors_keep_icons_without_titles_while_center_and_shared_labels_remain()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      yield return WaitForPresentationLayout();
      var session = gallery.MenuService.Session;
      var sharedLabels = new Dictionary<string, string>();
      foreach (var action in session.RootActions) sharedLabels.Add(action.Id.Value, action.Label.ToString());
      var stateProperty = typeof(MenuActionWidget).GetProperty("State", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
      Assert.That(stateProperty, Is.Not.Null);

      void AssertSingleVisual(MenuActionWidget widget, MenuWidgetState state)
      {
        bool hasIcon = widget.Icon != null && widget.Icon.isActiveAndEnabled && widget.Icon.sprite != null;
        bool hasImage = widget.ActionImage != null && widget.ActionImage.isActiveAndEnabled && widget.ActionImage.sprite != null;
        Assert.That(hasIcon, Is.EqualTo(state.Icon != null), state.Action.Id.Value);
        Assert.That(hasImage, Is.EqualTo(state.Icon == null && state.Image != null), state.Action.Id.Value);
      }

      HashSet<string> AssertIconOnlySectors(RadialMenuPresenter radial)
      {
        Assert.That(radial, Is.Not.Null, "Validate the native NestedWheel rather than a fallback");
        var visibleActions = new HashSet<string>();
        foreach (var widget in radial.Root.GetComponentsInChildren<MenuActionWidget>())
        {
          if (widget is MenuCenterWidget || widget.BackgroundRole == MenuVisualRole.Auxiliary) continue;
          var state = stateProperty.GetValue(widget) as MenuWidgetState;
          Assert.That(state?.Action, Is.Not.Null);
          visibleActions.Add(state.Action.Id.Value);
          Assert.That(state.Label, Is.Not.Empty, "Hiding a sector title must not delete its shared presentation label");
          bool visibleTitle = widget.Label != null && widget.Label.isActiveAndEnabled
            && widget.Label.gameObject.activeInHierarchy && !string.IsNullOrWhiteSpace(widget.Label.text);
          Assert.That(visibleTitle, Is.False, "NestedWheel sector titles belong in the selected center, not under icons: " + state.Action.Id.Value);
          AssertSingleVisual(widget, state);
          var graphic = state.Icon != null ? widget.Icon : widget.ActionImage;
          if (graphic != null && graphic.isActiveAndEnabled && graphic.sprite != null)
          {
            var center = (Vector2)widget.transform.InverseTransformPoint(
              graphic.rectTransform.TransformPoint(graphic.rectTransform.rect.center));
            Assert.That(center.magnitude, Is.LessThan(.1f), state.Action.Id.Value);
          }
        }
        Assert.That(visibleActions.Count, Is.GreaterThan(0));
        return visibleActions;
      }

      void AssertSelectedCenter(RadialMenuPresenter radial)
      {
        Assert.That(session.Selected, Is.Not.Null);
        var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
        Assert.That(center, Is.Not.Null);
        Assert.That(center.Label != null && center.Label.isActiveAndEnabled, Is.True);
        Assert.That(center.Label.text, Is.EqualTo(session.Selected.Label.ToString()), "The selected center retains the full shared action title");
        AssertSingleVisual(center, (MenuWidgetState)stateProperty.GetValue(center));
      }

      var rootRadial = gallery.MenuService.Presenter as RadialMenuPresenter;
      Assert.That(AssertIconOnlySectors(rootRadial).Contains("gallery.build"), Is.True);
      yield return Aim(rootRadial.InnerGeometry.Segments[0]);
      yield return WaitForPresentationLayout();
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.build"));
      AssertSelectedCenter(rootRadial);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 1, "Controller confirmation did not enter Build");
      yield return WaitForPresentationLayout();
      var buildRadial = gallery.MenuService.Presenter as RadialMenuPresenter;
      Assert.That(buildRadial.InnerGeometry, Is.Not.Null); Assert.That(buildRadial.OuterGeometry, Is.Not.Null);
      var buildVisible = AssertIconOnlySectors(buildRadial);
      Assert.That(buildVisible.Contains("gallery.build"), Is.True, "Validate the visible parent ring");
      Assert.That(buildVisible.Contains(session.Selected.Id.Value), Is.True, "Validate the selected child ring");
      AssertSelectedCenter(buildRadial);

      Assert.That(session.Select("gallery.build/gallery.doors"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 2, "Controller confirmation did not enter Doors");
      yield return WaitForPresentationLayout();
      var doorsRadial = gallery.MenuService.Presenter as RadialMenuPresenter;
      Assert.That(doorsRadial.InnerGeometry, Is.Not.Null); Assert.That(doorsRadial.OuterGeometry, Is.Not.Null);
      var doorsVisible = AssertIconOnlySectors(doorsRadial);
      Assert.That(doorsVisible.Contains("gallery.build/gallery.doors"), Is.True);
      Assert.That(doorsVisible.Contains(session.Selected.Id.Value), Is.True);
      AssertSelectedCenter(doorsRadial);
      foreach (var action in session.RootActions) Assert.That(action.Label.ToString(), Is.EqualTo(sharedLabels[action.Id.Value]));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Controller submenu navigation must not execute a gameplay command");
    }

    [UnityTest]
    public IEnumerator NestedWheelContextMenu_partial_arc_slides_through_three_authored_submenu_levels()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      string[] path = { "gallery.build", "gallery.build/gallery.doors", "gallery.build/gallery.doors/gallery.metal-doors" };
      for (int depth = 0; depth < path.Length; depth++)
      {
        Assert.That(gallery.MenuService.Session.Select(path[depth]), Is.True);
        yield return Tap(GamepadButton.RightShoulder);
        int expected = depth + 1;
        yield return WaitFor(() => gallery.MenuService.Session.Path.Count == expected, "Concentric submenu did not enter");
        var radial = gallery.MenuService.Presenter as RadialMenuPresenter;
        Assert.That(radial, Is.Not.Null, "The two-ring sample unexpectedly fell back");
        Assert.That(radial.InnerGeometry, Is.Not.Null);
        Assert.That(radial.OuterGeometry, Is.Not.Null);
        Assert.That(gallery.MenuService.Session.ParentSelected.Id.ToString(), Is.EqualTo(path[depth]));
        float arc = 0;
        foreach (var segment in radial.OuterGeometry.Segments) arc += Math.Abs(segment.SweepAngle);
        Assert.That(arc, Is.LessThan(180), "Outer children must occupy a partial parent-associated arc");
        var child = radial.OuterGeometry.Segments[0];
        Assert.That(child.InnerRadius, Is.GreaterThan(radial.InnerGeometry.Segments[0].OuterRadius));
        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(null, radial.Root.TransformPoint(child.ContentAnchor));
        NativeRadialGraphic actual = null;
        foreach (var graphic in radial.Root.GetComponentsInChildren<NativeRadialGraphic>())
          if (graphic.Geometry.RingIndex == 1 && graphic.Geometry.SegmentIndex == 0) { actual = graphic; break; }
        Assert.That(actual, Is.Not.Null);
        Assert.That(actual.IsRaycastLocationValid(screenPoint, null), Is.True, "Visible child wedge must accept its actual canvas-space hit");
        AssertContained();
      }
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Entering a submenu must not execute its descendants");
      for (int depth = 2; depth >= 0; depth--)
      {
        yield return Tap(GamepadButton.East);
        int expected = depth;
        yield return WaitFor(() => gallery.MenuService.Session.Path.Count == expected, "Back did not restore the parent frame");
      }
      yield return Tap(GamepadButton.East);
      Assert.That(gallery.MenuService.IsOpen, Is.False);
    }

    [UnityTest]
    public IEnumerator An_explicit_branch_override_replaces_the_presenter_and_restores_it_after_recursive_Back()
    {
      var pie = gallery.HostConfig.Resolve(MenuGalleryController.PieContextMenu);
      string profileFolder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(pie)).Replace('\\', '/');
      var custom = AssetDatabase.LoadAssetAtPath<MenuProfile>(profileFolder + "/ReplacementCards.asset");
      Assert.That(custom, Is.Not.Null);
      var authoredBranch = gallery.ActionSet.Actions.OfType<MenuSubmenuDefinitionSO>()
        .Single(action => action.Id == "gallery.interactions");
      var branch = Object.Instantiate(authoredBranch);
      ownedObjects.Add(branch);
      branch.ProfileOverride = custom;
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(new[] { branch.Create(context) },
        context, gallery.Canvas, new Vector2(Screen.width * .5f, Screen.height * .5f), profile: pie)).ToCoroutine();
      Assert.That(gallery.MenuService.Session.Select("gallery.interactions"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => gallery.MenuService.Presenter is GalleryCustomPresenter, "Authored branch did not replace the entire presenter");
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1));
      Assert.That(gallery.MenuService.Presenter.Root.GetComponentsInChildren<NativeRadialGraphic>().Length, Is.Zero);
      yield return Tap(GamepadButton.DpadDown);
      yield return Tap(GamepadButton.DpadDown);
      Assert.That(gallery.MenuService.Session.Selected.Id.ToString(), Is.EqualTo("gallery.interactions/gallery.conversation"));
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(2));
      Assert.That(gallery.MenuService.Presenter, Is.TypeOf<GalleryCustomPresenter>(), "Ancestor presentation override must survive deeper navigation");
      yield return Tap(GamepadButton.East);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1));
      Assert.That(gallery.MenuService.Presenter, Is.TypeOf<GalleryCustomPresenter>());
      yield return Tap(GamepadButton.East);
      yield return WaitFor(() => gallery.MenuService.Presenter is RadialMenuPresenter, "Back did not restore the original PieContextMenu presenter");
      Assert.That(gallery.MenuService.Session.Path.Count, Is.Zero);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      AssertContained();
    }

    [UnityTest]
    public IEnumerator NestedWheel_interactions_and_conversation_keep_the_wheel_with_real_gamepad_input()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var session = gallery.MenuService.Session;
      yield return Aim(radial.InnerGeometry.Segments[2]);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.interactions"));
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => session.Path.Count == 1, "Confirm did not enter Interactions.");
      Assert.That(gallery.MenuService.Presenter, Is.SameAs(radial));
      Assert.That(radial.OuterGeometry?.Segments.Count, Is.EqualTo(3));
      Assert.That(session.Rows.Select(row => row.Action.Label.ToString()),
        Is.EqualTo(new[] { "Greet", "Chat", "Conversation" }));

      yield return Aim(radial.OuterGeometry.Segments[2]);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => session.Path.Count == 2, "Confirm did not enter Conversation.");
      Assert.That(gallery.MenuService.Presenter, Is.SameAs(radial));
      Assert.That(radial.OuterGeometry?.Segments.Count, Is.EqualTo(2));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      yield return Tap(GamepadButton.East);
      Assert.That(session.Path.Count, Is.EqualTo(1));
      Assert.That(radial.OuterGeometry?.Segments.Count, Is.EqualTo(3));
      yield return Tap(GamepadButton.East);
      Assert.That(session.Path.Count, Is.Zero);
      Assert.That(radial.OuterGeometry, Is.Null);
    }

    [UnityTest]
    public IEnumerator Pie_interactions_keeps_its_radial_buttons_and_accepts_touch_and_mouse()
    {
      var touch = InputSystem.AddDevice<Touchscreen>();
      try
      {
        gallery.Host.Close();
        gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, touch };
        var styleButton = gallery.GetComponentsInChildren<Button>()
          .Single(button => button.name == MenuGalleryController.PieContextMenu);
        yield return WaitForPresentationLayout();
        yield return TapAt(CenterOf((RectTransform)styleButton.transform), 1);
        yield return WaitFor(() => gallery.MenuService.IsOpen &&
          gallery.Status.text.StartsWith("Style: PieContextMenu"), "Touch did not open the Pie style.");
        var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
        var session = gallery.MenuService.Session;

        yield return WaitForPresentationLayout();
        yield return TapAt(PieButtonPosition("Interactions"), 2);
        yield return WaitFor(() => session.Path.Count == 1, "Touch did not open Interactions.");
        Assert.That(gallery.MenuService.Presenter, Is.SameAs(radial));
        Assert.That(radial.InnerGeometry.Segments.Count, Is.EqualTo(3));
        Assert.That(radial.Root.GetComponentsInChildren<NativeRadialGraphic>(), Is.Empty);

        yield return WaitForPresentationLayout();
        yield return TapAt(PieButtonPosition("Conversation"), 3);
        yield return WaitFor(() => session.Path.Count == 2, "Touch did not open Conversation.");
        Assert.That(gallery.MenuService.Presenter, Is.SameAs(radial));
        Assert.That(radial.InnerGeometry.Segments.Count, Is.EqualTo(2));

        yield return WaitForPresentationLayout();
        yield return TapAt(PieButtonPosition("Back"), 4);
        yield return WaitFor(() => session.Path.Count == 1, "Touch Back did not return to Interactions.");
        yield return WaitForPresentationLayout();
        yield return MouseClick(PieButtonPosition("Conversation"));
        yield return WaitFor(() => session.Path.Count == 2, "Mouse click did not open Conversation.");
        gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, touch };
        yield return WaitForPresentationLayout();
        yield return TapAt(PieButtonPosition("Ask a question"), 5);
        Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
        Assert.That(gallery.State.LastCommand, Does.Contain("gallery.ask"));
      }
      finally { InputSystem.RemoveDevice(touch); }

      IEnumerator TapAt(Vector2 point, int id)
      {
        InputSystem.QueueStateEvent(touch, new TouchState
        { touchId = id, position = point, phase = UnityEngine.InputSystem.TouchPhase.Began });
        yield return null; yield return null;
        InputSystem.QueueStateEvent(touch, new TouchState
        { touchId = id, position = point, phase = UnityEngine.InputSystem.TouchPhase.Ended });
        yield return null; yield return null;
      }

      Vector2 PieButtonPosition(string label)
      {
        var button = FindWidget(label);
        Assert.That(button, Is.Not.Null, label);
        return CenterOf((RectTransform)button.transform);
      }

      Vector2 CenterOf(RectTransform rect)
        => RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
    }

    [UnityTest]
    public IEnumerator List_gamepad_foldout_renders_live_structured_check_state()
    {
      yield return Open(MenuGalleryController.ListContextMenu);
      Assert.That(gallery.MenuService.Session.Select("gallery.settings"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.Zero, "Default list navigation must expand inline");
      Assert.That(HasRow("gallery.settings/gallery.snap", 1), Is.True);
      Assert.That(gallery.MenuService.Session.Select("gallery.settings/gallery.snap"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(gallery.State.IsChecked("gallery.snap"), Is.True);
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      MenuActionWidget snap = FindWidget("Snap to grid");
      Assert.That(snap, Is.Not.Null);
      Assert.That(snap.Check, Is.Not.Null);
      Assert.That(snap.Check.enabled, Is.True, "The prefab's structured check graphic was not updated");
      yield return Tap(GamepadButton.DpadDown);
      Assert.That(gallery.MenuService.Session.Selected.Id.ToString(), Is.EqualTo("gallery.settings/gallery.careful"), "Real D-pad input did not navigate the expanded list");
      Assert.That(gallery.MenuService.Session.Select("gallery.settings"), Is.True);
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(HasRow("gallery.settings/gallery.snap", 1), Is.False);
    }

    [UnityTest]
    public IEnumerator Right_stick_overshoot_selects_and_confirms_the_ends_of_the_child_arc()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      yield return Tap(GamepadButton.RightShoulder);
      var session = gallery.MenuService.Session;
      yield return WaitFor(() => session.Path.Count == 1 && radial.OuterGeometry != null,
        "The right shoulder did not open the Equipment arc while aiming with the right stick.");
      Assert.That(radial.FocusedRing, Is.EqualTo(1));

      var segments = radial.OuterGeometry.Segments;
      var first = segments[0];
      var last = segments[segments.Count - 1];
      yield return Aim(segments[1]);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment/gallery.equip-bow"));

      float direction = Mathf.Sign(first.SweepAngle);
      float beforeStart = (first.StartAngle - direction * 20) * Mathf.Deg2Rad;
      rightStick = new Vector2(Mathf.Cos(beforeStart), Mathf.Sin(beforeStart));
      yield return Send();
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment/gallery.equip-revolver"));

      float afterEnd = (last.StartAngle + last.SweepAngle + direction * 20) * Mathf.Deg2Rad;
      rightStick = new Vector2(Mathf.Cos(afterEnd), Mathf.Sin(afterEnd));
      yield return Send();
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment/gallery.equip-tools"));
      yield return Tap(GamepadButton.South);
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1), "Face South must confirm the aimed action once.");
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
      Assert.That(gallery.State.LastCommand, Does.Contain("gallery.equip-tools"));
    }

    [UnityTest]
    public IEnumerator Gamepad_confirm_back_and_secondary_use_the_real_rebindable_sample_actions()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      Assert.That(gallery.MenuService.Session.Selected.Id.ToString(), Is.EqualTo("gallery.equipment"));
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 1, "Gamepad confirmation did not enter equipment");
      radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      Assert.That(radial.FocusedRing, Is.EqualTo(1));
      yield return Aim(radial.OuterGeometry.Segments[0]);
      Assert.That(gallery.MenuService.Session.Selected.Id.ToString(), Is.EqualTo("gallery.equipment/gallery.equip-revolver"));
      yield return Tap(GamepadButton.DpadRight);
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(1));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      gallery.ToggleCommands();
      yield return null;
      Assert.That(gallery.MenuService.Session.Selected.Evaluate(gallery.MenuService.Session.Context).Enabled, Is.False);
      yield return Tap(GamepadButton.DpadRight);
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(2), "Secondary availability must be independent of primary availability");
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(radial.FocusedRing, Is.EqualTo(1));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "The shoulder cannot accept a disabled action.");
      gallery.ToggleCommands();
      yield return null;
      Assert.That(gallery.MenuService.Session.Selected.Evaluate(gallery.MenuService.Session.Context).Enabled, Is.True);
      yield return Tap(GamepadButton.DpadLeft);
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(3));
      yield return Neutral();
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Neutral stick must not confirm a stale angular target");
      yield return Tap(GamepadButton.East);
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 0, "Back did not return to the parent level");
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      Assert.That(radial.FocusedRing, Is.Zero);
      Assert.That(radial.OuterGeometry, Is.Null);
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
      Assert.That(gallery.State.GameplayMoveEvents, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Held_submenu_requires_right_shoulder_and_restores_gameplay_focus_after_confirm()
    {
      gallery.Host.Close();
      yield return Neutral();
      Button priorControl = null;
      foreach (var control in gallery.Canvas.GetComponentsInChildren<Button>())
        if (control.onClick.GetPersistentEventCount() > 0) { priorControl = control; break; }
      Assert.That(priorControl, Is.Not.Null, "Saved scene has no authored gallery control");
      EventSystem.current.SetSelectedGameObject(priorControl.gameObject);
      bool priorNativeNavigation = EventSystem.current.sendNavigationEvents;
      yield return Hold(GamepadButton.LeftShoulder, true);
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Bound gamepad hold did not open the wheel");
      string focusAtClose = null;
      gallery.MenuService.Session.Closed += () => focusAtClose = EventSystem.current.currentSelectedGameObject?.name;
      Assert.That(gallery.MenuService.Presenter, Is.TypeOf<RadialMenuPresenter>());
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1));
      radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[0]);
      Assert.That(gallery.MenuService.Session.Selected.Id.ToString(), Is.EqualTo("gallery.equipment/gallery.equip-revolver"));
      Assert.That(gallery.State.GameplayMoveEvents, Is.Zero, "Menu analog input also moved the player while the wheel was open");
      var hint = radial.Root.GetComponentInChildren<MenuCenterWidget>().BindingHint;
      string confirm = gallery.PromptService.Resolve(gallery.RuntimeActions.FindAction("Menu/Submit"), InputPromptStyle.Glyph);
      Assert.That(confirm, Is.Not.Empty);
      Assert.That(hint.text, Does.Contain(confirm).And.Not.Contain("Release"),
        "A nested command should show the actual confirm binding while the opener is held.");
      yield return Hold(GamepadButton.LeftShoulder, false);
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(hint.text, Does.Contain(confirm).And.Not.Contain("Release"));
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Right shoulder did not confirm the nested command.");
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
      Assert.That(gallery.State.LastCommand, Does.Contain("Revolver"));
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero, "Menu confirmation also fired the gameplay action");
      Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(priorControl.gameObject),
        "Closing the menu did not restore previous focus; Closed callback=" + focusAtClose
        + ", native move=" + gallery.InputModule.move.action.ReadValue<Vector2>());
      Assert.That(EventSystem.current.sendNavigationEvents, Is.False,
        "The stick that selected the menu action must stay fenced from native navigation until neutral.");
      yield return Neutral();
      yield return WaitFor(() => EventSystem.current.sendNavigationEvents == priorNativeNavigation,
        "Native navigation did not restore after the select stick returned to neutral");
      Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(priorControl.gameObject),
        "The held selection stick must not move the restored focus.");
      EventSystem.current.SetSelectedGameObject(null); // Return focus to gameplay before testing its restored Submit binding.
      yield return Tap(GamepadButton.South);
      Assert.That(gallery.State.GameplayFireEvents, Is.EqualTo(1), "Prior gameplay Fire state was not restored");
      yield return Stick(Vector2.up);
      Assert.That(gallery.State.GameplayMoveEvents, Is.GreaterThan(0), "Prior gameplay Move state was not restored");
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
    }

    [UnityTest]
    public IEnumerator Hold_release_without_an_angular_target_cancels_without_executing()
    {
      gallery.Host.Close(); yield return Neutral();
      yield return Hold(GamepadButton.LeftShoulder, true);
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Hold did not open the authored WheelContextMenu profile");
      yield return Hold(GamepadButton.LeftShoulder, false);
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Neutral hold release did not cancel");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Corner_hints_switch_between_hold_and_the_live_confirm_and_back_glyphs()
    {
      gallery.Host.Close();
      mouse = InputSystem.AddDevice<Mouse>();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, keyboard };
      var prompts = (InputPromptService)gallery.PromptService;
      prompts.SetContext(new InputPromptContext(keyboard));
      yield return WaitForPresentationLayout();

      string[] VisibleHints() => gallery.CommandHud.Rows.Where(row => row.LabelTarget.gameObject.activeInHierarchy)
        .Select(row => row.Label).ToArray();

      string Hint(string label) => gallery.CommandHud.Rows.Single(row => row.Label == label).GlyphTarget.text;

      string Glyph(string path, InputDevice device) => prompts.Resolve(gallery.RuntimeActions.FindAction(path, true),
        InputPromptStyle.Glyph, new InputPromptContext(device));

      Assert.That(VisibleHints(), Is.EqualTo(new[] { "Hold" }));
      Assert.That(Hint("Hold"), Is.EqualTo(Glyph("Shared/HoldWheel", keyboard)).And.Contains("<sprite"));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Holding Tab did not open the wheel.");
      yield return WaitForPresentationLayout();
      Assert.That(VisibleHints(), Is.EqualTo(new[] { "Confirm", "Back" }));
      Assert.That(Hint("Confirm"), Is.EqualTo(Glyph("UI/Click", mouse)).And.Contains("<sprite"));
      Assert.That(Hint("Back"), Is.EqualTo(Glyph("Menu/Back", mouse)).And.Contains("<sprite"));

      prompts.SetContext(new InputPromptContext(gamepad));
      Assert.That(Hint("Confirm"), Is.EqualTo(Glyph("Menu/Submit", gamepad)).And.Contains("<sprite"));
      Assert.That(Hint("Back"), Is.EqualTo(Glyph("Menu/Back", gamepad)).And.Contains("<sprite"));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Releasing with no aim did not close the wheel.");
      yield return WaitForPresentationLayout();
      Assert.That(VisibleHints(), Is.EqualTo(new[] { "Hold" }));
      Assert.That(Hint("Hold"), Is.EqualTo(Glyph("Shared/HoldWheel", gamepad)).And.Contains("<sprite"));
      prompts.SetContext(null);
    }

    [UnityTest]
    public IEnumerator List_equipment_updates_weapon_glyphs_and_keeps_ammunition_collapsed()
    {
      yield return Open(MenuGalleryController.ListContextMenu);
      keyboard = InputSystem.AddDevice<Keyboard>();
      mouse = InputSystem.AddDevice<Mouse>();
      var asset = gallery.InputModule.actionsAsset;
      asset.devices = new InputDevice[] { gamepad, keyboard, mouse };
      var prompts = (InputPromptService)gallery.PromptService;
      prompts.SetContext(new InputPromptContext(keyboard));
      var session = gallery.MenuService.Session;
      const string equipment = "gallery.equipment";
      const string revolver = "gallery.equipment/gallery.equip-revolver";
      const string bow = "gallery.equipment/gallery.equip-bow";
      var root = gallery.MenuService.Presenter.Root;

      Button Control(string name) => root.GetComponentsInChildren<Button>()
        .SingleOrDefault(button => button.name == name);
      Vector2 Center(Button button)
      {
        Assert.That(button, Is.Not.Null);
        var rect = (RectTransform)button.transform;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
      }

      yield return WaitForPresentationLayout();
      Assert.That(FindWidget("Service Revolver"), Is.Null, "Equipment must start collapsed.");
      yield return MouseClick(Center(Control("Disclosure " + equipment)));
      yield return WaitFor(() => FindWidget("Service Revolver") != null,
        "The equipment disclosure must reveal the live weapon name as its main row label.");
      asset.devices = new InputDevice[] { gamepad, keyboard, mouse };
      Assert.That(session.Select(revolver), Is.True);
      yield return WaitForPresentationLayout();
      var row = FindWidget("Service Revolver");
      var original = row.ActionImage.sprite;
      Assert.That(Control("Disclosure " + bow), Is.Not.Null);
      var previous = Control("Previous weapon " + revolver);
      var next = Control("Next weapon " + revolver);
      Assert.That(previous, Is.Not.Null);
      Assert.That(next, Is.Not.Null);
      Assert.That(previous.GetComponent<MenuActionWidget>().BindingHint.text, Is.EqualTo(
        prompts.ResolvePath("<Keyboard>/q", InputPromptStyle.Glyph, new InputPromptContext(keyboard))));
      Assert.That(next.GetComponent<MenuActionWidget>().BindingHint.text, Is.EqualTo(
        prompts.ResolvePath("<Keyboard>/e", InputPromptStyle.Glyph, new InputPromptContext(keyboard))));
      Assert.That(root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Option list"), Is.False);

      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
      yield return null; yield return null;
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitFor(() => FindWidget("Military Pistol") != null, "E did not refresh the visible weapon name.");
      Assert.That(FindWidget("Military Pistol").ActionImage.sprite, Is.Not.SameAs(original));

      yield return MouseClick(Center(Control("Previous weapon " + revolver)));
      yield return WaitFor(() => FindWidget("Service Revolver") != null, "The Q glyph was not an actionable control.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Weapon cycling must not equip the weapon.");
      yield return MouseClick(Center(Control("Disclosure " + revolver)));
      yield return WaitFor(() => root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Option list"),
        "The ammunition disclosure did not reveal the shared option list.");
      Assert.That(root.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "Normal"), Is.True);
      Assert.That(root.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "24 / 60"), Is.True);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      AssertContained();
      var panel = root.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Option list");
      var optionCorners = new Vector3[4];
      var followingCorners = new Vector3[4];
      panel.GetWorldCorners(optionCorners);
      ((RectTransform)FindWidget("Short Bow").transform).GetWorldCorners(followingCorners);
      Assert.That(optionCorners[0].y, Is.GreaterThanOrEqualTo(followingCorners[1].y - .1f),
        "The ammunition drawer must fit before the next equipment row.");

      asset.devices = new InputDevice[] { gamepad, keyboard, mouse };
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.X));
      yield return null; yield return null;
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitFor(() => root.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "Incendiary"),
        "Ammunition cycling did not refresh the expanded option label.");
      yield return MouseClick(Center(Control("Disclosure " + revolver)));
      Assert.That(root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Option list"), Is.False);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(session.Select(revolver), Is.True);
      yield return Stick(Vector2.right);
      yield return WaitFor(() => root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Option list"),
        "Controller navigation must be able to open the drawer.");
      yield return Stick(Vector2.zero);
      yield return Tap(GamepadButton.East);
      Assert.That(root.GetComponentsInChildren<RectTransform>().Any(rect => rect.name == "Option list"), Is.False);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo(revolver));
      asset.devices = new InputDevice[] { gamepad, keyboard, mouse };
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Confirm must still equip the weapon.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
      Assert.That(gallery.State.LastCommand, Does.StartWith("Service Revolver"));
      prompts.SetContext(null);
    }

    [UnityTest]
    public IEnumerator Hovered_branch_and_corner_share_the_primary_confirm_glyph_and_fallback()
    {
      gallery.Host.Close();
      mouse = InputSystem.AddDevice<Mouse>();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, keyboard };
      var prompts = (InputPromptService)gallery.PromptService;
      prompts.SetContext(new InputPromptContext(keyboard));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Holding Tab did not open the wheel.");
      yield return WaitForPresentationLayout();

      var presenter = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var branch = RectTransformUtility.WorldToScreenPoint(null,
        presenter.Root.TransformPoint(presenter.InnerGeometry.Segments[0].ContentAnchor));
      InputSystem.QueueStateEvent(mouse, new MouseState { position = branch });
      yield return WaitFor(() => gallery.MenuService.Session.Selected?.Id.Value == "gallery.build",
        "Hovering Build did not select the submenu.");
      yield return WaitForPresentationLayout();

      MenuCenterWidget Center() => gallery.MenuService.Presenter.Root.GetComponentInChildren<MenuCenterWidget>();
      var corner = gallery.CommandHud.Rows.Single(row => row.Label == "Confirm").GlyphTarget;
      var submit = gallery.RuntimeActions.FindAction("Menu/Submit", true);
      var click = gallery.RuntimeActions.FindAction("UI/Click", true);
      string Glyph(InputAction action, InputDevice device) => prompts.Resolve(action, InputPromptStyle.Glyph,
        new InputPromptContext(device));

      void Expect(string glyph)
      {
        Assert.That(glyph, Does.Contain("<sprite"));
        Assert.That(corner.text, Is.EqualTo(glyph));
        Assert.That(Center()?.BindingHint.text, Is.EqualTo(prompts.Localize("menu.prompt.confirm", "Confirm {0}", glyph)));
      }

      Expect(Glyph(click, mouse));
      // Rebinding can cancel the native hold action. End the gesture before exercising live override refresh.
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitForPresentationLayout();
      Assert.That(gallery.MenuService.IsOpen, Is.True, "Releasing on a branch preserves explicit confirmation.");
      int left = Enumerable.Range(0, click.bindings.Count).Single(i => click.bindings[i].path == "<Mouse>/leftButton");
      click.ApplyBindingOverride(left, string.Empty);
      Assert.That(click.bindings[left].effectivePath, Is.Empty);
      _ = click.controls.Count;
      string enter = Glyph(submit, keyboard);
      yield return WaitForPresentationLayout();
      Assert.That(gallery.MenuService.Session?.Selected?.Id.Value, Is.EqualTo("gallery.build"));
      Expect(enter);

      click.RemoveBindingOverride(left);
      prompts.SetContext(new InputPromptContext(gamepad));
      Expect(Glyph(submit, gamepad));
      int shoulder = Enumerable.Range(0, submit.bindings.Count)
        .Single(i => submit.bindings[i].path == "<Gamepad>/rightShoulder");
      submit.ApplyBindingOverride(shoulder, string.Empty);
      _ = submit.controls.Count;
      string south = prompts.ResolvePath("<Gamepad>/buttonSouth", InputPromptStyle.Glyph, new InputPromptContext(gamepad));
      yield return WaitFor(() => corner.text == south && Center()?.BindingHint.text.EndsWith(south, StringComparison.Ordinal) == true,
        "Unbinding right shoulder did not refresh both prompts.");
      Expect(south);
      submit.RemoveBindingOverride(shoulder);

      prompts.SetContext(new InputPromptContext(keyboard));
      click.ApplyBindingOverride(left, "<Mouse>/middleButton");
      _ = click.controls.Count;
      string middle = prompts.ResolvePath("<Mouse>/middleButton", InputPromptStyle.Glyph, new InputPromptContext(mouse));
      yield return WaitFor(() => corner.text == middle && Center()?.BindingHint.text.EndsWith(middle, StringComparison.Ordinal) == true,
        "Rebinding pointer Confirm did not refresh both prompts.");
      Expect(middle);
      InputSystem.QueueStateEvent(mouse, new MouseState { position = branch }.WithButton(MouseButton.Middle));
      yield return null; yield return null;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = branch });
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 1, "Rebound middle click did not enter Build.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);

      prompts.SetContext(null);
    }

    [UnityTest]
    public IEnumerator Right_click_backs_one_level_and_escape_steps_back_with_the_pointer_binding_unbound()
    {
      yield return Open(MenuGalleryController.PieContextMenu);
      mouse = InputSystem.AddDevice<Mouse>();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, keyboard };
      var prompts = (InputPromptService)gallery.PromptService;
      prompts.SetContext(new InputPromptContext(keyboard));
      var session = gallery.MenuService.Session;
      yield return session.EnterSubmenuAsync("gallery.build").ToCoroutine();
      yield return session.EnterSubmenuAsync("gallery.build/gallery.doors").ToCoroutine();
      yield return WaitForPresentationLayout();
      Assert.That(session.Path.Count, Is.EqualTo(2));

      Vector2 point = new Vector2(Screen.width * .5f, Screen.height * .5f);
      IEnumerator RightClick()
      {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Right));
        yield return null; yield return null;
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
        yield return null; yield return null;
      }

      yield return RightClick();
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(session.Path.Count, Is.EqualTo(1), "Right click must go back exactly one level.");
      yield return WaitForPresentationLayout();
      var localBack = FindWidget("Back");
      Assert.That(localBack, Is.Not.Null);
      string rightGlyph = prompts.ResolvePath("<Mouse>/rightButton", InputPromptStyle.Glyph, new InputPromptContext(mouse));
      Assert.That(rightGlyph, Does.Contain("<sprite"));
      Assert.That(localBack.BindingHint.text, Is.EqualTo(rightGlyph));

      var back = gallery.RuntimeActions.FindAction("Menu/Back", true);
      int right = Enumerable.Range(0, back.bindings.Count).Single(i => back.bindings[i].path == "<Mouse>/rightButton");
      back.ApplyBindingOverride(right, string.Empty);
      _ = back.controls.Count;
      string escape = prompts.Resolve(back, InputPromptStyle.Glyph, new InputPromptContext(keyboard));
      yield return WaitFor(() => localBack.BindingHint.text == escape, "Unbinding right click did not refresh Back.");
      Assert.That(escape, Does.Contain("<sprite"));
      Assert.That(localBack.BindingHint.text, Is.EqualTo(escape));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
      yield return WaitFor(() => session.Path.Count == 0, "Escape did not return to the root.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitForPresentationLayout();
      var cornerBack = gallery.CommandHud.Rows.Single(row => row.Label == "Back").GlyphTarget;
      Assert.That(cornerBack.text, Is.EqualTo(escape));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Escape at the root did not cancel.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitForPresentationLayout();
      back.RemoveBindingOverride(right);

      yield return RightClick();
      Assert.That(gallery.MenuService.IsOpen, Is.True, "Right click while closed must open the menu.");
      Assert.That(cornerBack.text, Is.EqualTo(rightGlyph));
      yield return RightClick();
      Assert.That(gallery.MenuService.IsOpen, Is.False, "Right click at the root must close the menu.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      prompts.SetContext(null);
    }

    [UnityTest]
    public IEnumerator Touch_long_press_opens_persistently_and_taps_navigate()
    {
      yield return Open(MenuGalleryController.PieContextMenu);
      gallery.Host.Close();
      hudTouchscreen = InputSystem.AddDevice<Touchscreen>();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { hudTouchscreen, keyboard };
      var center = new Vector2(Screen.width * .5f, Screen.height * .5f);

      void Touch(int id, Vector2 position, UnityEngine.InputSystem.TouchPhase phase)
      {
        InputSystem.QueueStateEvent(hudTouchscreen, new TouchState { touchId = id, position = position, phase = phase });
      }
      IEnumerator Tap(string label, int id)
      {
        var widget = FindWidget(label);
        Assert.That(widget, Is.Not.Null, label);
        var rect = (RectTransform)widget.Button.transform;
        var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        AssertTopRaycastIsInside(point, widget.transform);
        Touch(id, point, UnityEngine.InputSystem.TouchPhase.Began);
        yield return null; yield return null;
        Touch(id, point, UnityEngine.InputSystem.TouchPhase.Ended);
        yield return null; yield return null;
      }

      Touch(81, center, UnityEngine.InputSystem.TouchPhase.Began);
      yield return null;
      Touch(81, center, UnityEngine.InputSystem.TouchPhase.Ended);
      yield return new WaitForSecondsRealtime(.5f);
      Assert.That(gallery.MenuService.IsOpen, Is.False, "A short tap must leave the closed menu alone.");

      var openAction = gallery.RuntimeActions.FindAction("Shared/OpenContext", true);
      double heldSeconds = 0;
      void CaptureHold(InputAction.CallbackContext callback) => heldSeconds = callback.duration;
      openAction.performed += CaptureHold;
      try
      {
        Touch(82, center, UnityEngine.InputSystem.TouchPhase.Began);
        yield return WaitFor(() => gallery.MenuService.IsOpen, "Holding a touch did not open the selected menu.");
        Assert.That(heldSeconds, Is.GreaterThanOrEqualTo(.44), "The opening action must wait for its authored threshold.");
      }
      finally { openAction.performed -= CaptureHold; }
      Touch(82, center, UnityEngine.InputSystem.TouchPhase.Ended);
      yield return WaitForPresentationLayout();
      Assert.That(gallery.MenuService.IsOpen, Is.True, "Lifting the opening finger must keep the touch menu open.");
      var session = gallery.MenuService.Session;
      Assert.That(session.Path.Count, Is.Zero);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);

      var click = gallery.RuntimeActions.FindAction("UI/Click", true);
      int touchPresses = 0;
      void RecordPress(InputAction.CallbackContext callback)
      {
        if (callback.control.device == hudTouchscreen && callback.ReadValue<float>() >= .5f)
          touchPresses++;
      }
      click.performed += RecordPress;
      try { yield return Tap("Build", 83); }
      finally { click.performed -= RecordPress; }
      Assert.That(touchPresses, Is.GreaterThan(0), "The next touch should reach the shared pointer submit action.");
      yield return WaitFor(() => session.Path.Count == 1, "The touch reached pointer submit but did not enter the submenu.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
      yield return WaitFor(() => session.Path.Count == 0, "The Back binding must step out one level.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitForPresentationLayout();

      yield return Tap("Build", 84);
      yield return WaitFor(() => session.Path.Count == 1, "Could not reopen the submenu with a tap.");
      yield return WaitForPresentationLayout();
      yield return Tap("Back", 85);
      yield return WaitFor(() => session.Path.Count == 0, "The on-screen Back button must step out one level.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Corner_buttons_open_confirm_and_back_with_mouse_and_touch()
    {
      gallery.Host.Close();
      mouse = InputSystem.AddDevice<Mouse>();
      hudTouchscreen = InputSystem.AddDevice<Touchscreen>();
      var actionAsset = gallery.InputModule.actionsAsset;
      actionAsset.devices = new InputDevice[] { gamepad, mouse, hudTouchscreen };
      int contacts = 0;

      IEnumerator Press(string label, bool useTouch)
      {
        yield return WaitForPresentationLayout();
        var row = gallery.CommandHud.Rows.Single(item => item.Label == label);
        var rect = (RectTransform)row.LabelTarget.transform.parent;
        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        if (!useTouch)
        {
          yield return MouseClick(point);
          actionAsset.devices = new InputDevice[] { gamepad, mouse, hudTouchscreen };
          yield break;
        }
        int id = ++contacts;
        InputSystem.QueueStateEvent(hudTouchscreen, new TouchState
          { touchId = id, position = point, phase = UnityEngine.InputSystem.TouchPhase.Began });
        yield return null; yield return null;
        InputSystem.QueueStateEvent(hudTouchscreen, new TouchState
          { touchId = id, position = point, phase = UnityEngine.InputSystem.TouchPhase.Ended });
        yield return null; yield return null;
      }

      for (int i = 0; i < 2; i++)
      {
        bool useTouch = i != 0;
        yield return Press("Hold", useTouch);
        Assert.That(gallery.MenuService.IsOpen, Is.True, "Hold must open the wheel when its HUD button is pressed.");
        var session = gallery.MenuService.Session;
        Assert.That(session.CycleWheel(1), Is.True);
        yield return WaitForPresentationLayout();
        var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
        yield return Aim(radial.InnerGeometry.Segments[1]);
        Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.wall"));
        yield return Press("Confirm", useTouch);
        Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(i + 1), "Confirm must execute the current selection once.");
        Assert.That(gallery.MenuService.IsOpen, Is.False);
        yield return Neutral();

        yield return Press("Hold", useTouch);
        Assert.That(gallery.MenuService.IsOpen, Is.True);
        yield return Press("Back", useTouch);
        Assert.That(gallery.MenuService.IsOpen, Is.False);
        Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(i + 1));
      }
    }

    [UnityTest]
    public IEnumerator Scale_actions_show_live_glyphs_and_hold_to_reset()
    {
      gallery.Host.Close();
      keyboard = InputSystem.AddDevice<Keyboard>();
      mouse = InputSystem.AddDevice<Mouse>();
      gallery.RuntimeActions.devices = new InputDevice[] { keyboard, gamepad, mouse };
      var strip = gallery.ScaleActions;
      Assert.That(strip, Is.Not.Null);
      var increase = strip.Actions[1];
      var reset = strip.Actions[2];
      var text = reset.GetComponentInChildren<TMP_Text>();
      var prompts = (InputPromptService)gallery.PromptService;
      prompts.SetContext(new InputPromptContext(keyboard));
      yield return WaitForPresentationLayout();

      Vector2 Point(GlyphInputAction action)
      {
        var rect = (RectTransform)action.transform;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
      }

      bool At(float scale) => Mathf.Approximately(gallery.ScaleCanvas.RequestedUserScale, scale);
      Vector2 increasePoint = Point(increase);
      AssertTopRaycastIsInside(increasePoint, (RectTransform)increase.transform);
      yield return MouseClick(increasePoint);
      Assert.That(At(1.25f), Is.True, "An instant action must change scale exactly once per click.");
      gallery.RuntimeActions.devices = new InputDevice[] { keyboard, gamepad, mouse };

      var resetAction = gallery.RuntimeActions.FindAction("Shared/ResetScale", true);
      string initialPrompt = text.text;
      Assert.That(initialPrompt, Does.Contain("Reset scale").And.Contain("<sprite"));
      resetAction.ApplyBindingOverride(0, "<Keyboard>/g");
      yield return WaitFor(() => text.text != initialPrompt &&
        text.text.Contains(prompts.Resolve(resetAction, InputPromptStyle.Glyph)),
        "The reset glyph did not follow the live rebind.");
      Assert.That(text.text, Does.Contain("<sprite"), "The rebound key should use a TMP glyph.");
      var progress = reset.GetComponentInChildren<InputHoldGlyphProgress>(true);
      Assert.That(progress, Is.Not.Null);
      Assert.That(progress.ResolvedShape, Is.EqualTo(InputHoldGlyphShape.Rectangle));

      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
      yield return WaitFor(() => progress.Progress > 0 && progress.Progress < 1,
        "A keyboard hold did not draw progress around the rebound keycap.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitFor(() => progress.Progress == 0, "An early release did not clear hold progress.");
      Assert.That(At(1.25f), Is.True, "An early keyboard release must leave scale unchanged.");

      var resetPoint = Point(reset);
      AssertTopRaycastIsInside(resetPoint, (RectTransform)reset.transform);
      InputSystem.QueueStateEvent(mouse, new MouseState { position = resetPoint, buttons = 1 });
      yield return WaitFor(() => At(1f), "Holding the reset hit area with the mouse did not reset scale.");
      gallery.IncreaseScale();
      yield return new WaitForSecondsRealtime(gallery.ResetScaleActivation.HoldSeconds);
      Assert.That(At(1.25f), Is.True, "Continuing to hold the pointer must not invoke Reset a second time.");
      InputSystem.QueueStateEvent(mouse, new MouseState { position = resetPoint });
      yield return null;

      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
      yield return WaitFor(() => progress.Progress >= .3f && progress.Progress < 1,
        "The rebound keyboard control did not start a second hold.");
      CaptureScaleAction("keyboard-hold");
      yield return WaitFor(() => At(1f), "A full hold on the rebound keyboard control did not reset scale.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return null;
      gallery.IncreaseScale();

      prompts.SetContext(new InputPromptContext(gamepad));
      yield return WaitFor(() => progress.ResolvedShape == InputHoldGlyphShape.Circle,
        "A controller face button should display a circular outline.");
      yield return Hold(GamepadButton.West, true);
      yield return WaitFor(() => progress.Progress >= .3f && progress.Progress < 1,
        "The controller hold did not draw progress.");
      CaptureScaleAction("controller-hold");
      yield return WaitFor(() => At(1f), "A full controller hold did not reset scale.");
      yield return Hold(GamepadButton.West, false);
      Assert.That(gallery.MenuService.IsOpen, Is.False);
    }

    private void CaptureScaleAction(string name)
    {
      var folder = Environment.GetEnvironmentVariable("MTK_GALLERY_GLYPH_CAPTURE");
      if (string.IsNullOrEmpty(folder)) return;
      // A batch Play Mode run has no Game view back buffer for ScreenCapture.
      var canvas = gallery.Canvas;
      var previousMode = canvas.renderMode;
      var previousCamera = canvas.worldCamera;
      float previousDistance = canvas.planeDistance;
      var previousTarget = RenderTexture.active;
      var camera = new GameObject("Gallery capture camera").AddComponent<Camera>();
      camera.enabled = false;
      camera.clearFlags = CameraClearFlags.SolidColor;
      camera.backgroundColor = new Color(.055f, .045f, .036f);
      var target = RenderTexture.GetTemporary(1920, 1080, 24);
      var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
      try
      {
        camera.targetTexture = target;
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = camera;
        canvas.planeDistance = 1;
        Canvas.ForceUpdateCanvases();
        camera.Render();
        RenderTexture.active = target;
        pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        pixels.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, name + ".png"), pixels.EncodeToPNG());
      }
      finally
      {
        canvas.renderMode = previousMode;
        canvas.worldCamera = previousCamera;
        canvas.planeDistance = previousDistance;
        RenderTexture.active = previousTarget;
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(target);
        Object.Destroy(camera.gameObject);
        Object.Destroy(pixels);
      }
    }

    [UnityTest]
    public IEnumerator Touch_hold_on_reset_stays_with_the_scale_strip()
    {
      gallery.Host.Close();
      hudTouchscreen = InputSystem.AddDevice<Touchscreen>();
      gallery.RuntimeActions.devices = new InputDevice[] { gamepad, hudTouchscreen };
      gallery.IncreaseScale();
      yield return WaitForPresentationLayout();
      var reset = (RectTransform)gallery.ScaleActions.Actions[2].transform;
      Vector2 point = RectTransformUtility.WorldToScreenPoint(null, reset.TransformPoint(reset.rect.center));
      AssertTopRaycastIsInside(point, reset);
      InputSystem.QueueStateEvent(hudTouchscreen, new TouchState
      { touchId = 1, position = point, phase = UnityEngine.InputSystem.TouchPhase.Began });
      yield return WaitFor(() => gallery.MenuService.IsOpen || Mathf.Approximately(gallery.ScaleCanvas.RequestedUserScale, 1f),
        "Holding Reset on a touchscreen did not apply the default scale.");
      Assert.That(gallery.MenuService.IsOpen, Is.False, "A hold on a scale control belongs to the strip.");
      InputSystem.QueueStateEvent(hudTouchscreen, new TouchState
      { touchId = 1, position = point, phase = UnityEngine.InputSystem.TouchPhase.Ended });
      yield return null;
      Assert.That(gallery.ScaleCanvas.RequestedUserScale, Is.EqualTo(1f));
    }

    [UnityTest]
    public IEnumerator Saved_sidebar_buttons_switch_the_theme_and_style()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var buttons = gallery.GetComponentsInChildren<Button>();
      var themeButton = Array.Find(buttons, button => button.onClick.GetPersistentEventCount() > 0 && button.onClick.GetPersistentMethodName(0) == "ToggleTheme");
      var nextStyleButton = Array.Find(buttons, button => button.onClick.GetPersistentEventCount() > 0 && button.onClick.GetPersistentMethodName(0) == "NextStyle");
      Assert.That(themeButton, Is.Not.Null);
      Assert.That(nextStyleButton, Is.Not.Null);
      Assert.That(gallery.CommandHud.Rows.Select(row => row.Label), Is.EqualTo(new[] { "Hold", "Confirm", "Back" }));

      Vector2 Point(Button button)
      {
        var rect = (RectTransform)button.transform;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
      }
      var originalTheme = gallery.StandaloneTheme.Current;
      yield return MouseClick(Point(themeButton));
      Assert.That(gallery.StandaloneTheme.Current, Is.Not.SameAs(originalTheme));
      yield return MouseClick(Point(nextStyleButton));
      yield return WaitFor(() => gallery.MenuService.IsOpen && gallery.Status.text.StartsWith("Style: PieContextMenu"),
        "Next style did not open the next presentation");
    }

    [UnityTest]
    public IEnumerator Saved_wheel_group_controls_cycle_root_actions_in_the_same_session()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      yield return WaitForPresentationLayout();
      var session = gallery.MenuService.Session;
      var root = gallery.MenuService.Presenter.Root;
      var next = FindWidget("Next");
      Assert.That(next, Is.Not.Null, "The grouped wheel needs a clickable Next control.");
      Assert.That(FindWidget("Previous"), Is.Null, "Use one forward-only control for the gallery tabs.");
      Assert.That(session.CycleWheel(-1), Is.False);
      var names = (RectTransform)root.Find("Wheel names");
      Assert.That(names, Is.Not.Null);
      var nextRect = (RectTransform)next.transform;
      Assert.That(next.Label.isActiveAndEnabled, Is.False);
      Assert.That(next.BindingHint.isActiveAndEnabled, Is.True);
      Assert.That(next.BindingHint.text,
        Is.EqualTo(gallery.PromptService.Resolve(gallery.RuntimeActions.FindAction("Menu/NextWheel"), InputPromptStyle.Glyph)));
      Assert.That(nextRect.anchoredPosition.x, Is.EqualTo(names.anchoredPosition.x).Within(.01f));
      Assert.That(nextRect.anchoredPosition.y + nextRect.rect.yMin, Is.GreaterThan(names.anchoredPosition.y + names.rect.yMax));

      var nextPoint = RectTransformUtility.WorldToScreenPoint(null, nextRect.TransformPoint(nextRect.rect.center));
      AssertTopRaycastIsInside(nextPoint, nextRect);
      yield return MouseClick(nextPoint);
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(session.Path, Is.Empty);
      Assert.That(HasRow("gallery.doors", 0), Is.True, "Next should show the Workshop root actions.");
      Assert.That(session.Selected, Is.Null, "Cycling must discard the prior selection.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, keyboard };
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.C, Key.Z));
      yield return null;
      Assert.That(session.ActiveWheel.Id, Is.EqualTo("workshop"));
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
      yield return WaitFor(() => session.ActiveWheel.Id == "equipment", "R did not advance to Equipment");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return null;
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
      yield return WaitFor(() => session.ActiveWheel.Id == "actions", "R did not wrap to Actions");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return null;

      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      Assert.That(FindWidget("Previous"), Is.Null);
      Assert.That(FindWidget("Next"), Is.Null);
    }

    [UnityTest]
    public IEnumerator Pie_equipment_exposes_independent_weapon_and_option_controls()
    {
      yield return Open(MenuGalleryController.PieContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var session = gallery.MenuService.Session;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment"));
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => session.Path.Count == 1, "Pie did not open Equipment.");
      yield return Aim(radial.InnerGeometry.Segments[0]);

      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, keyboard };
      IEnumerator Press(Key key)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
      }

      var original = FindWidget("Service Revolver");
      Assert.That(original?.ActionImage?.sprite, Is.Not.Null);
      var originalImage = original.ActionImage.sprite;
      yield return Press(Key.E);
      var updated = FindWidget("Military Pistol");
      Assert.That(updated, Is.Not.Null, "The active choice must rename the Pie button.");
      Assert.That(updated.ActionImage?.sprite, Is.Not.Null.And.Not.SameAs(originalImage));
      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center, Is.Not.Null, "Pie equipment needs a visible option picker for the selected item.");
      var option = center.GetComponentsInChildren<TMP_Text>().Single(text => text.name == "Selected option");
      Assert.That(option.text, Is.EqualTo("Normal"));
      yield return Press(Key.Z);
      Assert.That(option.text, Is.EqualTo("Explosive"));
      Assert.That(FindWidget("Military Pistol"), Is.Not.Null);
      yield return Press(Key.Q);
      Assert.That(FindWidget("Service Revolver"), Is.Not.Null);
      Assert.That(option.text, Is.EqualTo("Explosive"));
      yield return Press(Key.X);
      Assert.That(option.text, Is.EqualTo("Normal"));
      yield return WaitForPresentationLayout();
      Assert.That(center.GetComponentsInChildren<MenuActionWidget>().Any(widget =>
        widget.name == "Previous option" && widget.BindingHint.text.Contains("keycap-z")), Is.True);
      Assert.That(center.GetComponentsInChildren<MenuActionWidget>().Any(widget =>
        widget.name == "Next option" && widget.BindingHint.text.Contains("keycap-x")), Is.True);
      Assert.That(radial.Root.GetComponentsInChildren<MenuActionWidget>().Any(widget =>
        widget.name == "Previous choice" && widget.BindingHint.text.Contains("keycap-q")), Is.True);
      Assert.That(radial.Root.GetComponentsInChildren<MenuActionWidget>().Any(widget =>
        widget.name == "Next choice" && widget.BindingHint.text.Contains("keycap-e")), Is.True);
      var centerRect = (RectTransform)center.transform;
      var corners = new Vector3[4];
      Rect Bounds(RectTransform rect)
      {
        rect.GetWorldCorners(corners);
        return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
      }
      var centerBounds = Bounds(centerRect);
      foreach (var label in new[] { "Service Revolver", "Short Bow", "Tools" })
      {
        var card = FindWidget(label);
        Assert.That(card, Is.Not.Null);
        Assert.That(centerBounds.Overlaps(Bounds((RectTransform)card.transform)), Is.False,
          "The center information must clear the " + label + " button.");
      }
      Assert.That(session.Path.Count, Is.EqualTo(1));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      AssertContained();
    }

    [UnityTest]
    public IEnumerator Saved_wheel_uses_z_x_for_ammo_and_q_e_for_weapon()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var session = gallery.MenuService.Session;
      Assert.That(session.CycleWheel(1), Is.True);
      Assert.That(session.CycleWheel(1), Is.True);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[0]);
      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center.Label.text, Is.EqualTo("Revolver"));
      var optionTitle = center.GetComponentsInChildren<TMP_Text>().SingleOrDefault(text => text.name == "Selected option");
      Assert.That(optionTitle, Is.Not.Null, "The selected equipment displays a reusable center options list.");
      var optionDetail = center.GetComponentsInChildren<TMP_Text>().SingleOrDefault(text => text.name == "Option detail");
      Assert.That(optionDetail, Is.Not.Null, "Show the selected option's optional value below the icons.");
      Assert.That(optionDetail.text, Is.EqualTo("24 / 60"));
      var revolverImage = center.ActionImage.sprite;
      Assert.That(revolverImage, Is.Not.Null);
      var wedge = radial.Root.GetComponentsInChildren<MenuActionWidget>()
        .Single(widget => widget != center && widget.ActionImage != null && widget.ActionImage.sprite == revolverImage);
      var options = center.GetComponentsInChildren<Image>().Where(image => image.name == "Option icon").ToArray();
      Assert.That(options, Has.Length.EqualTo(3));
      Assert.That(options.All(image => image.sprite != null), Is.True);
      Assert.That(options[0].color.a, Is.GreaterThan(options[1].color.a));

      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, keyboard };
      IEnumerator Press(Key key)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
      }

      yield return Press(Key.Z);
      Assert.That(optionTitle.text, Is.EqualTo("Explosive"), "Z wraps to the previous option.");
      Assert.That(optionDetail.text, Is.EqualTo("6 / 12"));
      yield return WaitForPresentationLayout();
      Assert.That(optionTitle.textInfo.characterInfo.Take(optionTitle.textInfo.characterCount)
        .Any(character => character.isVisible), Is.True, "The ammunition choice must be visible after cycling.");
      Assert.That(optionDetail.textInfo.characterInfo.Take(optionDetail.textInfo.characterCount)
        .Any(character => character.isVisible), Is.True, "The selected option value must be visible.");
      Assert.That(options[2].color.a, Is.GreaterThan(options[0].color.a));
      yield return Press(Key.X);
      Assert.That(optionTitle.text, Is.EqualTo("Normal"), "X advances the option.");
      Assert.That(optionDetail.text, Is.EqualTo("24 / 60"));
      Assert.That(center.Cost.text, Is.EqualTo("Service Revolver"));
      yield return Press(Key.E);
      Assert.That(center.Cost.text, Is.EqualTo("Military Pistol"));
      Assert.That(center.ActionImage.sprite, Is.Not.Null.And.Not.SameAs(revolverImage));
      Assert.That(wedge.ActionImage.sprite, Is.SameAs(center.ActionImage.sprite));
      yield return WaitForPresentationLayout();
      Assert.That(center.Cost.textInfo.characterInfo.Take(center.Cost.textInfo.characterCount)
        .Any(character => character.isVisible), Is.True, "The weapon choice must be visible after cycling.");
      yield return Press(Key.Q);
      Assert.That(center.Cost.text, Is.EqualTo("Service Revolver"));
      Assert.That(wedge.ActionImage.sprite, Is.SameAs(revolverImage));
      Assert.That(center.ActionImage.sprite, Is.SameAs(revolverImage));
      Assert.That(optionTitle.text, Is.EqualTo("Normal"));
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(2));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equip-revolver"));

      yield return Aim(radial.InnerGeometry.Segments[1]);
      Assert.That(center.Cost.text, Is.EqualTo("Short Bow"));
      var bowImage = center.ActionImage.sprite;
      Assert.That(bowImage, Is.Not.Null);
      yield return Press(Key.E);
      Assert.That(center.Cost.text, Is.EqualTo("Crossbow"));
      Assert.That(center.ActionImage.sprite, Is.Not.Null.And.Not.SameAs(bowImage));
      yield return Aim(radial.InnerGeometry.Segments[0]);
      Assert.That(center.Cost.text, Is.EqualTo("Service Revolver"));
      yield return Press(Key.E);
      yield return Press(Key.Enter);
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Confirm did not equip the active weapon.");
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
      Assert.That(gallery.State.LastCommand, Does.Contain("Military Pistol"));
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Controller_tabs_weapons_and_ammo_change_independently()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var session = gallery.MenuService.Session;
      yield return Tap(GamepadButton.North);
      Assert.That(HasRow("gallery.doors", 0), Is.True);
      yield return Tap(GamepadButton.North);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[0]);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equip-revolver"));
      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();

      IEnumerator PressTrigger(float left, float right)
      {
        InputSystem.QueueStateEvent(gamepad, new GamepadState
        {
          rightStick = rightStick, leftTrigger = left, rightTrigger = right
        });
        yield return null;
        yield return Send();
      }

      yield return PressTrigger(0, 1);
      Assert.That(center.Cost.text, Is.EqualTo("Military Pistol"));
      Assert.That(gallery.State.Variant, Is.EqualTo("Normal"));
      yield return Tap(GamepadButton.DpadLeft);
      Assert.That(gallery.State.Variant, Is.EqualTo("Explosive"));
      Assert.That(center.Cost.text, Is.EqualTo("Military Pistol"));
      yield return Tap(GamepadButton.DpadRight);
      Assert.That(gallery.State.Variant, Is.EqualTo("Normal"));
      yield return PressTrigger(1, 0);
      Assert.That(center.Cost.text, Is.EqualTo("Service Revolver"));
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equip-revolver"));
      Assert.That(session.PageIndex, Is.Zero);
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
    }

    [UnityTest]
    public IEnumerator NestedWheel_keeps_weapon_cycle_glyphs_on_the_outer_sector()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var session = gallery.MenuService.Session;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => session.Path.Count == 1, "Confirm should enter Equipment.");
      Assert.That(radial.OuterGeometry, Is.Not.Null);

      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, keyboard };
      for (int slot = 0; slot < 2; slot++)
      {
        var sector = radial.OuterGeometry.Segments[slot];
        yield return Aim(sector);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightShift));
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return WaitForPresentationLayout();

        var left = radial.Root.Find("Left wedge hint")?.GetComponent<TMP_Text>();
        var right = radial.Root.Find("Right wedge hint")?.GetComponent<TMP_Text>();
        Assert.That(left != null && left.isActiveAndEnabled, Is.True, "Q should fit on the outer weapon sector.");
        Assert.That(right != null && right.isActiveAndEnabled, Is.True, "E should fit on the outer weapon sector.");
        Assert.That(left.text, Does.Contain("keycap-q"));
        Assert.That(right.text, Does.Contain("keycap-e"));
        var leftPosition = left.rectTransform.anchoredPosition;
        var rightPosition = right.rectTransform.anchoredPosition;
        Assert.That(leftPosition.x, Is.LessThan(rightPosition.x));
        Assert.That(leftPosition.y, Is.EqualTo(rightPosition.y).Within(.01f));
        Assert.That(sector.Contains(leftPosition) && sector.Contains(rightPosition), Is.True);

        var foreground = radial.Root.GetComponentInParent<Canvas>();
        Assert.That(foreground.transform.Find("Radial additional actions")?.gameObject.activeInHierarchy, Is.Not.True);
      }
      AssertContained();
    }

    [UnityTest]
    public IEnumerator Saved_radial_layout_keeps_glyphs_on_the_wedge_and_options_in_the_center()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var session = gallery.MenuService.Session;
      Assert.That(session.CycleWheel(1), Is.True);
      Assert.That(session.CycleWheel(1), Is.True, "Equipment is the third gallery wheel.");
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[0]);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equip-revolver"));
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, keyboard };
      InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightShift));
      yield return null;
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitForPresentationLayout();

      TMP_Text WedgeHint(string name) => Array.Find(radial.Root.GetComponentsInChildren<TMP_Text>(), text => text.name == name);
      RectTransform Corner() => Array.Find(gallery.Canvas.GetComponentsInChildren<RectTransform>(),
        rect => rect.name == "Radial additional actions");
      var left = WedgeHint("Left wedge hint");
      var right = WedgeHint("Right wedge hint");
      Assert.That(left, Is.Not.Null);
      Assert.That(right, Is.Not.Null);
      Assert.That(left.text, Does.Contain("<sprite"));
      Assert.That(right.text, Does.Contain("<sprite"));
      Assert.That(left.text, Is.Not.EqualTo(right.text), "Previous and next weapon use independent bindings.");
      Assert.That(left.raycastTarget || right.raycastTarget, Is.False, "Wedge hints must leave selection with the wedge.");
      Assert.That(WedgeHint("Left wedge action"), Is.Null);
      Assert.That(WedgeHint("Right wedge action"), Is.Null);
      Assert.That(left.rectTransform.anchoredPosition.x, Is.LessThan(right.rectTransform.anchoredPosition.x));
      Assert.That(left.rectTransform.anchoredPosition.y, Is.EqualTo(right.rectTransform.anchoredPosition.y).Within(.01f));
      Assert.That(FindWidget("Previous"), Is.Null);
      Assert.That(FindWidget("Next")?.BindingHint.isActiveAndEnabled, Is.True);

      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center, Is.Not.Null);
      Assert.That(center.Label.text, Is.EqualTo("Revolver"));
      Assert.That(Corner(), Is.Null, "Options and their step controls belong in the center.");
      var previous = center.GetComponentsInChildren<MenuActionWidget>().Single(widget => widget.name == "Previous option");
      var next = center.GetComponentsInChildren<MenuActionWidget>().Single(widget => widget.name == "Next option");
      Assert.That(previous.BindingHint.text, Does.Contain("keycap-z"));
      Assert.That(next.BindingHint.text, Does.Contain("keycap-x"));
      Assert.That(previous.Label == null && next.Label == null, Is.True);
      var hudRows = gallery.CommandHud.Rows;
      bool GlobalHintVisible(string action) => Array.Find(hudRows, row => row.ActionPath == action)
        .LabelTarget.gameObject.activeInHierarchy;
      Assert.That(GlobalHintVisible("Menu/Submit"), Is.True);
      Assert.That(Array.Exists(hudRows, row => row.ActionPath == "Menu/Secondary"), Is.False);
      Assert.That(GlobalHintVisible("Menu/Back"), Is.True);

      var control = (RectTransform)previous.Button.transform;
      var controlPosition = RectTransformUtility.WorldToScreenPoint(null, control.TransformPoint(control.rect.center));
      var foreground = radial.Root.GetComponentInParent<Canvas>();
      var hud = gallery.CommandHud.GetComponentInParent<Canvas>();
      Assert.That(foreground.overrideSorting, Is.True);
      Assert.That(foreground.sortingOrder, Is.GreaterThan(hud.sortingOrder));
      Assert.That(foreground.rootCanvas, Is.SameAs(gallery.Canvas));
      Assert.That(previous.GetComponentInParent<Canvas>(), Is.SameAs(foreground));
      var dimmer = foreground.transform.Find("Menu backdrop")?.GetComponent<Image>();
      Assert.That(dimmer, Is.Not.Null, "Dim the gallery bars beneath the foreground canvas.");
      Assert.That(dimmer.color, Is.EqualTo(new Color(0, 0, 0, .5f)));
      Assert.That(dimmer.raycastTarget, Is.False, "The dimmer must leave pointer routing with the menu and HUD.");
      Assert.That(dimmer.transform.GetSiblingIndex(), Is.LessThan(radial.Root.GetSiblingIndex()));

      var overlap = new GameObject("HUD button underneath previous option", typeof(RectTransform), typeof(Image), typeof(Button));
      var overlapRect = (RectTransform)overlap.transform;
      overlapRect.SetParent(hud.transform, false);
      overlapRect.sizeDelta = new Vector2(32, 32);
      overlapRect.position = control.TransformPoint(control.rect.center);
      int hudClicks = 0;
      overlap.GetComponent<Button>().onClick.AddListener(() => hudClicks++);
      yield return WaitForPresentationLayout();
      AssertTopRaycastIsInside(controlPosition, control);
      yield return MouseClick(controlPosition);
      Assert.That(gallery.State.Variant, Is.EqualTo("Explosive"));
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(1));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(hudClicks, Is.Zero);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equip-revolver"));
      Assert.That(session.IsOpen, Is.True);

      yield return Neutral();
      yield return Aim(radial.InnerGeometry.Segments[0]);
      yield return Neutral();
      yield return WaitFor(() => session.Selected == null, "A neutral stick must clear the active action.");
      yield return WaitForPresentationLayout();
      Assert.That(WedgeHint("Left wedge hint")?.text, Is.Null.Or.Empty);
      Assert.That(WedgeHint("Right wedge hint")?.text, Is.Null.Or.Empty);
      var clearedCorner = Corner();
      Assert.That(clearedCorner == null || !Array.Exists(clearedCorner.GetComponentsInChildren<TMP_Text>(),
        text => !string.IsNullOrEmpty(text.text)), Is.True);
      Assert.That(session.IsOpen, Is.True);

      var back = (RectTransform)Array.Find(hudRows, row => row.ActionPath == "Menu/Back").Button.transform;
      var backPosition = RectTransformUtility.WorldToScreenPoint(null, back.TransformPoint(back.rect.center));
      AssertTopRaycastIsInside(backPosition, back);
      yield return MouseClick(backPosition);
      Assert.That(session.IsOpen, Is.False, "The foreground must leave the unobscured HUD Back button usable.");
    }

    [UnityTest]
    public IEnumerator Held_wheel_uses_right_stick_and_rejects_the_previous_wheels_aim()
    {
      gallery.Host.Close();
      bool hasXboxLayout = InputSystem.ListLayouts().Contains("XInputController");
      if (hasXboxLayout)
      {
        InputSystem.RemoveDevice(gamepad);
        gamepad = (Gamepad)InputSystem.AddDevice("XInputController");
        gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad };
      }
      yield return Neutral();
      yield return Hold(GamepadButton.LeftShoulder, true);
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Left shoulder did not open the wheel group.");
      var session = gallery.MenuService.Session;
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      rightStick = radial.InnerGeometry.Segments[1].ContentAnchor.normalized;
      yield return Send();
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment"),
        "The saved wheel should aim directly with the right stick.");

      yield return Tap(GamepadButton.North);
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(HasRow("gallery.doors", 0), Is.True);
      Assert.That(session.Selected, Is.Null);
      yield return Hold(GamepadButton.LeftShoulder, false);
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Release with no fresh selection should cancel.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
      Assert.That(gallery.State.GameplayMoveEvents, Is.Zero);
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);

      yield return Neutral();
      yield return Hold(GamepadButton.LeftShoulder, true);
      yield return WaitFor(() => gallery.MenuService.IsOpen, "Left shoulder did not reopen the wheel group.");
      yield return WaitForPresentationLayout();
      var nextWheel = FindWidget("Next");
      Assert.That(nextWheel, Is.Not.Null);
      var nextRect = (RectTransform)nextWheel.transform;
      var nextPoint = RectTransformUtility.WorldToScreenPoint(null, nextRect.TransformPoint(nextRect.rect.center));
      yield return MouseClick(nextPoint);
      Assert.That(HasRow("gallery.doors", 0), Is.True, "The mouse can cycle a gamepad-held wheel.");
      radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      rightStick = radial.InnerGeometry.Segments[1].ContentAnchor.normalized;
      yield return Send();
      Assert.That(gallery.MenuService.Session.Selected?.Id.Value, Is.EqualTo("gallery.wall"));
      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
      string opener = gallery.PromptService.ResolvePath($"<{gamepad.layout}>/leftShoulder",
        InputPromptStyle.Glyph, new InputPromptContext(gamepad));
      if (hasXboxLayout) Assert.That(opener, Does.Contain("<sprite"), "The Xbox family has a shoulder glyph.");
      Assert.That(center.BindingHint.text, Does.Contain("Release").And.Contain(opener),
        "The center should display the real opening control during a held release gesture.");
      yield return Hold(GamepadButton.LeftShoulder, false);
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Release did not commit the newly aimed action.");
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));
      Assert.That(gallery.State.LastCommand, Does.Contain("gallery.wall"));
    }

    [UnityTest]
    public IEnumerator Held_keyboard_wheel_accepts_tab_release_or_a_mouse_click_once()
    {
      gallery.Host.Close();
      mouse = InputSystem.AddDevice<Mouse>();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse, keyboard };
      Vector2 screenCenter = new Vector2(Screen.width * .5f, Screen.height * .5f);
      Vector2 wallPoint = default;

      IEnumerator HoldTabAndAimAtWall()
      {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = screenCenter });
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
        yield return WaitFor(() => gallery.MenuService.IsOpen, "Holding Tab did not open the saved wheel.");
        gallery.MenuService.Session.CycleWheel(1);
        yield return WaitForPresentationLayout();
        var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
        wallPoint = RectTransformUtility.WorldToScreenPoint(null,
          radial.Root.TransformPoint(radial.InnerGeometry.Segments[1].ContentAnchor));
        InputSystem.QueueStateEvent(mouse, new MouseState { position = wallPoint });
        yield return WaitFor(() => gallery.MenuService.Session.Selected?.Id.Value == "gallery.wall",
          "The mouse did not aim at the Workshop wall.");
        string opener = gallery.PromptService.ResolvePath("<Keyboard>/tab", InputPromptStyle.Glyph,
          new InputPromptContext(keyboard));
        Assert.That(opener, Is.Not.Empty);
        Assert.That(radial.Root.GetComponentInChildren<MenuCenterWidget>().BindingHint.text,
          Does.Contain("Release").And.Contain(opener));
      }

      yield return HoldTabAndAimAtWall();
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Releasing Tab did not execute the highlighted root command.");
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1));

      yield return HoldTabAndAimAtWall();
      InputSystem.QueueStateEvent(mouse, new MouseState { position = wallPoint, buttons = 1 });
      yield return null;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = wallPoint });
      yield return WaitFor(() => !gallery.MenuService.IsOpen, "Clicking the selected command did not confirm.");
      InputSystem.QueueStateEvent(keyboard, new KeyboardState());
      yield return null;
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(2), "Releasing after a click must not execute a second time.");
      Assert.That(gallery.State.LastCommand, Does.Contain("gallery.wall"));
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Third_auxiliary_uses_its_own_binding_and_keeps_the_selected_action_open()
    {
      yield return Open(MenuGalleryController.NestedWheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.InnerGeometry.Segments[1]);
      yield return Tap(GamepadButton.RightShoulder);
      yield return WaitFor(() => gallery.MenuService.Session.Path.Count == 1, "Equipment did not open.");
      radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      yield return Aim(radial.OuterGeometry.Segments[0]);
      var session = gallery.MenuService.Session;
      Assert.That(session.Selected.Id.Value, Is.EqualTo("gallery.equipment/gallery.equip-revolver"));
      yield return Tap(GamepadButton.DpadLeft);
      Assert.That(gallery.State.Variant, Is.EqualTo("Explosive"),
        "Previous variant belongs to the third auxiliary binding.");
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(1));
      Assert.That(gallery.MenuService.Session, Is.SameAs(session));
      Assert.That(session.Selected.Id.Value, Is.EqualTo("gallery.equipment/gallery.equip-revolver"));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Saved_wheel_aim_can_be_rebound_to_the_left_stick()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var aim = gallery.RuntimeActions.FindAction("Menu/WheelNavigate", throwIfNotFound: true);
      int stickBinding = -1;
      for (int i = 0; i < aim.bindings.Count; i++)
        if (aim.bindings[i].path == "<Gamepad>/rightStick") stickBinding = i;
      Assert.That(stickBinding, Is.GreaterThanOrEqualTo(0));
      var direction = radial.InnerGeometry.Segments[1].ContentAnchor.normalized;
      var session = gallery.MenuService.Session;
      var initialSelection = session.Selected;
      yield return Stick(direction);
      Assert.That(session.Selected, Is.SameAs(initialSelection), "Left stick should be reserved for another use by default.");
      yield return Neutral();
      aim.ApplyBindingOverride(stickBinding, "<Gamepad>/leftStick");
      yield return Stick(direction);
      Assert.That(session.Selected?.Id.Value, Is.EqualTo("gallery.equipment"));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Rendered_center_secondary_owns_an_overlapping_wedge_click_and_executes_once()
    {
      var profile = Object.Instantiate(gallery.HostConfig.Resolve(MenuGalleryController.WheelContextMenu));
      ownedObjects.Add(profile);
      // This supported composition deliberately overlaps its standard center with the ring.
      profile.UseRadialPromptLayout = false;
      profile.InnerRadius = 40; profile.RingWidth = 160;
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(gallery.ActionSet.Create(context), context,
        gallery.Canvas, new Vector2(Screen.width * .5f, Screen.height * .5f), profile: profile)).ToCoroutine();
      yield return gallery.MenuService.Session.EnterSubmenuAsync("gallery.equipment").ToCoroutine();
      Assert.That(gallery.MenuService.Session.Select("gallery.equipment/gallery.equip-bow"), Is.True);
      yield return null; yield return null;
      var radial = gallery.MenuService.Presenter as RadialMenuPresenter;
      Assert.That(radial, Is.Not.Null);
      var center = radial.Root.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center, Is.Not.Null);
      var auxiliaries = center.SecondaryContainer.GetComponentsInChildren<MenuActionWidget>();
      Assert.That(auxiliaries.Length, Is.EqualTo(4));
      var button = auxiliaries.Single(widget => widget.Label.text == "Previous ammunition").Button;
      Vector2 point = RectTransformUtility.WorldToScreenPoint(null,
        button.transform.TransformPoint(((RectTransform)button.transform).rect.center));
      Assert.That(RectTransformUtility.ScreenPointToLocalPointInRectangle(radial.Root, point, null, out var local), Is.True);
      Assert.That(radial.InnerGeometry.HitTest(local), Is.GreaterThanOrEqualTo(0),
        "The authored secondary layout must actually overlap a visible native sector for this regression");
      AssertTopRaycastIsInside(point, button.transform);
      yield return MouseClick(point);
      Assert.That(gallery.State.VariantChanges, Is.EqualTo(1), "Semantic and native pointer callbacks duplicated or lost the auxiliary action: " + pointerTrace);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "The primary wedge also executed through the overlapping center control");
      Assert.That(gallery.MenuService.IsOpen, Is.True);
    }

    [UnityTest]
    public IEnumerator Saved_gallery_uses_shared_native_boundary_and_focus_installer()
    {
      Assert.That(NativeUiInputBoundary.TryGet(EventSystem.current, out var boundary), Is.True,
        "The gallery EventSystem must have one shared native input boundary.");
      Assert.That(boundary, Is.Not.Null);
      var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
      var host = gallery.MenuService as ContextMenuHostService;
      Assert.That(host, Is.Not.Null);
      Assert.That(typeof(ContextMenuHostService).GetField("focusInstaller", flags).GetValue(host), Is.Not.Null,
        "The gallery host must install native text focus through its shared coordinator.");
      yield return null;
    }

    [UnityTest]
    public IEnumerator Contextual_pointer_submit_does_not_duplicate_native_button_release_or_replace_a_child()
    {
      var profile = Object.Instantiate(gallery.HostConfig.Resolve(MenuGalleryController.PieContextMenu));
      ownedObjects.Add(profile);
      Assert.That(profile.ContextInputProfile, Is.Not.Null);
      var original = profile.InputBindings;
      var legacy = new MToolKit.ContextMenus.Input.MenuInputBindings();
      legacy.Configure(navigate: original.Navigate, point: original.Point, click: original.Click,
        submit: original.Submit, back: original.Back, cancel: original.Cancel,
        pageForward: original.PageForward, pageBackward: original.PageBackward,
        switchRing: original.SwitchRing, hold: original.Hold, routePointerClick: false);
      profile.InputBindings = legacy;
      int keepCount = 0, childCount = 0;
      var keep = new MenuAction("once.keep", new MenuLabel("Keep open"),
        new MenuCommandBehavior(_ => keepCount++, MenuActionOutcome.Keep));
      var child = new MenuAction("once.child", new MenuLabel("Child"),
        new MenuCommandBehavior(_ => childCount++, MenuActionOutcome.Keep));
      var parent = new MenuAction("once.parent", new MenuLabel("Parent"), children: new[] { child });
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(new[] { keep, parent }, context, gallery.Canvas,
        new Vector2(Screen.width * .5f, Screen.height * .5f), profile: profile)).ToCoroutine();
      yield return WaitForPresentationLayout();

      Vector2 Center(string label)
      {
        var widget = FindWidget(label);
        Assert.That(widget, Is.Not.Null, "Missing rendered item: " + label);
        var rect = (RectTransform)widget.transform;
        var position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        AssertTopRaycastIsInside(position, widget.transform);
        return position;
      }

      yield return MouseClick(Center("Keep open"));
      Assert.That(keepCount, Is.EqualTo(1), "A single physical click must execute a keep-open action only once.");
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      yield return MouseClick(Center("Parent"));
      Assert.That(gallery.MenuService.IsOpen, Is.True, "The parent click release must not dismiss the replacement.");
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1));
      Assert.That(childCount, Is.Zero, "The parent click must not also activate its child.");
      yield return MouseClick(Center("Child"));
      Assert.That(childCount, Is.EqualTo(1), "The later child click must execute exactly once.");
    }

    [UnityTest]
    public IEnumerator Pie_submenu_replacement_preserves_the_open_menu_through_the_parent_click_release()
    {
      yield return Open(MenuGalleryController.PieContextMenu);
      var profile = gallery.HostConfig.Resolve(MenuGalleryController.PieContextMenu);
      Assert.That(AssetDatabase.GetAssetPath(profile.ItemPrefab), Does.EndWith("/Prefabs/InteractionButton.prefab"));
      Assert.That(gallery.MenuService.Presenter, Is.TypeOf<RadialMenuPresenter>());
      Assert.That(profile.DrawSegments, Is.False);

      Vector2 ItemCenter(string label)
      {
        var widget = FindWidget(label);
        Assert.That(widget, Is.Not.Null, "The saved Pie layout has no " + label + " item");
        var rect = (RectTransform)widget.transform;
        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        AssertTopRaycastIsInside(point, widget.transform);
        return point;
      }

      yield return MouseClick(ItemCenter("Build"));
      Assert.That(gallery.MenuService.IsOpen, Is.True, "Opening Build must survive its complete native click: " + pointerTrace);
      Assert.That(gallery.MenuService.Session.ParentSelected.Id.Value, Is.EqualTo("gallery.build"));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);

      Vector2 doorsPoint = ItemCenter("Doors");
      InputSystem.QueueStateEvent(mouse, new MouseState { position = doorsPoint });
      yield return null; yield return null;
      pointerTrace = string.Empty;
      TracePointer("doors-hover");
      InputSystem.QueueStateEvent(mouse, new MouseState { position = doorsPoint, buttons = 1 });
      yield return null; yield return null;
      TracePointer("doors-pressed");
      string pathAfterPress = gallery.MenuService.Session != null ? string.Join(" > ", gallery.MenuService.Session.Path) : "closed";
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Pressing a submenu parent must not execute a child command");
      // Do not move the pointer to a child. The release belongs to this original parent gesture,
      // even if replacement layout has placed an empty region under the same screen position.
      InputSystem.QueueStateEvent(mouse, new MouseState { position = doorsPoint });
      yield return null; yield return null;
      TracePointer("doors-released");
      Assert.That(gallery.MenuService.IsOpen, Is.True,
        "The parent click release dismissed the replacement before its final action could be chosen. Press path=" + pathAfterPress + "; " + pointerTrace);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(2), pointerTrace);
      Assert.That(gallery.MenuService.Session.ParentSelected.Id.Value, Is.EqualTo("gallery.build/gallery.doors"));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);

      yield return MouseClick(ItemCenter("Wooden door"));
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1), "A new independent final-action click executes exactly once: " + pointerTrace);
      Assert.That(gallery.State.LastCommand, Does.Contain("Wooden door"));
      Assert.That(gallery.MenuService.IsOpen, Is.False, "The authored final command requests Close after execution");

      yield return Open(MenuGalleryController.PieContextMenu);
      Vector2 outside = new Vector2(2, 2);
      var outsideHits = new List<RaycastResult>();
      EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = outside }, outsideHits);
      Assert.That(outsideHits.Count, Is.GreaterThan(0));
      Assert.That(outsideHits[0].gameObject.name, Is.EqualTo("Menu outside click"), "Use an actual independent outside gesture for dismissal coverage");
      yield return MouseClick(outside);
      Assert.That(gallery.MenuService.IsOpen, Is.False, "A new outside click must still dismiss the menu: " + pointerTrace);
      Assert.That(gallery.State.CommandsExecuted, Is.EqualTo(1), "Outside dismissal must not execute or duplicate a gameplay command");
    }

    [UnityTest]
    public IEnumerator Pie_mouse_Back_stays_reachable_in_submenus_and_returns_one_level_per_click()
    {
      mouse ??= InputSystem.AddDevice<Mouse>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse };
      InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(Screen.width * .5f, Screen.height * .5f) });
      yield return null; yield return null;
      yield return Open(MenuGalleryController.PieContextMenu);
      yield return WaitForPresentationLayout();

      var globalBack = gallery.CommandHud.Rows.Single(row => row.ActionPath == "Menu/Back").Button;
      Assert.That(globalBack.gameObject.activeInHierarchy, Is.True, "The root retains its shared Back instruction.");
      Assert.That(FindWidget("Back"), Is.Null);
      Assert.That(FindWidget("Close"), Is.Null);

      Vector2 ItemCenter(string label)
      {
        var widget = FindWidget(label);
        Assert.That(widget, Is.Not.Null, "The saved Pie menu has no visible " + label + " control.");
        var rect = (RectTransform)widget.transform;
        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        AssertTopRaycastIsInside(point, widget.transform);
        return point;
      }

      yield return MouseClick(ItemCenter("Build"));
      yield return MouseClick(ItemCenter("Doors"));
      yield return WaitForPresentationLayout();
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(2), pointerTrace);
      Assert.That(globalBack.gameObject.activeInHierarchy, Is.False, "The local Back button already shows this action.");
      var backPoint = ItemCenter("Back");
      var root = gallery.MenuService.Presenter.Root;
      var information = root.GetComponentInChildren<MenuCenterWidget>();
      if (information != null)
        Assert.That(RectTransformUtility.RectangleContainsScreenPoint((RectTransform)information.transform, backPoint),
          Is.False, "Back must remain separate from the configured center information.");

      yield return MouseClick(backPoint);
      Assert.That(gallery.MenuService.IsOpen, Is.True, pointerTrace);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1), pointerTrace);
      Assert.That(gallery.MenuService.Session.ParentSelected.Id.Value, Is.EqualTo("gallery.build"));

      yield return MouseClick(ItemCenter("Back"));
      yield return WaitForPresentationLayout();
      Assert.That(gallery.MenuService.IsOpen, Is.True, pointerTrace);
      Assert.That(gallery.MenuService.Session.Path, Is.Empty, pointerTrace);
      Assert.That(FindWidget("Back"), Is.Null);
      Assert.That(globalBack.gameObject.activeInHierarchy, Is.True, "Returning to the root restores the shared Back instruction.");
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Navigating Back must never activate a neighboring action.");
    }

    [UnityTest]
    public IEnumerator Saved_Pie_titles_fit_their_native_buttons_without_overlap_or_pagination()
    {
      mouse ??= InputSystem.AddDevice<Mouse>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse };
      InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(Screen.width * .5f, Screen.height * .5f) });
      yield return null; yield return null;
      yield return WaitForPresentationLayout();
      yield return Open(MenuGalleryController.PieContextMenu);
      yield return WaitForPresentationLayout();

      var session = gallery.MenuService.Session;
      Assert.That(gallery.MenuService.Presenter, Is.TypeOf<RadialMenuPresenter>(), "Read the saved Pie layout rather than an accessible fallback");
      Assert.That(session.RootActions.Count, Is.EqualTo(5), "Validate all five supplied root actions together");
      Assert.That(session.PageCount, Is.EqualTo(1), "The supplied root presentation must not hide titles on a second page");
      var items = new List<MenuActionWidget>();
      foreach (var widget in gallery.MenuService.Presenter.Root.GetComponentsInChildren<MenuActionWidget>())
        if (!(widget is MenuCenterWidget) && widget.BackgroundRole != MenuVisualRole.Auxiliary) items.Add(widget);
      Assert.That(items.Count, Is.EqualTo(session.RootActions.Count));
      var bounds = new List<Rect>();
      var corners = new Vector3[4];
      var camera = gallery.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : gallery.Canvas.worldCamera;
      foreach (var item in items)
      {
        Assert.That(item.Label, Is.Not.Null);
        var label = item.Label;
        Assert.That(label.gameObject.activeInHierarchy && !string.IsNullOrEmpty(label.text), Is.True);
        label.ForceMeshUpdate();
        int visibleGlyphs = 0;
        for (int index = 0; index < label.textInfo.characterCount; index++)
          if (label.textInfo.characterInfo[index].isVisible) visibleGlyphs++;
        Assert.That(visibleGlyphs, Is.GreaterThan(0), "The title must generate visible glyph geometry: " + label.text);
        Assert.That(label.fontSize, Is.GreaterThanOrEqualTo(16f), "Preserve the supplied readable typography floor for " + label.text);
        Assert.That(label.isTextTruncated, Is.False, "The rendered title must be complete: " + label.text);
        Assert.That(label.preferredWidth, Is.LessThanOrEqualTo(label.rectTransform.rect.width + .5f),
          label.text + " has insufficient label room after the prefab's actual icon, image, hint and spacing slots");
        ((RectTransform)item.transform).GetWorldCorners(corners);
        var minimum = new Vector2(float.MaxValue, float.MaxValue);
        var maximum = new Vector2(float.MinValue, float.MinValue);
        foreach (var corner in corners)
        {
          Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, corner);
          minimum = Vector2.Min(minimum, screen); maximum = Vector2.Max(maximum, screen);
        }
        bounds.Add(Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y));
      }
      for (int first = 0; first < bounds.Count; first++)
        for (int second = first + 1; second < bounds.Count; second++)
          Assert.That(bounds[first].Overlaps(bounds[second]), Is.False,
            "Wider readable Pie buttons must remain independently selectable: " + items[first].Label.text + " / " + items[second].Label.text);
      Assert.That(gallery.State.CommandsExecuted, Is.Zero, "Reading the supplied layout must not execute gameplay actions");
    }

    [UnityTest]
    public IEnumerator Rendered_PieContextMenu_button_accepts_its_visible_corner_outside_the_annulus()
    {
      // Device/context changes refresh glyphs and the menu composition. Settle the owned
      // mouse context before sampling a corner of the live layout, not inside MouseClick afterward.
      mouse ??= InputSystem.AddDevice<Mouse>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse };
      InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(Screen.width * .5f, Screen.height * .5f) });
      yield return null; yield return null;
      yield return WaitForPresentationLayout();
      var profile = Object.Instantiate(gallery.HostConfig.Resolve(MenuGalleryController.PieContextMenu));
      ownedObjects.Add(profile);
      // Override the saved button size to exercise a visible corner outside
      // the radial band's hit area while preserving the authored layout.
      profile.WidgetSize = new Vector2(216, 88);
      Assert.That(profile.Validate(out string diagnostic), Is.True, diagnostic);
      var context = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(gallery.ActionSet.Create(context), context,
        gallery.Canvas, new Vector2(Screen.width * .5f, Screen.height * .5f), profile: profile)).ToCoroutine();
      yield return null; yield return null;
      yield return WaitForPresentationLayout();
      var radial = (RadialMenuPresenter)gallery.MenuService.Presenter;
      var band = radial.InnerGeometry.Segments[0];
      var build = FindWidget("Build");
      Assert.That(build, Is.Not.Null);
      var rect = (RectTransform)build.transform;
      Vector2 point = default;
      bool found = false;
      foreach (var corner in new[] { new Vector2(rect.rect.xMin + 3, rect.rect.yMin + 3),
        new Vector2(rect.rect.xMax - 3, rect.rect.yMin + 3), new Vector2(rect.rect.xMin + 3, rect.rect.yMax - 3),
        new Vector2(rect.rect.xMax - 3, rect.rect.yMax - 3) })
      {
        Vector2 candidate = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(corner));
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(radial.Root, candidate, null, out var local)
            && (local.sqrMagnitude < band.InnerRadius * band.InnerRadius || local.sqrMagnitude >= band.OuterRadius * band.OuterRadius)
            && radial.InnerGeometry.HitTest(local) == -1) { point = candidate; found = true; break; }
      }
      Assert.That(found, Is.True, "The authored PieContextMenu button needs a visible corner outside the circular hit bands");
      AssertTopRaycastIsInside(point, build.transform);
      string sampledGeometry = "sampledRoot=" + radial.Root.position + " sampledBuildPos=" + rect.position
        + " sampledBuildRect=" + rect.rect + " sampledBuildScale=" + rect.lossyScale + " sampledCorner=" + point;
      yield return MouseClick(point);
      pointerTrace += sampledGeometry;
      Assert.That(gallery.MenuService.IsOpen, Is.True, pointerTrace);
      Assert.That(gallery.MenuService.Session.Path.Count, Is.EqualTo(1), pointerTrace);
      Assert.That(gallery.MenuService.Session.ParentSelected.Id.Value, Is.EqualTo("gallery.build"));
      Assert.That(gallery.State.CommandsExecuted, Is.Zero);
    }

    [UnityTest]
    public IEnumerator Closing_semantic_submit_does_not_activate_the_restored_sidebar()
    {
      gallery.Host.Close(); yield return Neutral();
      keyboard = InputSystem.AddDevice<Keyboard>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, keyboard };
      Button priorControl = null;
      foreach (var control in gallery.Canvas.GetComponentsInChildren<Button>())
        if (control.onClick.GetPersistentEventCount() > 0) { priorControl = control; break; }
      Assert.That(priorControl, Is.Not.Null);
      int sidebarSubmits = 0;
      UnityEngine.Events.UnityAction recordSubmit = () => sidebarSubmits++;
      priorControl.onClick.AddListener(recordSubmit);
      var failures = new List<string>();
      try
      {
        foreach (string style in new[] { MenuGalleryController.ListContextMenu, MenuGalleryController.WheelContextMenu })
        {
          gallery.Host.Close(); yield return Neutral();
          EventSystem.current.SetSelectedGameObject(priorControl.gameObject);
          sidebarSubmits = 0;
          int commands = 0;
          var menuContext = new MenuContext(gallery.State);
          var leaf = new MenuAction("submit.handoff", new MenuLabel("Close once"),
            new MenuCommandBehavior(_ => commands++, MenuActionOutcome.Close));
          var gameplay = new List<InputAction>();
          var player = gallery.InputModule.actionsAsset.FindActionMap("Player");
          if (player != null) foreach (var action in player.actions) gameplay.Add(action);
          yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(new[] { leaf }, menuContext, gallery.Canvas,
            new Vector2(Screen.width * .5f, Screen.height * .5f), profile: gallery.HostConfig.Resolve(style),
            gameplayActions: gameplay)).ToCoroutine();
          if (gallery.MenuService.Presenter is RadialMenuPresenter radial)
            yield return Aim(radial.InnerGeometry.Segments[0]);
          InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
          yield return null; yield return null;
          InputSystem.QueueStateEvent(keyboard, new KeyboardState());
          yield return null; yield return null;
          if (commands != 1) failures.Add(style + ": command calls=" + commands);
          if (sidebarSubmits != 0) failures.Add(style + ": restored sidebar submits=" + sidebarSubmits);
          if (gallery.MenuService.IsOpen) failures.Add(style + ": menu reopened or failed to close");
        }
      }
      finally
      {
        priorControl.onClick.RemoveListener(recordSubmit);
        gallery.Host.Close();
      }
      Assert.That(failures, Is.Empty, string.Join("; ", failures));
    }
    [UnityTest]
    public IEnumerator Live_theme_and_UI_scale_changes_preserve_viewport_containment_at_the_screen_edge()
    {
      yield return Open(MenuGalleryController.WheelContextMenu);
      var next = FindWidget("Next");
      Assert.That(next, Is.Not.Null);
      Assert.That(next.BindingHint.gameObject.activeInHierarchy, Is.True);
      float initialHintMinimum = next.BindingHint.fontSizeMin;
      var hintTypeset = gallery.HostConfig.Resolve(MenuGalleryController.WheelContextMenu).GetTheme().GetBindingHintTypeset();
      Assert.That(initialHintMinimum, Is.EqualTo(hintTypeset.FontSizeMin).Within(.01f));
      var hudConfirm = Array.Find(gallery.CommandHud.Rows, row => row.ActionPath == "Menu/Submit");
      Assert.That(hudConfirm.GlyphTarget.fontSizeMin, Is.EqualTo(initialHintMinimum).Within(.01f));
      float hudLabelSize = hudConfirm.LabelTarget.fontSize;
      var graphics = gallery.MenuService.Presenter.Root.GetComponentsInChildren<NativeRadialGraphic>();
      NativeRadialGraphic normal = null;
      foreach (var graphic in graphics) if (graphic.Geometry.SegmentIndex == 1) { normal = graphic; break; }
      Assert.That(normal, Is.Not.Null);
      Color before = normal.color;
      var theme = gallery.StandaloneTheme.Current;
      gallery.ToggleTheme();
      yield return null;
      Assert.That(gallery.StandaloneTheme.Current, Is.Not.SameAs(theme));
      Assert.That(normal.color, Is.Not.EqualTo(before), "An open native menu did not consume the semantic theme change");
      gallery.IncreaseScale(); gallery.IncreaseScale();
      yield return null; yield return null;
      Assert.That(gallery.ScaleCanvas.RequestedUserScale, Is.GreaterThan(1));
      Assert.That(gallery.MenuService.IsOpen, Is.True);
      next = FindWidget("Next");
      Assert.That(next, Is.Not.Null);
      Assert.That(next.BindingHint.fontSizeMin, Is.GreaterThan(initialHintMinimum),
        "The rendered wheel prompt must inherit the adaptive typography floor.");
      Assert.That(hudConfirm.GlyphTarget.fontSizeMin, Is.EqualTo(next.BindingHint.fontSizeMin).Within(.01f));
      Assert.That(hudConfirm.LabelTarget.fontSize, Is.EqualTo(hudLabelSize));
      AssertContained();
      gallery.OpenAtEdge();
      yield return WaitFor(() => gallery.MenuService.IsOpen && gallery.MenuService.Presenter != null, "Scaled edge menu did not open");
      yield return null;
      AssertContained();
      Assert.That(((IMenuViewportAwarePresenter)gallery.MenuService.Presenter).FitsViewport, Is.True);
    }

    [UnityTest]
    public IEnumerator Saved_list_scrolling_masks_rows_scrolls_without_activation_and_reveals_gamepad_selection()
    {
      var profile = Object.Instantiate(gallery.HostConfig.Resolve(MenuGalleryController.ListContextMenu));
      ownedObjects.Add(profile);
      var overflow = typeof(MenuProfile).GetProperty("ListOverflow");
      Assert.That(overflow, Is.Not.Null, "The saved list prefab needs the authorable scrolling policy.");
      overflow.SetValue(profile, Enum.Parse(overflow.PropertyType, "Scrolling"));
      profile.MaximumVisibleItems = 4; profile.RowHeight = 48; profile.ListWidth = 320;
      profile.Navigation = MenuNavigationPolicy.Inline;
      // Keep the saved action references: Configure replaces the entire binding set.
      Assert.That(profile.InputBindings.UseNativeUguiNavigation, Is.False);
      Assert.That(profile.InputBindings.RoutePointerClick, Is.True);
      Assert.That(profile.InputBindings.Navigate, Is.Not.Null); Assert.That(profile.InputBindings.Click, Is.Not.Null);
      Assert.That(profile.InputBindings.Submit, Is.Not.Null);
      int executions = 0;
      var actions = new MenuAction[24];
      for (int i = 0; i < actions.Length; i++)
        actions[i] = new MenuAction("scroll." + i, new MenuLabel("Scroll " + i),
          new MenuCommandBehavior(_ => executions++, MenuActionOutcome.Keep));
      var gameplay = new List<InputAction>();
      foreach (var action in gallery.InputModule.actionsAsset.FindActionMap("Player").actions) gameplay.Add(action);
      var menuContext = new MenuContext(gallery.State);
      yield return gallery.MenuService.OpenAsync(new MenuOpenRequest(actions, menuContext, gallery.Canvas,
        new Vector2(Screen.width * .5f, Screen.height * .5f), profile: profile, gameplayActions: gameplay)).ToCoroutine();
      yield return null; yield return null;
      var presenter = gallery.MenuService.Presenter;
      var session = gallery.MenuService.Session;
      var scroll = presenter.Root.GetComponentInChildren<ScrollRect>();
      Assert.That(scroll, Is.Not.Null); Assert.That(scroll.viewport.GetComponent<RectMask2D>(), Is.Not.Null);
      Assert.That(session.Rows.Count, Is.EqualTo(24)); Assert.That(session.PageCount, Is.EqualTo(1));
      Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));

      MenuActionWidget Row(int index)
      {
        foreach (var widget in presenter.Root.GetComponentsInChildren<MenuActionWidget>(true))
          if (widget.Label != null && widget.Label.text == "Scroll " + index) return widget;
        Assert.Fail("Saved list widget missing: Scroll " + index); return null;
      }
      Vector2 Point(MenuActionWidget widget) => RectTransformUtility.WorldToScreenPoint(null,
        widget.transform.TransformPoint(((RectTransform)widget.transform).rect.center));
      mouse ??= InputSystem.AddDevice<Mouse>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse };

      var clipped = Row(4);
      var hits = new List<RaycastResult>();
      EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Point(clipped) }, hits);
      foreach (var hit in hits)
        Assert.That(hit.gameObject.transform.IsChildOf(clipped.transform), Is.False,
          "The real GraphicRaycaster must reject the first clipped row over the footer.");

      Vector2 point = Point(Row(1));
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point }); yield return null; yield return null;
      float beforeWheel = scroll.content.anchoredPosition.y;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point, scroll = new Vector2(0, -120) });
      yield return null; yield return null;
      Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(beforeWheel + .1f));
      Assert.That(executions, Is.Zero); Assert.That(session.PageIndex, Is.Zero);

      scroll.StopMovement(); scroll.verticalNormalizedPosition = 1; yield return null; yield return null;
      point = Point(Row(1));
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point }); yield return null; yield return null;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 }); yield return null; yield return null;
      Assert.That(executions, Is.Zero, "Press must leave time for the native row gesture to become a drag.");
      // Native ScrollRect captures its starting cursor when the drag threshold is crossed.
      // A second held movement must follow that begin event before release can demonstrate scrolling.
      var dragStart = point + Vector2.up * 32;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = dragStart, buttons = 1 }); yield return null; yield return null;
      var end = point + Vector2.up * 96;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = end, buttons = 1 }); yield return null; yield return null;
      InputSystem.QueueStateEvent(mouse, new MouseState { position = end }); yield return null; yield return null;
      Assert.That(executions, Is.Zero, "A native ScrollRect drag must cancel its row click.");
      Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(.1f));

      scroll.StopMovement(); scroll.verticalNormalizedPosition = 1; yield return null; yield return null;
      yield return MouseClick(Point(Row(0)));
      Assert.That(executions, Is.EqualTo(1), "An eligible native release must execute exactly once.");
      for (int i = 0; i < 23; i++) yield return Tap(GamepadButton.DpadDown);
      Assert.That(session.Selected.Id.Value, Is.EqualTo("scroll.23"));
      var corners = new Vector3[4]; ((RectTransform)Row(23).transform).GetWorldCorners(corners);
      foreach (var corner in corners)
      {
        var local = scroll.viewport.InverseTransformPoint(corner);
        Assert.That(local.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
        Assert.That(local.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));
      }
      yield return Tap(GamepadButton.RightShoulder);
      Assert.That(executions, Is.EqualTo(2));
      Assert.That(gallery.State.GameplayFireEvents, Is.Zero);
    }

    private IEnumerator Open(string style)
    {
      yield return gallery.OpenAsync(style, new Vector2(Screen.width * .5f, Screen.height * .5f)).ToCoroutine();
      yield return null; yield return null;
      Assert.That(gallery.MenuService.IsOpen, Is.True, style);
      Assert.That(gallery.MenuService.Presenter, Is.Not.Null, style);
    }
    private IEnumerator Aim(RadialSegmentGeometry geometry) { rightStick = geometry.ContentAnchor.normalized; yield return Send(); }
    private IEnumerator Stick(Vector2 direction) { stick = direction; yield return Send(); }
    private IEnumerator Neutral() { heldButtons.Clear(); stick = rightStick = Vector2.zero; yield return Send(); }
    private IEnumerator Hold(GamepadButton button, bool value)
    { if (value) heldButtons.Add(button); else heldButtons.Remove(button); yield return Send(); }
    private IEnumerator Tap(GamepadButton button)
    { yield return Hold(button, true); yield return Hold(button, false); }
    private IEnumerator Send()
    {
      var state = new GamepadState { leftStick = stick, rightStick = rightStick };
      foreach (var button in heldButtons) state = state.WithButton(button);
      InputSystem.QueueStateEvent(gamepad, state);
      yield return null; yield return null;
    }
    private IEnumerator MouseClick(Vector2 point)
    {
      pointerTrace = string.Empty;
      mouse ??= InputSystem.AddDevice<Mouse>();
      gallery.InputModule.actionsAsset.devices = new InputDevice[] { gamepad, mouse };
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
      yield return null; yield return null;
      TracePointer("hover");
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
      yield return null; yield return null;
      TracePointer("pressed");
      InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
      yield return null; yield return null;
      TracePointer("released");
    }
    private void TracePointer(string stage)
    {
      var module = gallery.InputModule;
      var hit = module.GetLastRaycastResult(mouse.deviceId).gameObject;
      var presenter = gallery.MenuService.Presenter as MenuPresenterBase;
      var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
      var activeProfile = presenter != null ? (MenuProfile)typeof(MenuPresenterBase).GetProperty("Profile", flags).GetValue(presenter) : null;
      var presentation = presenter != null ? (MenuPresentationContext)typeof(MenuPresenterBase).GetProperty("Context", flags).GetValue(presenter) : null;
      var routed = presenter != null ? typeof(MenuPresenterBase).GetField("routedOutsideClick", flags)?.GetValue(presenter) : null;
      string geometry = "none";
      if (presenter != null)
      {
        geometry = "root=" + presenter.Root.position + "/" + presenter.Root.rect;
        foreach (var widget in presenter.Root.GetComponentsInChildren<MenuActionWidget>())
          if (widget.Label != null && widget.Label.text == "Build")
          { var rect = (RectTransform)widget.transform; geometry += " Build=" + rect.position + "/" + rect.rect + "/scale=" + rect.lossyScale; break; }
      }
      string backdrops = "none";
      if (presenter != null)
        foreach (Transform sibling in presenter.Root.parent)
          if (sibling.name == "Menu outside click")
          {
            var button = sibling.GetComponent<Button>();
            backdrops += " " + sibling.GetInstanceID() + ":active=" + sibling.gameObject.activeInHierarchy + ",enabled=" + button.enabled;
          }
      pointerTrace += stage + " point=" + module.point.action.ReadValue<Vector2>()
        + " click=" + module.leftClick.action.ReadValue<float>() + " device=" + mouse.deviceId
        + " moduleActive=" + module.isActiveAndEnabled + "/" + (EventSystem.current.currentInputModule == module)
        + " focus=" + Application.isFocused + "/" + EventSystem.current.isFocused
        + " nativeHit=" + (hit != null ? hit.name : "none")
        + " open=" + gallery.MenuService.IsOpen
        + " profile=" + (activeProfile != null ? activeProfile.name : "none")
        + " route=" + activeProfile?.InputBindings.RoutePointerClick + "/outside=" + routed
        + " resolvedPoint=" + presentation?.ResolveInputAction(activeProfile?.InputBindings.Point)?.ToString()
        + " resolvedClick=" + presentation?.ResolveInputAction(activeProfile?.InputBindings.Click)?.ToString()
        + " backdrops=" + backdrops + " geometry=" + geometry
        + " selected=" + gallery.MenuService.Session?.Selected?.Id.Value + "; ";
    }
    private static void AssertTopRaycastIsInside(Vector2 point, Transform expected)
    {
      var hits = new List<RaycastResult>();
      EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
      Assert.That(hits.Count, Is.GreaterThan(0), "The real rendered GraphicRaycaster produced no UI hit");
      Assert.That(hits[0].module, Is.TypeOf<GraphicRaycaster>());
      Assert.That(hits[0].gameObject.transform.IsChildOf(expected), Is.True,
        "The actual topmost raycast belongs to a different visual than the expected authored widget");
    }
    private static IEnumerator WaitForPresentationLayout()
    {
      // Unity Test Framework rejects WaitForEndOfFrame in batch mode. Advance a real
      // frame and explicitly rebuild uGUI before inspecting layout and raycasts.
      if (Application.isBatchMode)
      {
        yield return null;
        Canvas.ForceUpdateCanvases();
      }
      else yield return new WaitForEndOfFrame();
    }
    private static IEnumerator WaitFor(Func<bool> condition, string diagnostic)
    {
      float deadline = Time.realtimeSinceStartup + Timeout;
      while (!condition())
      {
        if (Time.realtimeSinceStartup >= deadline) Assert.Fail(diagnostic + " (" + Timeout + " second timeout)");
        yield return null;
      }
    }
    private bool HasRow(string id, int depth)
    {
      foreach (var row in gallery.MenuService.Session.Rows)
        if (row.Action.Id.ToString() == id && row.Depth == depth) return true;
      return false;
    }
    private MenuActionWidget FindWidget(string label)
    {
      foreach (var widget in gallery.MenuService.Presenter.Root.GetComponentsInChildren<MenuActionWidget>())
        if (widget.Label != null && widget.Label.text == label) return widget;
      return null;
    }
    private void AssertContained()
    {
      var presenter = gallery.MenuService.Presenter;
      var aware = presenter as IMenuViewportAwarePresenter;
      Assert.That(aware, Is.Not.Null);
      Assert.That(aware.FitsViewport, Is.True, aware.PlacementDiagnostic);
      var corners = new Vector3[4]; presenter.Root.GetWorldCorners(corners);
      Rect viewport = gallery.Canvas.pixelRect;
      var camera = gallery.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : gallery.Canvas.worldCamera;
      foreach (var corner in corners)
      {
        Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner);
        Assert.That(point.x, Is.InRange(viewport.xMin - 2, viewport.xMax + 2), "Menu extends beyond the horizontal viewport");
        Assert.That(point.y, Is.InRange(viewport.yMin - 2, viewport.yMax + 2), "Menu extends beyond the vertical viewport");
      }
    }
  }
}
#endif
