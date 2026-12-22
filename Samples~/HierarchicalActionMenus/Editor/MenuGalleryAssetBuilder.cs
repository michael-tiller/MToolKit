using System;
using System.Collections.Generic;
using System.IO;
using MToolKit.ContextMenus.Authoring;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Input;
using MToolKit.ContextMenus.Presentation;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.UI.Scaling;
using MToolKit.Theme;
using MToolKit.Theme.Spacing;
using MToolKit.Theme.Swatch;
using MToolKit.Theme.Typeset;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using ThemeAsset = MToolKit.Theme.Theme;

namespace MToolKit.ContextMenus.Samples.Editor
{
  /// <summary>Creates editable Unity assets; generated assets contain no editor-only factory dependency.</summary>
  public static class MenuGalleryAssetBuilder
  {
    private const int HudSortingOrder = 1000;

    public static string DefaultOutputRoot
      => "Assets/Samples/MToolKit/" + (PackageInfo.FindForAssembly(typeof(MenuSession).Assembly)?.version ?? "Local")
        + "/HierarchicalActionMenus";

    [MenuItem("Tools/MToolKit/Samples/Create Action Menu Gallery")]
    public static void CreateGallery() => Build(DefaultOutputRoot);

    /// <summary>Creates a gallery in an unused destination without replacing authored assets or saving caller work.</summary>
    public static string Build(string outputRoot)
    {
      if (EditorApplication.isPlayingOrWillChangePlaymode)
        throw new InvalidOperationException("Create the menu gallery outside Play Mode.");
      outputRoot = outputRoot?.Replace('\\', '/').TrimEnd('/');
      if (string.IsNullOrWhiteSpace(outputRoot) || !outputRoot.StartsWith("Assets/", StringComparison.Ordinal) ||
          outputRoot.Contains("..")) throw new ArgumentException("The gallery output must be a child of Assets.", nameof(outputRoot));
      string scenePath = outputRoot + "/ActionMenuGallery.unity";
      for (int i = 0; i < SceneManager.sceneCount; i++)
      {
        if (SceneManager.GetSceneAt(i).path == scenePath)
          throw new InvalidOperationException("Close the existing ActionMenuGallery scene before regenerating its assets.");
        if (string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))
          throw new InvalidOperationException("Save open untitled scenes before generating the action-menu gallery; the builder does not save caller scenes.");
      }
      EnsureUnusedDestination(outputRoot);
      EnsureNoUnrelatedDirtyAssets(outputRoot);
      var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
        "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
      if (font == null) throw new InvalidOperationException("Import TMP Essentials (LiberationSans SDF) before creating this sample.");
      Folder(outputRoot);
      string stagingPath = outputRoot + "/__MenuGalleryAuthoring.unity";
      var previous = SceneManager.GetActiveScene();
      var staging = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
      try
      {
        SceneManager.SetActiveScene(staging);
        if (!EditorSceneManager.SaveScene(staging, stagingPath))
          throw new InvalidOperationException("Unity could not save the private menu authoring scene.");
        return BuildOwned(outputRoot, scenePath, font);
      }
      finally
      {
        if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
        if (staging.IsValid() && staging.isLoaded) EditorSceneManager.CloseScene(staging, true);
        AssetDatabase.DeleteAsset(stagingPath);
      }
    }

    private static readonly string[] GeneratedFolders = { "Actions", "Input", "Prefabs", "Profiles", "Theme", "Icons" };
    private static void EnsureUnusedDestination(string root)
    {
      foreach (string folder in GeneratedFolders)
        if (Directory.Exists(root + "/" + folder) || File.Exists(root + "/" + folder))
          throw new InvalidOperationException("Generated gallery data already exists at '" + root + "/" + folder
            + "'. Edit the existing assets or choose a new destination; generation never overwrites them.");
      foreach (string file in new[] { "ActionMenuGallery.unity", "__MenuGalleryAuthoring.unity" })
        if (File.Exists(root + "/" + file))
          throw new InvalidOperationException("A gallery scene already exists at '" + root + "/" + file + "'. Choose a new destination.");
    }

    private static void EnsureNoUnrelatedDirtyAssets(string root)
    {
      // Unity SaveScene flushes dirty persistent assets even when they are not referenced
      // by the scene being saved. Refuse before writing instead of saving caller edits.
      var paths = new HashSet<string>(StringComparer.Ordinal);
      foreach (var asset in Resources.FindObjectsOfTypeAll<Object>())
      {
        if (asset == null || !EditorUtility.IsPersistent(asset) || !EditorUtility.IsDirty(asset)) continue;
        // Imported shader/font/texture objects carry dirty internal caches. Scene saving
        // cannot serialize those foreign objects back to their source file. Keep actual
        // native asset edits and importer settings protected without blocking on caches.
        if (!AssetDatabase.IsNativeAsset(asset) && !(asset is AssetImporter)) continue;
        string path = AssetDatabase.GetAssetPath(asset);
        if (string.IsNullOrEmpty(path) || !(path.StartsWith("Assets/", StringComparison.Ordinal)
            || path.StartsWith("Packages/", StringComparison.Ordinal))) continue;
        bool owned = false;
        foreach (string folder in GeneratedFolders)
          if (path.StartsWith(root + "/" + folder + "/", StringComparison.Ordinal)) { owned = true; break; }
        if (!owned) paths.Add(path);
      }
      if (paths.Count == 0) return;
      var sorted = new List<string>(paths); sorted.Sort(StringComparer.Ordinal);
      throw new InvalidOperationException("Save or discard unrelated asset edits before generating the gallery. Unity scene saving"
        + " would otherwise write these dirty assets: " + string.Join(", ", sorted));
    }

    private static void SaveOwnedAssets(string root)
    {
      foreach (string folder in GeneratedFolders)
        foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { root + "/" + folder }))
        {
          var asset = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid));
          if (asset != null) AssetDatabase.SaveAssetIfDirty(asset);
        }
    }

    private static string BuildOwned(string outputRoot, string scenePath, TMP_FontAsset font)
    {
      Folder(outputRoot);
      foreach (string folder in GeneratedFolders) Folder(outputRoot + "/" + folder);
      var input = CreateInput(outputRoot);
      var promptSettings = MenuGalleryGlyphAuthoring.Create(outputRoot, font);
      var refs = CreateReferences(outputRoot, input);
      var icons = CreateIcons(outputRoot);
      var artwork = CreateArtwork(outputRoot);
      var theme = CreateThemes(outputRoot, font);
      var secondary = SavePrefab(outputRoot, "SecondaryAction", () => SecondaryWidget(font, theme.Label));
      var row = SavePrefab(outputRoot, "ListRow", () => ActionWidget("List row", font, theme.Label, true, true, false));
      SavePrefab(outputRoot, "RadialLabelIcon", () => ActionWidget("Radial label and icon", font, theme.Label, true, true, true));
      var iconOnly = SavePrefab(outputRoot, "IconOnly", () => ActionWidget("Icon only", font, theme.Label, false, true, true));
      var pieItem = SavePrefab(outputRoot, "InteractionButton", () => ActionWidget("Interaction button", font, theme.Label, true, true, false));
      var center = SavePrefab(outputRoot, "CenterInformation", () => Center(font, theme.Label, theme.Description, secondary));
      SavePrefab(outputRoot, "CustomCenter", () => CustomCenter(font));
      var listPresenter = Presenter<ListMenuPresenter>(outputRoot, "ListPresenter");
      var radialPresenter = Presenter<RadialMenuPresenter>(outputRoot, "RadialPresenter");
      var customPresenter = Presenter<GalleryCustomPresenter>(outputRoot, "CustomCardPresenter");
      var bindings = Bindings(refs);
      var inputProfiles = CreateContextProfiles(outputRoot, refs);
      var list = Profile(outputRoot, "ListContextMenu", listPresenter, row, null, theme.Skin, bindings);
      list.Navigation = MenuNavigationPolicy.Inline; list.ShowCenter = false; list.MaximumVisibleItems = 10;
      list.ListWidth = 380; list.RowHeight = 48; list.Anchor = MenuAnchorPolicy.Centered;
      list.ListOverflow = MenuListOverflowPolicy.Scrolling;
      list.ListShowActionControls = true;
      var fallback = Asset<MenuProfile>(outputRoot + "/Profiles/ListFallback.asset");
      EditorUtility.CopySerialized(list, fallback);
      fallback.name = "ListFallback";
      var wheel = Profile(outputRoot, "WheelContextMenu", radialPresenter, iconOnly, center, theme.Skin, bindings);
      wheel.SecondaryPrefab = secondary; wheel.AngularGap = 5; wheel.InnerRadius = 200;
      wheel.RingWidth = 144;
      wheel.PreferSingleArtwork = true;
      var interactions = Profile(outputRoot, "PieContextMenu", radialPresenter, pieItem, center, theme.Skin, bindings);
      interactions.DrawSegments = false; interactions.WidgetSize = new Vector2(300, 64);
      interactions.InnerRadius = 292; interactions.RingWidth = 40;
      interactions.ShowBackControlInSubmenus = true;
      var concentric = Profile(outputRoot, "NestedWheelContextMenu", radialPresenter, iconOnly, center, theme.Skin, bindings);
      concentric.Navigation = MenuNavigationPolicy.Concentric; concentric.RingWidth = 60; concentric.RingGap = 10;
      concentric.ChildRingWidth = 144; concentric.ChildArcDegrees = 120; concentric.SecondaryPrefab = secondary; concentric.InnerRadius = 200;
      concentric.PreferSingleArtwork = true;
      var custom = Profile(outputRoot, "ReplacementCards", customPresenter, pieItem, null, theme.LocalSkin, bindings);
      custom.Navigation = MenuNavigationPolicy.Replacement; custom.ListWidth = 380; custom.RowHeight = 80;
      custom.MaximumVisibleItems = 8; custom.ShowCenter = false;
      var heldGamepad = Asset<MenuDeviceInputProfile>(outputRoot + "/Input/HeldGamepadWheel.asset");
      heldGamepad.DeviceLayout = "Gamepad";
      heldGamepad.Confirmation = MenuConfirmationPolicy.ReleaseRootLeafToConfirm;
      wheel.Confirmation = MenuConfirmationPolicy.ReleaseRootLeafToConfirm;
      wheel.DeviceInputProfiles = new[] { heldGamepad };
      concentric.Confirmation = MenuConfirmationPolicy.Explicit;
      foreach (var profile in new[] { wheel, concentric, interactions })
      {
        profile.UseRadialPromptLayout = true;
        profile.RadialLeftAuxiliaryIndex = 0;
        profile.RadialRightAuxiliaryIndex = 1;
      }
      EditorUtility.SetDirty(heldGamepad);
      list.ContextInputProfile = inputProfiles.Menu;
      wheel.ContextInputProfile = inputProfiles.Wheel;
      interactions.ContextInputProfile = inputProfiles.Radial;
      concentric.ContextInputProfile = inputProfiles.Radial;
      foreach (var profile in new[] { wheel, interactions, concentric, custom }) profile.FallbackProfile = fallback;
      foreach (var profile in new[] { list, fallback, wheel, interactions, concentric, custom })
      {
        profile.ShowBackControl = false;
        EditorUtility.SetDirty(profile);
        if (!profile.Validate(out string diagnostic)) throw new InvalidOperationException(profile.name + ": " + diagnostic);
      }
      var (actions, workshopActions, equipmentActions) = CreateActions(outputRoot, icons, artwork, refs);
      var config = Asset<MenuHostConfig>(outputRoot + "/Profiles/GalleryHost.asset");
      config.DefaultProfile = concentric;
      config.ForegroundSortingOffset = HudSortingOrder + 100;
      config.Profiles = new[]
      {
        new NamedMenuProfile { Name = MenuGalleryController.WheelContextMenu, Profile = wheel },
        new NamedMenuProfile { Name = MenuGalleryController.PieContextMenu, Profile = interactions },
        new NamedMenuProfile { Name = MenuGalleryController.ListContextMenu, Profile = list },
        new NamedMenuProfile { Name = MenuGalleryController.NestedWheelContextMenu, Profile = concentric }
      };
      EditorUtility.SetDirty(config);
      SaveOwnedAssets(outputRoot);
      CreateScene(scenePath, font, config, actions, workshopActions, equipmentActions,
        input, theme, promptSettings, inputProfiles.Opening);
      SaveOwnedAssets(outputRoot);
      Debug.Log("Created editable action-menu gallery at " + scenePath + ". Open this scene and enter Play Mode to validate it.");
      return scenePath;
    }

    private static MenuProfile Profile(string root, string name, GameObject presenter, GameObject item,
      GameObject center, MenuSkin skin, MenuInputBindings bindings)
    {
      var profile = Asset<MenuProfile>(root + "/Profiles/" + name + ".asset");
      profile.PresenterPrefab = presenter; profile.PresenterReference = null;
      profile.ItemPrefab = item; profile.CenterPrefab = center; profile.SecondaryPrefab = null;
      profile.Skin = skin; profile.InputBindings = bindings; profile.Navigation = MenuNavigationPolicy.Replacement;
      profile.InnerRadius = 165; profile.RingWidth = 80; profile.RingGap = 12; profile.ChildRingWidth = 70;
      profile.StartAngle = 90; profile.Clockwise = true; profile.AngularGap = 3; profile.ChildArcDegrees = 120;
      profile.MaximumVisibleItems = 8; profile.ListWidth = 360; profile.RowHeight = 48;
      profile.WidgetSize = new Vector2(96, 64); profile.MinimumTargetSize = 40;
      profile.ShowCenter = center != null; profile.Backdrop = true; profile.DrawSegments = true;
      profile.ReducedMotion = true; profile.AnalogDeadZone = .25f; profile.AnalogHysteresis = 6;
      profile.Anchor = MenuAnchorPolicy.Centered;
      return profile;
    }

    private static InputActionAsset CreateInput(string root)
    {
      string path = root + "/Input/ActionMenuGallery.inputactions";
      var existing = AssetDatabase.LoadAssetAtPath<InputActionAsset>(path);
      if (existing != null)
      {
        foreach (string required in new[] { "UI/Point", "UI/Click", "UI/Navigate", "UI/AnyKey", "Shared/Pause",
          "Shared/OpenContext", "Shared/HoldWheel", "Shared/Theme", "Shared/ScaleUp", "Shared/ScaleDown", "Shared/ResetScale", "Shared/NextStyle",
          "Player/Fire", "Player/Move", "Menu/Navigate", "Menu/RadialNavigate", "Menu/WheelNavigate", "Menu/Submit", "Menu/Back",
          "Menu/Secondary", "Menu/PreviousVariant", "Menu/PreviousWeapon", "Menu/NextWeapon", "Menu/NextWheel" })
          if (existing.FindAction(required) == null)
            throw new InvalidOperationException("Existing gallery input asset is missing " + required + ". Choose another output folder to create a fresh sample.");
        return existing;
      }
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      try
      {
        asset.name = "ActionMenuGallery";
        var player = asset.AddActionMap("Player");
        var movement = player.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
        movement.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
          .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        movement.AddBinding("<Gamepad>/leftStick");
        Button(player, "Fire", "<Keyboard>/enter", "<Gamepad>/buttonSouth");
        var ui = asset.AddActionMap("UI");
        var point = ui.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position", expectedControlLayout: "Vector2");
        point.AddBinding("<Pen>/position");
        point.AddBinding("<Touchscreen>/touch*/position");
        var click = ui.AddAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton", expectedControlLayout: "Button");
        click.AddBinding("<Touchscreen>/touch*/press");
        ui.AddAction("RightClick", InputActionType.PassThrough, "<Mouse>/rightButton", expectedControlLayout: "Button");
        ui.AddAction("Scroll", InputActionType.PassThrough, "<Mouse>/scroll", expectedControlLayout: "Vector2");
        var uiNavigate = ui.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2");
        Directions(uiNavigate, false);
        uiNavigate.AddBinding("<Gamepad>/rightStick");
        Button(ui, "Submit", "<Keyboard>/enter", "<Gamepad>/buttonSouth");
        Button(ui, "Cancel"); // Semantic Menu/Back owns Back while the menu is open.
        Button(ui, "AnyKey", "<Keyboard>/anyKey");
        var shared = asset.AddActionMap("Shared");
        Button(shared, "Pause");
        Button(shared, "OpenContext", "<Mouse>/rightButton", "<Keyboard>/f1", "<Gamepad>/select");
        shared.FindAction("OpenContext", true).AddBinding("<Touchscreen>/primaryTouch/press",
          interactions: "hold(duration=0.45)");
        Button(shared, "HoldWheel", "<Keyboard>/tab", "<Gamepad>/leftShoulder");
        Button(shared, "Theme", "<Keyboard>/f8");
        Button(shared, "ScaleUp", "<Keyboard>/equals"); Button(shared, "ScaleDown", "<Keyboard>/minus");
        Button(shared, "ResetScale", "<Keyboard>/space", "<Gamepad>/buttonWest");
        Button(shared, "NextStyle", "<Keyboard>/f2", "<Gamepad>/rightStickPress");
        var menu = asset.AddActionMap("Menu");
        Directions(menu.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2"),
          true, reserveHorizontalDpad: true);
        Directions(menu.AddAction("RadialNavigate", InputActionType.Value, expectedControlLayout: "Vector2"),
          true, rightStick: true, reserveHorizontalDpad: true);
        Directions(menu.AddAction("WheelNavigate", InputActionType.Value, expectedControlLayout: "Vector2"),
          true, rightStick: true, reserveHorizontalDpad: true);
        Button(menu, "Submit", "<Keyboard>/enter", "<Gamepad>/rightShoulder", "<Gamepad>/buttonSouth");
        Button(menu, "Back", "<Mouse>/rightButton", "<Keyboard>/escape", "<Gamepad>/buttonEast");
        Button(menu, "Cancel", "<Keyboard>/backspace", "<Gamepad>/start");
        Button(menu, "PageForward", "<Keyboard>/pageDown", "<Gamepad>/buttonWest");
        Button(menu, "PageBackward", "<Keyboard>/pageUp", "<Gamepad>/leftStickPress");
        Button(menu, "Secondary", "<Keyboard>/x", "<Gamepad>/dpad/right");
        Button(menu, "PreviousVariant", "<Keyboard>/z", "<Gamepad>/dpad/left");
        Button(menu, "PreviousWeapon", "<Keyboard>/q", "<Gamepad>/leftTrigger");
        Button(menu, "NextWeapon", "<Keyboard>/e", "<Gamepad>/rightTrigger");
        Button(menu, "NextWheel", "<Keyboard>/r", "<Gamepad>/buttonNorth");
        File.WriteAllText(path, asset.ToJson());
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        return AssetDatabase.LoadAssetAtPath<InputActionAsset>(path)
          ?? throw new InvalidOperationException("Unity could not import the gallery input asset.");
      }
      finally { Object.DestroyImmediate(asset); }
    }

    private static void Directions(InputAction action, bool wasd, bool rightStick = false, bool reserveHorizontalDpad = false)
    {
      action.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
        .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
      if (wasd) action.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
        .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
      if (reserveHorizontalDpad)
        action.AddCompositeBinding("2DVector").With("Up", "<Gamepad>/dpad/up").With("Down", "<Gamepad>/dpad/down");
      else action.AddBinding("<Gamepad>/dpad");
      action.AddBinding(rightStick ? "<Gamepad>/rightStick" : "<Gamepad>/leftStick");
    }
    private static void Button(InputActionMap map, string name, params string[] paths)
    {
      var action = map.AddAction(name, InputActionType.Button, expectedControlLayout: "Button");
      foreach (string path in paths) action.AddBinding(path);
    }
    private static Dictionary<string, InputActionReference> CreateReferences(string root, InputActionAsset asset)
    {
      var result = new Dictionary<string, InputActionReference>(StringComparer.Ordinal);
      foreach (var map in asset.actionMaps) foreach (var action in map.actions)
      {
        string key = map.name + "/" + action.name;
        string path = root + "/Input/" + map.name + "_" + action.name + ".asset";
        var reference = AssetDatabase.LoadAssetAtPath<InputActionReference>(path);
        if (reference == null) { reference = InputActionReference.Create(action); AssetDatabase.CreateAsset(reference, path); }
        else reference.Set(action);
        EditorUtility.SetDirty(reference); result.Add(key, reference);
      }
      return result;
    }
    private static MenuInputBindings Bindings(IReadOnlyDictionary<string, InputActionReference> refs)
    {
      var bindings = new MenuInputBindings();
      bindings.Configure(navigate: refs["Menu/Navigate"], point: refs["UI/Point"], click: refs["UI/Click"],
        submit: refs["Menu/Submit"], back: refs["Menu/Back"], cancel: refs["Menu/Cancel"],
        pageForward: refs["Menu/PageForward"], pageBackward: refs["Menu/PageBackward"],
        hold: refs["Shared/HoldWheel"], secondary: new[] { refs["Menu/PreviousWeapon"], refs["Menu/NextWeapon"],
          refs["Menu/PreviousVariant"], refs["Menu/Secondary"] },
        useNativeUguiNavigation: false, routePointerClick: true);
      return bindings;
    }

    private static (InputContextProfile Menu, InputContextProfile Radial, InputContextProfile Wheel,
      InputContextProfile Opening) CreateContextProfiles(
      string root, IReadOnlyDictionary<string, InputActionReference> refs)
    {
      var press = Asset<InputPressActivation>(root + "/Input/ContextPress.asset");
      var continuous = Asset<InputContinuousValueActivation>(root + "/Input/ContextContinuous.asset");
      var repeat = Asset<InputRepeatActivation>(root + "/Input/ContextRepeat.asset");
      var roles = new Dictionary<InputRoleId, InputRoleDefinition>();
      InputContextProfile Create(string name, IReadOnlyList<(InputRoleId Role, string Action, InputActivationDefinition Activation)> entries,
        string rolePrefix = null)
      {
        var profile = Asset<InputContextProfile>(root + "/Input/" + name + ".asset");
        var serialized = new SerializedObject(profile);
        var bindings = serialized.FindProperty("bindings");
        bindings.arraySize = entries.Count;
        for (int i = 0; i < entries.Count; i++)
        {
          var entry = entries[i];
          if (!roles.TryGetValue(entry.Role, out var role))
          {
            role = Asset<InputRoleDefinition>(root + "/Input/" + (rolePrefix ?? name) + "Role" + i + ".asset");
            Set(role, "stableGuid", p => p.stringValue = entry.Role.Value.ToString("D"));
            roles.Add(entry.Role, role);
          }
          var binding = bindings.GetArrayElementAtIndex(i);
          binding.FindPropertyRelative("stableGestureGuid").stringValue = Guid.NewGuid().ToString("D");
          binding.FindPropertyRelative("role").objectReferenceValue = role;
          binding.FindPropertyRelative("action").objectReferenceValue = refs[entry.Action];
          binding.FindPropertyRelative("activation").objectReferenceValue = entry.Activation;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(profile);
        return profile;
      }
      var common = new (InputRoleId Role, string Action, InputActivationDefinition Activation)[]
      {
        (InputStandardRoles.Navigate, "Menu/Navigate", repeat),
        (InputStandardRoles.Point, "UI/Point", continuous),
        (InputStandardRoles.Submit, "Menu/Submit", press),
        (InputStandardRoles.PointerSubmit, "UI/Click", press),
        (InputStandardRoles.Back, "Menu/Back", press),
        (InputStandardRoles.DismissAll, "Menu/Cancel", press),
        (InputStandardRoles.Next, "Menu/PageForward", press),
        (InputStandardRoles.Previous, "Menu/PageBackward", press),
        (InputStandardRoles.Auxiliary, "Menu/PreviousWeapon", press),
        (InputStandardRoles.Additional, "Menu/NextWeapon", press),
        (InputStandardRoles.FurtherAuxiliary1, "Menu/PreviousVariant", press),
        (InputStandardRoles.FurtherAuxiliary2, "Menu/Secondary", press)
      };
      var menu = Create("MenuContext", common);
      var radialEntries = new List<(InputRoleId, string, InputActivationDefinition)>(common);
      radialEntries[0] = (InputStandardRoles.Navigate, "Menu/RadialNavigate", repeat);
      var radial = Create("RadialContext", radialEntries, "MenuContext");
      var wheelEntries = new List<(InputRoleId, string, InputActivationDefinition)>(common)
      {
        (MenuInputRoles.NextWheel, "Menu/NextWheel", press)
      };
      wheelEntries[0] = (InputStandardRoles.Navigate, "Menu/WheelNavigate", repeat);
      var wheel = Create("WheelContext", wheelEntries, "MenuContext");
      var opening = Create("OpeningContext", new[]
      {
        (InputStandardRoles.OpenContext, "Shared/OpenContext", (InputActivationDefinition)press),
        (MenuGalleryInputRoles.Hold, "Shared/HoldWheel", (InputActivationDefinition)press),
        (MenuGalleryInputRoles.Theme, "Shared/Theme", (InputActivationDefinition)press),
        (MenuGalleryInputRoles.ScaleUp, "Shared/ScaleUp", (InputActivationDefinition)press),
        (MenuGalleryInputRoles.ScaleDown, "Shared/ScaleDown", (InputActivationDefinition)press),
        (MenuGalleryInputRoles.NextStyle, "Shared/NextStyle", (InputActivationDefinition)press)
      });
      return (menu, radial, wheel, opening);
    }

    private static (MenuActionSetSO Actions, MenuActionSetSO Workshop, MenuActionSetSO Equipment) CreateActions(
      string root, Sprite[] icons, Sprite artwork,
      IReadOnlyDictionary<string, InputActionReference> refs)
    {
      T Definition<T>(string id, string label, int icon = 0) where T : MenuActionDefinitionSO
      {
        var item = Asset<T>(root + "/Actions/" + id + ".asset");
        item.Id = "gallery." + id; item.Label = label; item.LabelKey = null;
        item.DescriptionKey = null; item.Description = label + ": the same action in every presentation.";
        item.Icon = icons[icon % icons.Length]; item.BindingHint = refs["Menu/Submit"];
        item.SecondaryActions = Array.Empty<MenuActionDefinitionSO>(); EditorUtility.SetDirty(item); return item;
      }
      GalleryCommandDefinitionSO Command(string id, string label, string cost = null, MenuActionOutcome outcome = MenuActionOutcome.Close)
      {
        var action = Definition<GalleryCommandDefinitionSO>(id, label);
        action.CostText = cost; action.Outcome = outcome; action.UnavailableReason = null; return action;
      }
      MenuSubmenuDefinitionSO Submenu(string id, string label, params MenuActionDefinitionSO[] children)
      {
        var submenu = Definition<MenuSubmenuDefinitionSO>(id, label, 1);
        submenu.Children = children; submenu.Provider = null; submenu.Primary = null; submenu.ProfileOverride = null; return submenu;
      }
      var variant = Definition<GalleryVariantDefinitionSO>("cycle-variant", "Next ammunition", 2);
      variant.Icon = null; variant.Image = artwork;
      variant.Description = "Choose the next ammunition type.";
      variant.BindingHint = refs["Menu/Secondary"];
      var previousVariant = Definition<GalleryVariantDefinitionSO>("previous-variant", "Previous ammunition", 2);
      previousVariant.Icon = null; previousVariant.Image = artwork;
      previousVariant.Description = "Choose the previous ammunition type.";
      previousVariant.Backwards = true;
      previousVariant.BindingHint = refs["Menu/PreviousVariant"];
      var revolver = Command("equip-revolver", "Revolver", "Equipment: sidearm");
      revolver.Image = artwork;
      revolver.Description = "Equip the selected sidearm.";
      var bow = Command("equip-bow", "Bow", "Equipment: ranged");
      foreach (var weapon in new[] { revolver, bow })
      {
        weapon.SecondaryActions = new MenuActionDefinitionSO[] { previousVariant, variant };
        weapon.AmmunitionIcons = icons;
        weapon.PreviousWeaponBinding = refs["Menu/PreviousWeapon"];
        weapon.NextWeaponBinding = refs["Menu/NextWeapon"];
      }
      revolver.WeaponTypes = new[] { "Service Revolver", "Military Pistol" };
      revolver.WeaponImages = new[] { artwork, icons[1] };
      bow.WeaponTypes = new[] { "Short Bow", "Crossbow" };
      bow.Icon = null;
      bow.Image = icons[0];
      bow.WeaponImages = new[] { icons[0], icons[2] };
      var equipment = Submenu("equipment", "Equipment", revolver, bow, Command("equip-tools", "Tools"));
      var reinforced = Command("reinforced-door", "Reinforced door", "Cost: 4 metal + 2 timber");
      var metal = Submenu("metal-doors", "Metal doors", reinforced, Command("sliding-door", "Sliding door", "Cost: 6 metal"));
      var doors = Submenu("doors", "Doors", Command("wood-door", "Wooden door", "Cost: 3 timber"), metal);
      var build = Submenu("build", "Build", doors, Command("wall", "Wall", "Cost: 2 stone"),
        Command("floor", "Floor", "Cost: 2 timber"), Command("lamp", "Lamp", "Cost: 1 metal"));
      build.Image = artwork;
      var social = Submenu("interactions", "Interactions", Command("greet", "Greet"), Command("chat", "Chat"),
        Submenu("conversation", "Conversation", Command("ask", "Ask a question"), Command("share", "Share an idea")));
      social.Icon = null; social.Image = artwork;
      social.Description = "Choose a social interaction.";
      var toggle = Definition<GalleryToggleDefinitionSO>("snap", "Snap to grid", 2);
      var careful = Definition<GalleryChoiceDefinitionSO>("careful", "Careful mode", 2); careful.Group = "mode"; careful.Value = "careful";
      var quick = Definition<GalleryChoiceDefinitionSO>("quick", "Quick mode", 2); quick.Group = "mode"; quick.Value = "quick";
      var header = Definition<MenuHeaderDefinitionSO>("preferences-header", "Settings and live state"); header.BindingHint = null; header.Icon = null;
      var provider = Asset<GalleryChildrenProviderSO>(root + "/Actions/StockProvider.asset");
      provider.Icon = icons[2]; provider.Image = artwork; provider.IdPrefix = "gallery.stock";
      EditorUtility.SetDirty(provider);
      var inventory = Submenu("inventory", "Available inventory"); inventory.Provider = provider;
      var settings = Submenu("settings", "Preferences", header, toggle, careful, quick, inventory);
      settings.Icon = icons[0];
      var disabled = Command("unavailable", "Unavailable recipe", "Cost: unavailable"); disabled.UnavailableReason = "Requires an unavailable ingredient";
      disabled.Image = artwork;
      MenuActionSetSO SetOf(string name, params MenuActionDefinitionSO[] definitions)
      {
        var set = Asset<MenuActionSetSO>(root + "/Actions/" + name + ".asset");
        set.Actions = definitions;
        EditorUtility.SetDirty(set);
        return set;
      }
      return (SetOf("GalleryActions", build, equipment, social, settings, disabled),
        SetOf("WorkshopActions", build.Children), SetOf("EquipmentActions", equipment.Children));
    }

    private sealed class GalleryTheme
    {
      public MenuSkin Skin, LocalSkin;
      public Typeset Label, Description;
      public ThemeAsset Dark, Light;
      public ThemeRegistry Registry;
    }
    private static GalleryTheme CreateThemes(string root, TMP_FontAsset font)
    {
      string themeRoot = root + "/Theme";
      var label = Asset<Typeset>(themeRoot + "/Label.asset");
      var description = Asset<Typeset>(themeRoot + "/Description.asset");
      var bindingHint = Asset<Typeset>(themeRoot + "/BindingHint.asset");
      void ConfigureTypeset(Typeset typeset, string id, float size, float minimum, float accessibleMinimum)
      {
        Set(typeset, "semId", p => p.stringValue = id);
        Set(typeset, Backing("Font"), p => p.objectReferenceValue = font);
        Set(typeset, Backing("FontSize"), p => p.floatValue = size);
        Set(typeset, Backing("FontSizeMin"), p => p.floatValue = minimum);
        Set(typeset, Backing("AccessibleFontSizeMin"), p => p.floatValue = accessibleMinimum);
        Set(typeset, Backing("AutoSizeFont"), p => p.boolValue = true);
      }
      ConfigureTypeset(label, "menu.label", 18, 16, 16);
      ConfigureTypeset(description, "menu.description", 16, 16, 16);
      ConfigureTypeset(bindingHint, "menu.bindingHint", 24, 20, 35);
      var typography = Asset<TypesetStyleRegistry>(themeRoot + "/Typesets.asset");
      SetArray(typography, Backing("Typesets"), new Object[] { label, description, bindingHint });
      var spacing = Asset<Spacing>(themeRoot + "/Spacing.asset");
      Set(spacing, "semId", p => p.stringValue = "menu.spacing");
      Set(spacing, Backing("Gap"), p => p.floatValue = 6);
      var spacings = Asset<SpacingRegistry>(themeRoot + "/Spacings.asset");
      SetArray(spacings, Backing("Spacings"), new Object[] { spacing });
      var skin = Asset<MenuSkin>(themeRoot + "/SemanticSkin.asset");
      skin.Colors = Array.Empty<MenuSkinColor>(); skin.OverrideTheme = false;
      skin.LabelTypeset = label; skin.DescriptionTypeset = description; skin.Spacing = spacing;
      skin.BindingHintTypeset = bindingHint;
      ThemeAsset MakeTheme(string name, bool light)
      {
        var swatches = new List<Object>();
        foreach (MenuVisualRole role in Enum.GetValues(typeof(MenuVisualRole)))
        {
          var swatch = Asset<Swatch>(themeRoot + "/" + name + role + ".asset");
          Set(swatch, "semId", p => p.stringValue = "menu." + role.ToString().ToLowerInvariant());
          Set(swatch, Backing("Type"), p => p.enumValueIndex = (int)ESwatchType.Color);
          Color color = MenuSkin.DefaultColor(role);
          if (light)
          {
            if (role == MenuVisualRole.Label || role == MenuVisualRole.Icon) color = new Color(.08f, .12f, .18f);
            else if (role == MenuVisualRole.Description) color = new Color(.18f, .22f, .28f);
            else if (role == MenuVisualRole.Normal || role == MenuVisualRole.Center) color = new Color(.9f, .93f, .97f, .98f);
            else if (role == MenuVisualRole.Background) color = new Color(.65f, .7f, .8f, .9f);
            else if (role == MenuVisualRole.Disabled) color = new Color(.7f, .72f, .75f, .75f);
            else if (role == MenuVisualRole.Selected) color = new Color(.4f, .72f, .95f);
          }
          Set(swatch, Backing("Color"), p => p.colorValue = color);
          swatches.Add(swatch); if (!light) skin.SetSwatch(role, swatch);
        }
        var registry = Asset<SwatchRegistry>(themeRoot + "/" + name + "Swatches.asset");
        SetArray(registry, Backing("Swatches"), swatches.ToArray());
        var theme = Asset<ThemeAsset>(themeRoot + "/" + name + ".asset");
        Set(theme, "semId", p => p.stringValue = "gallery." + name.ToLowerInvariant());
        Set(theme, Backing("SwatchRegistry"), p => p.objectReferenceValue = registry);
        Set(theme, Backing("TypesetStyleRegistry"), p => p.objectReferenceValue = typography);
        Set(theme, Backing("SpacingRegistry"), p => p.objectReferenceValue = spacings);
        return theme;
      }
      var dark = MakeTheme("Dark", false); var lightTheme = MakeTheme("Light", true);
      var registryThemes = Asset<ThemeRegistry>(themeRoot + "/Themes.asset");
      SetArray(registryThemes, Backing("Themes"), new Object[] { dark, lightTheme });
      var localSkin = Asset<MenuSkin>(themeRoot + "/LocalOverrideSkin.asset");
      localSkin.Colors = Array.Empty<MenuSkinColor>(); localSkin.LabelTypeset = label; localSkin.DescriptionTypeset = description;
      localSkin.Spacing = spacing; localSkin.OverrideTheme = false;
      localSkin.BindingHintTypeset = bindingHint;
      foreach (var entry in skin.Colors) localSkin.SetSwatch(entry.Role, entry.Swatch);
      localSkin.SetColor(MenuVisualRole.Selected, new Color(.7f, .35f, .75f));
      EditorUtility.SetDirty(skin); EditorUtility.SetDirty(localSkin);
      return new GalleryTheme { Skin = skin, LocalSkin = localSkin, Label = label, Description = description,
        Dark = dark, Light = lightTheme, Registry = registryThemes };
    }

    private static Sprite[] CreateIcons(string root)
    {
      var result = new Sprite[3];
      for (int icon = 0; icon < result.Length; icon++)
      {
        string path = root + "/Icons/Symbol" + icon + ".png";
        if (!File.Exists(path))
        {
          var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
          try
          {
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
              float dx = x - 31.5f, dy = y - 31.5f, radius = Mathf.Sqrt(dx * dx + dy * dy);
              bool solid = icon == 0 ? Mathf.Abs(dx) < 5 || Mathf.Abs(dy) < 5
                : icon == 1 ? Mathf.Abs(dx) + Mathf.Abs(dy) < 25 && Mathf.Abs(dx) + Mathf.Abs(dy) > 16
                : radius < 24 && radius > 16;
              texture.SetPixel(x, y, solid ? Color.white : Color.clear);
            }
            texture.Apply(); File.WriteAllBytes(path, texture.EncodeToPNG());
          }
          finally { Object.DestroyImmediate(texture); }
          AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
          var importer = (TextureImporter)AssetImporter.GetAtPath(path);
          importer.textureType = TextureImporterType.Sprite; importer.spritePixelsPerUnit = 64;
          importer.spriteImportMode = SpriteImportMode.Single;
          importer.alphaIsTransparency = true; importer.mipmapEnabled = false; importer.SaveAndReimport();
        }
        result[icon] = AssetDatabase.LoadAssetAtPath<Sprite>(path)
          ?? throw new InvalidOperationException("The generated icon is not a sprite: " + path);
      }
      return result;
    }

    private static Sprite CreateArtwork(string root)
    {
      string path = root + "/Icons/ActionArtwork.png";
      if (!File.Exists(path))
      {
        // Original full-color sample artwork: a supply crate against sky and grass.
        // It intentionally differs from the monochrome semantic icon sprites.
        var texture = new Texture2D(128, 96, TextureFormat.RGBA32, false);
        try
        {
          for (int y = 0; y < texture.height; y++) for (int x = 0; x < texture.width; x++)
          {
            Color color = Color.Lerp(new Color(.08f, .25f, .5f), new Color(.18f, .65f, .82f), y / 95f);
            if (y < 24) color = new Color(.12f, .42f, .26f);
            if (x >= 34 && x < 94 && y >= 24 && y < 65) color = new Color(.92f, .52f, .18f);
            if (x >= 31 && x < 97 && y >= 59 && y < 68) color = new Color(.99f, .73f, .32f);
            if (((x >= 46 && x < 52) || (x >= 76 && x < 82)) && y >= 24 && y < 65)
              color = new Color(.95f, .87f, .65f);
            texture.SetPixel(x, y, color);
          }
          texture.Apply(); File.WriteAllBytes(path, texture.EncodeToPNG());
        }
        finally { Object.DestroyImmediate(texture); }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 64; importer.mipmapEnabled = false; importer.sRGBTexture = true;
        importer.SaveAndReimport();
      }
      return AssetDatabase.LoadAssetAtPath<Sprite>(path)
        ?? throw new InvalidOperationException("The generated artwork is not a sprite: " + path);
    }

    private static GameObject ActionWidget(string name, TMP_FontAsset font, Typeset labelTypeset,
      bool withLabel, bool withIcon, bool radial)
    {
      var created = MenuWidgetFactory.CreateItem(null);
      var root = created.Rect; root.name = name;
      root.sizeDelta = new Vector2(radial ? 96 : 240, radial ? 64 : 48);
      var widget = created.DefaultWidget;
      var background = root.GetComponent<Image>(); background.color = new Color(.12f, .14f, .18f, radial ? 0 : .95f);
      background.raycastTarget = !radial; // Native wedges own hit testing for icon/label sectors.
      widget.Background = radial ? null : background;
      var content = (RectTransform)root.Find("Content");
      if (withIcon)
      {
        var icon = widget.Icon;
        icon.rectTransform.sizeDelta = new Vector2(28, 28);
        var element = icon.GetComponent<LayoutElement>();
        element.minWidth = element.preferredWidth = element.minHeight = element.preferredHeight = 28;
      }
      else { Object.DestroyImmediate(widget.Icon.gameObject); widget.Icon = null; }
      if (withLabel)
      {
        widget.Label.font = font;
        widget.Label.alignment = radial ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        var preset = widget.Label.GetComponent<TypesetPreset>(); preset.ConfigureTarget(widget.Label);
        preset.SetOverrideTheme(true); preset.SetStart(labelTypeset);
      }
      else { Object.DestroyImmediate(widget.Label.gameObject); widget.Label = null; }
      if (radial && withLabel)
      {
        // Artwork and the optional label stack; the compact icon overlays the artwork
        // as an independent sibling, so hiding either sprite cannot hide the other.
        Object.DestroyImmediate(content.GetComponent<SpacingPreset>());
        Object.DestroyImmediate(content.GetComponent<HorizontalLayoutGroup>());
        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter; layout.spacing = 2;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var spacing = content.gameObject.AddComponent<SpacingPreset>(); spacing.ConfigureTarget(layout);
        widget.SpacingTargets = new[] { spacing };
        widget.ActionImage.rectTransform.sizeDelta = new Vector2(48, 36);
        if (widget.Icon != null)
        {
          widget.Icon.GetComponent<LayoutElement>().ignoreLayout = true;
          widget.Icon.rectTransform.anchorMin = widget.Icon.rectTransform.anchorMax = new Vector2(.5f, .5f);
          widget.Icon.rectTransform.anchoredPosition = new Vector2(20, 20);
          widget.Icon.rectTransform.sizeDelta = new Vector2(24, 24);
          widget.Icon.transform.SetAsLastSibling();
        }
        if (widget.Label != null) widget.Label.rectTransform.sizeDelta = new Vector2(96, 20);
      }
      else if (radial)
      {
        content.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleCenter;
        widget.CollapseIconWhenEmpty = true;
        widget.BindingHint.GetComponent<LayoutElement>().ignoreLayout = true;
      }
      // Wheel selection is indicated by the native sector's outer edge.
      // Keep row/Pie/secondary markers; only generated radial widgets omit it.
      if (radial)
      {
        var marker = widget.Highlight.gameObject;
        widget.Highlight = null;
        Object.DestroyImmediate(marker);
      }
      else widget.Highlight.gameObject.name = "Selection marker";
      widget.Check.rectTransform.anchoredPosition = new Vector2(-5, -5);
      widget.Check.rectTransform.sizeDelta = new Vector2(8, 8);
      root.gameObject.AddComponent<LayoutElement>().preferredHeight = 40;
      return root.gameObject;
    }
    private static GameObject SecondaryWidget(TMP_FontAsset font, Typeset labelTypeset)
    {
      var root = ActionWidget("Secondary action", font, labelTypeset, true, true, false);
      var widget = root.GetComponent<MenuActionWidget>(); widget.BackgroundRole = MenuVisualRole.Auxiliary;
      widget.BindingHint.overflowMode = TextOverflowModes.Overflow;
      widget.BindingHint.GetComponent<LayoutElement>().preferredWidth = -1;
      foreach (var media in new[] { widget.Icon, widget.ActionImage })
      {
        media.rectTransform.sizeDelta = new Vector2(16, 16);
        var dimensions = media.GetComponent<LayoutElement>();
        dimensions.minWidth = dimensions.preferredWidth = dimensions.minHeight = dimensions.preferredHeight = 16;
      }
      ((RectTransform)root.transform).sizeDelta = new Vector2(200, 44);
      var label = root.GetComponent<MenuActionWidget>().Label.rectTransform;
      label.offsetMin = new Vector2(8, 0); label.offsetMax = new Vector2(-8, 0);
      var element = root.GetComponent<LayoutElement>();
      element.minWidth = element.minHeight = 40; element.preferredWidth = 200; element.preferredHeight = 44;
      return root;
    }
    private static GameObject Center(TMP_FontAsset font, Typeset labelTypeset, Typeset descriptionTypeset, GameObject secondary)
    {
      var created = MenuWidgetFactory.CreateCenter(null, secondaryPrefab: secondary);
      var root = created.Rect; root.name = "Center information"; root.sizeDelta = new Vector2(220, 320);
      var widget = (MenuCenterWidget)created.DefaultWidget;
      var content = (RectTransform)root.Find("Main content");
      content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, .5f);
      content.anchoredPosition = new Vector2(0, 3); content.sizeDelta = new Vector2(200, 270);
      var mainLayout = content.GetComponent<VerticalLayoutGroup>();
      mainLayout.padding = new RectOffset(); mainLayout.spacing = 2;
      var cost = MenuWidgetFactory.Text("Cost", content, 16); widget.Cost = cost;
      var variant = MenuWidgetFactory.Text("Variant", content, 16); widget.Variant = variant;
      widget.OptionListContainer = variant.rectTransform;
      cost.transform.SetSiblingIndex(3); variant.transform.SetSiblingIndex(4);
      foreach (var text in new[] { widget.Label, widget.Description, widget.DisabledReason, cost, variant, widget.BindingHint })
      {
        text.font = font;
        var element = text.GetComponent<LayoutElement>() ?? text.gameObject.AddComponent<LayoutElement>();
        element.minHeight = 0; element.preferredHeight = text == widget.Description ? 48 : -1; element.flexibleHeight = 0;
        var preset = text.GetComponent<TypesetPreset>(); preset.ConfigureTarget(text);
        preset.SetOverrideTheme(true); preset.SetStart(text == widget.Label ? labelTypeset : descriptionTypeset);
      }
      var container = widget.SecondaryContainer; Place(container, new Vector2(0, -109), new Vector2(200, 92));
      container.pivot = new Vector2(.5f, .5f);
      // Keep the factory's native vertical layout and semantic spacing binding: each auxiliary owns one readable full-width row.
      var layout = container.GetComponent<VerticalLayoutGroup>(); layout.spacing = 4;
      layout.childControlWidth = layout.childControlHeight = true;
      layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
      var fitter = container.gameObject.AddComponent<ContentSizeFitter>();
      fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
      fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
      widget.BackgroundRole = MenuVisualRole.Center;
      return root.gameObject;
    }
    private static GameObject CustomCenter(TMP_FontAsset font)
    {
      var root = Rect("Custom information", null); root.sizeDelta = new Vector2(176, 180);
      var widget = root.gameObject.AddComponent<GalleryCenterWidget>();
      widget.Title = Text("Custom title", root, font, 19); Place(widget.Title.rectTransform, new Vector2(0, 58), new Vector2(172, 40));
      widget.Details = Text("Custom details", root, font, 16); Place(widget.Details.rectTransform, Vector2.zero, new Vector2(172, 80));
      widget.Hint = Text("Custom hint", root, font, 16); Place(widget.Hint.rectTransform, new Vector2(0, -64), new Vector2(172, 30));
      return root.gameObject;
    }
    private static GameObject Presenter<T>(string root, string name) where T : Component
      => SavePrefab(root, name, () => { var go = Rect(name, null).gameObject; go.AddComponent<T>(); return go; });
    private static GameObject SavePrefab(string root, string name, Func<GameObject> create)
    {
      GameObject temporary = null;
      try
      {
        string path = root + "/Prefabs/" + name + ".prefab";
        if (File.Exists(path)) throw new InvalidOperationException("A prefab already exists at '" + path + "'. Generation never overwrites it.");
        temporary = create();
        var saved = PrefabUtility.SaveAsPrefabAsset(temporary, path);
        return saved;
      }
      finally { if (temporary != null) Object.DestroyImmediate(temporary); }
    }

    private static void CreateScene(string path, TMP_FontAsset font, MenuHostConfig config,
      MenuActionSetSO actions, MenuActionSetSO workshopActions, MenuActionSetSO equipmentActions,
      InputActionAsset input, GalleryTheme theme, MToolKit.Runtime.Input.Prompts.InputPromptSettings promptSettings,
      InputContextProfile openingProfile)
    {
      var previous = SceneManager.GetActiveScene();
      var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
      try
      {
        SceneManager.SetActiveScene(scene);
        var clearCamera = new GameObject("Gallery clear camera", typeof(Camera)).GetComponent<Camera>();
        clearCamera.clearFlags = CameraClearFlags.SolidColor; clearCamera.backgroundColor = Color.black;
        clearCamera.cullingMask = 0; clearCamera.depth = -100;
        var canvasObject = new GameObject("Action Menu Gallery", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasObject.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 1000); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; scaler.matchWidthOrHeight = .5f;
        var scaling = canvasObject.AddComponent<UserUiScaleCanvas>(); scaling.MinimumLogicalViewport = new Vector2(480, 320);
        var host = canvasObject.AddComponent<ContextMenuHost>();
        var controller = canvasObject.AddComponent<MenuGalleryController>();
        controller.Host = host; controller.HostConfig = config; controller.ActionSet = actions; controller.InputActions = input;
        controller.WorkshopActions = workshopActions; controller.EquipmentActions = equipmentActions;
        controller.OpeningInputProfile = openingProfile;
        controller.PromptSettings = promptSettings;
        controller.Canvas = canvas; controller.ScaleCanvas = scaling; controller.DarkTheme = theme.Dark; controller.LightTheme = theme.Light;
        var eventObject = new GameObject("Gallery Event System", typeof(EventSystem), typeof(InputSystemUIInputModule));
        controller.InputModule = eventObject.GetComponent<InputSystemUIInputModule>();
        var themeObject = new GameObject("Gallery Theme"); themeObject.SetActive(false);
        var current = themeObject.AddComponent<MenuGalleryTheme>();
        Set(current, Backing("ThemeRegistry"), p => p.objectReferenceValue = theme.Registry);
        Set(current, Backing("DefaultTheme"), p => p.objectReferenceValue = theme.Dark);
        controller.StandaloneTheme = current; controller.OwnStandaloneTheme = true; themeObject.SetActive(true);
        var controls = Rect("Gallery controls", canvas.transform);
        controls.anchorMin = Vector2.zero; controls.anchorMax = Vector2.one; controls.offsetMin = controls.offsetMax = Vector2.zero;
        var overlay = controls.gameObject.AddComponent<Canvas>(); overlay.overrideSorting = true; overlay.sortingOrder = HudSortingOrder;
        controls.gameObject.AddComponent<GraphicRaycaster>();
        var title = Text("Title", controls, font, 24); title.text = "One action hierarchy - four presentations";
        AnchorTop(title.rectTransform, new Vector2(0, -24), new Vector2(900, 40));
        string[] styles = { MenuGalleryController.WheelContextMenu, MenuGalleryController.PieContextMenu,
          MenuGalleryController.ListContextMenu, MenuGalleryController.NestedWheelContextMenu };
        for (int i = 0; i < styles.Length; i++)
        {
          var button = Control(controls, font, styles[i], new Vector2((i - (styles.Length - 1) * .5f) * 230, -66), new Vector2(220, 40));
          UnityEventTools.AddStringPersistentListener(button.onClick, controller.OpenStyle, styles[i]);
        }
        var callbacks = new UnityAction[] { controller.ToggleCommands, controller.ToggleSecondary, controller.InvalidateTarget,
          controller.RestoreTarget, controller.ToggleTheme, controller.NextStyle, controller.OpenAtEdge };
        string[] names = { "Toggle commands", "Toggle secondary", "Invalidate target", "Restore target", "Theme",
          "Next style", "Open at edge" };
        for (int i = 0; i < callbacks.Length; i++)
        {
          var button = Control(controls, font, names[i], new Vector2(120, -180 - i * 48), new Vector2(200, 40));
          var buttonRect = (RectTransform)button.transform;
          buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(0, 1);
          UnityEventTools.AddPersistentListener(button.onClick, callbacks[i]);
        }
        ConfigureCommandHud(controller, controls, font);
        ConfigureScaleActions(controller, controls, font);
        EnsureNoUnrelatedDirtyAssets(Path.GetDirectoryName(path)?.Replace('\\', '/'));
        if (!EditorSceneManager.SaveScene(scene, path)) throw new InvalidOperationException("Unity could not save the action-menu gallery scene.");
      }
      finally
      {
        if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
        EditorSceneManager.CloseScene(scene, true);
      }
    }
    /// <summary>Creates only the shared command HUD and moves its existing status label; never regenerates a gallery or saves assets/scenes.</summary>
    public static MenuGalleryCommandHud ConfigureCommandHud(MenuGalleryController controller, Transform controls, TMP_FontAsset font)
    {
      if (controller == null || controls == null || font == null)
        throw new ArgumentException("A gallery controller, its controls parent, and a TMP font are required.");
      if (controller.gameObject.scene != controls.gameObject.scene)
        throw new InvalidOperationException("Gallery controls must belong to the controller's scene.");
      if (controller.CommandHud != null || controls.GetComponentInChildren<MenuGalleryCommandHud>(true) != null)
        throw new InvalidOperationException("The gallery already has a command HUD. Existing custom HUDs are never replaced.");

      if (controller.Status == null) controller.Status = Text("Status", controls, font, 16);
      var status = controller.Status.rectTransform;
      status.anchorMin = status.anchorMax = status.pivot = Vector2.one;
      status.anchoredPosition = new Vector2(-24, -110);
      status.sizeDelta = new Vector2(360, 240);
      controller.Status.alignment = TextAlignmentOptions.TopRight;
      controller.Status.textWrappingMode = TextWrappingModes.Normal;
      controller.Status.overflowMode = TextOverflowModes.Overflow;
      if (controller.Hints != null) { controller.Hints.text = string.Empty; controller.Hints.gameObject.SetActive(false); }

      var frame = Rect("Command hints", controls);
      frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.right;
      frame.anchoredPosition = new Vector2(-24, 24);
      frame.sizeDelta = new Vector2(360, 172);
      var stack = frame.gameObject.AddComponent<VerticalLayoutGroup>();
      stack.spacing = 4; stack.childAlignment = TextAnchor.LowerRight;
      stack.childControlWidth = stack.childControlHeight = true;
      stack.childForceExpandWidth = true; stack.childForceExpandHeight = false;
      var fit = frame.gameObject.AddComponent<ContentSizeFitter>();
      fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
      fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
      var hud = frame.gameObject.AddComponent<MenuGalleryCommandHud>();
      string[] labels = { "Hold", "Confirm", "Back" };
      string[] paths = { "Shared/HoldWheel", "Menu/Submit", "Menu/Back" };
      var rows = new MenuGalleryHudRow[labels.Length];
      for (int i = 0; i < rows.Length; i++)
      {
        var row = Rect(labels[i], frame);
        row.sizeDelta = new Vector2(360, 40);
        var dimensions = row.gameObject.AddComponent<LayoutElement>();
        dimensions.minHeight = dimensions.preferredHeight = 40;
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12; layout.childAlignment = TextAnchor.MiddleRight;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var label = Text("Label", row, font, 18);
        label.text = labels[i]; label.alignment = TextAlignmentOptions.MidlineRight;
        label.textWrappingMode = TextWrappingModes.NoWrap; label.overflowMode = TextOverflowModes.Overflow;
        var labelSize = label.gameObject.AddComponent<LayoutElement>();
        labelSize.minWidth = Mathf.Ceil(label.GetPreferredValues(labels[i], Mathf.Infinity, Mathf.Infinity).x);
        labelSize.flexibleWidth = 1;
        var glyph = Text("Glyph", row, font, 18);
        glyph.alignment = TextAlignmentOptions.Midline;
        glyph.textWrappingMode = TextWrappingModes.NoWrap; glyph.overflowMode = TextOverflowModes.Overflow;
        var glyphSize = glyph.gameObject.AddComponent<LayoutElement>();
        glyphSize.minWidth = glyphSize.preferredWidth = 28;
        var image = row.gameObject.AddComponent<Image>(); image.color = Color.clear;
        var button = row.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        rows[i] = new MenuGalleryHudRow { Label = labels[i], ActionPath = paths[i],
          LabelTarget = label, GlyphTarget = glyph, Button = button };
      }
      hud.Rows = rows; controller.CommandHud = hud;
      return hud;
    }
    public static void ConfigureScaleActions(MenuGalleryController controller, Transform controls, TMP_FontAsset font)
    {
      var frame = Rect("UI scale actions", controls);
      frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.zero;
      frame.anchoredPosition = new Vector2(24, 24);
      frame.sizeDelta = new Vector2(0, 48);
      var strip = frame.gameObject.AddComponent<GlyphInputActionStrip>();
      var layout = frame.GetComponent<HorizontalLayoutGroup>();
      layout.spacing = 12;
      layout.childAlignment = TextAnchor.MiddleLeft;
      layout.childControlWidth = layout.childControlHeight = true;
      layout.childForceExpandWidth = layout.childForceExpandHeight = false;
      var fit = frame.gameObject.AddComponent<ContentSizeFitter>();
      fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

      var actions = new List<GlyphInputAction>();
      foreach (string caption in new[] { "UI scale -", "UI scale +", "Reset scale" })
      {
        var button = Control(frame, font, caption, Vector2.zero, new Vector2(120, 48));
        button.targetGraphic.color = Color.clear;
        var label = button.GetComponentInChildren<TMP_Text>();
        button.targetGraphic = label;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var control = button.gameObject.AddComponent<GlyphInputAction>();
        var dimensions = button.GetComponent<LayoutElement>();
        dimensions.minWidth = dimensions.preferredWidth = 120;
        dimensions.minHeight = dimensions.preferredHeight = 48;
        label.fontSize = 18;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        actions.Add(control);
      }
      strip.SetActions(actions);
      controller.ScaleActions = strip;
      controller.ResetScaleActivation = AssetDatabase.LoadAssetAtPath<InputHoldActivation>(
        "Packages/com.michael-tiller.mtoolkit/Runtime/Input/Profiles/HoldToConfirm.asset")
        ?? throw new InvalidOperationException("The HoldToConfirm activation asset is missing.");
    }

    private static Button Control(Transform parent, TMP_FontAsset font, string label, Vector2 position, Vector2 size)
    {
      var rect = Rect(label, parent); AnchorTop(rect, position, size);
      var image = rect.gameObject.AddComponent<Image>(); image.color = new Color(.16f, .21f, .3f, .98f);
      var button = rect.gameObject.AddComponent<Button>(); button.targetGraphic = image;
      var text = Text("Label", rect, font, 16); text.text = label; Stretch(text.rectTransform, new Vector2(6, 2), new Vector2(6, 2));
      return button;
    }
    private static RectTransform Rect(string name, Transform parent)
    {
      var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false); return (RectTransform)go.transform;
    }
    private static TMP_Text Text(string name, Transform parent, TMP_FontAsset font, float size)
    {
      var text = Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
      text.font = font; text.fontSize = size; text.color = Color.white; text.raycastTarget = false;
      text.alignment = TextAlignmentOptions.Center; text.textWrappingMode = TextWrappingModes.Normal;
      text.overflowMode = TextOverflowModes.Ellipsis; return text;
    }
    private static void Place(RectTransform rect, Vector2 position, Vector2 size, bool centered = true)
    {
      if (centered) rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
      rect.pivot = new Vector2(.5f, .5f); rect.anchoredPosition = position; rect.sizeDelta = size;
    }
    private static void AnchorTop(RectTransform rect, Vector2 position, Vector2 size)
    { rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1); Place(rect, position, size, false); }
    private static void Stretch(RectTransform rect, Vector2 minimum, Vector2 maximum)
    { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = minimum; rect.offsetMax = -maximum; }
    private static T Asset<T>(string path) where T : ScriptableObject
    {
      if (File.Exists(path)) throw new InvalidOperationException("Another asset type already occupies " + path);
      var asset = ScriptableObject.CreateInstance<T>(); asset.name = Path.GetFileNameWithoutExtension(path);
      AssetDatabase.CreateAsset(asset, path); return asset;
    }
    private static void Folder(string path)
    {
      if (AssetDatabase.IsValidFolder(path)) return;
      string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
      if (string.IsNullOrEmpty(parent)) throw new ArgumentException("Invalid asset folder " + path);
      Folder(parent); AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
    private static string Backing(string property) => "<" + property + ">k__BackingField";
    private static void Set(Object target, string property, Action<SerializedProperty> assign)
    {
      var serialized = new SerializedObject(target);
      var field = serialized.FindProperty(property)
        ?? throw new InvalidOperationException(target.GetType().Name + " does not serialize '" + property + "'.");
      assign(field); serialized.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(target);
    }
    private static void SetArray(Object target, string property, Object[] values)
      => Set(target, property, p => { p.arraySize = values.Length; for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; });
  }
}
