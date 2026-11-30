using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus.Input;
using MToolKit.ContextMenus;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Hosting;
using MToolKit.ContextMenus.Presentation;
using MToolKit.Runtime.AssetLoader.Interfaces;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenus
{
  public sealed class ContextualHostHoldPresenter : MonoBehaviour, IContextMenuPresenter, IMenuPointerConfirmationTarget
  {
    public int Begins, Ends, Cancels;
    public Vector2 LastPoint, LastDirection, PointAtRelease, DirectionAtRelease;
    public bool LastAnalog;
    public RectTransform Root => (RectTransform)transform;
    public void Bind(MenuSession session, MenuProfile profile, MenuPresentationContext context) { }
    public void Unbind() { }
    public void Navigate(Vector2 direction, bool analog) { LastDirection = direction; LastAnalog = analog; }
    public void Point(Vector2 position) => LastPoint = position;
    public void Confirm() { }
    public void Back() { }
    public void Cancel() => Cancels++;
    public void InvokeSecondary(int index) { }
    public void Page(int direction) { }
    public void SwitchRing() { }
    public void BeginHold() => Begins++;
    public void EndHold() { DirectionAtRelease = LastDirection; Ends++; }
    public void ConfirmPointer() => Confirm();
    public void EndPointerHold() { PointAtRelease = LastPoint; Ends++; }
  }

  public sealed class ContextualMenuInputRouterTests
  {
    [Test]
    public void DedicatedMenuActionsAreEnabledOnlyWhileAnOwnerNeedsThem()
    {
      using (var fixture = new Fixture(useDedicatedMenuMap: true))
      {
        var submit = fixture.RuntimeSubmit;
        Assert.That(submit.enabled, Is.False, "InputService does not enable the dedicated Menu map at startup.");
        var target = new Target();
        using (fixture.Open(target))
        {
          Assert.That(submit.enabled, Is.True, "The contextual menu must enable its scoped action.");
          fixture.Press(Key.Enter);
          Assert.That(target.Confirms, Is.EqualTo(1));
          Assert.That(fixture.GameplayInvocations, Is.Zero);
          using (fixture.Open(new Target(), 200))
            Assert.That(submit.enabled, Is.True);
          Assert.That(submit.enabled, Is.True, "Closing a second menu cannot disable an action still in use.");
        }
        Assert.That(submit.enabled, Is.False);

        using (fixture.Source.Ownership.AcquireActionEnablement(submit))
        {
          fixture.Open(target).Dispose();
          Assert.That(submit.enabled, Is.True, "The menu must respect independent enablement owners.");
        }
        Assert.That(submit.enabled, Is.False);
      }
    }

    [Test]
    public void AuthoredRolesDispatchOnceAndBlockGameplayWhileModal()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.Press(Key.Enter);
          fixture.Press(Key.Escape);
          fixture.Press(Key.PageDown);
          fixture.Press(Key.PageUp);
          fixture.Press(Key.Q);
          Assert.That(target.Confirms, Is.EqualTo(1));
          Assert.That(target.Backs, Is.EqualTo(1));
          Assert.That(target.Cancels, Is.Zero, "Back must not also cancel the menu.");
          Assert.That(target.Pages, Is.EqualTo(new[] { 1, -1 }));
          Assert.That(target.Secondaries, Is.EqualTo(new[] { 0 }));
          Assert.That(fixture.GameplayInvocations, Is.Zero, "Modal menu input must not fire gameplay.");
        }
      }
    }

    [Test]
    public void ShippedGalleryReferencesPackagedInputProfilesAndItsOwnPromptSettings()
    {
      var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(MenuProfile).Assembly);
      Assert.That(package, Is.Not.Null, "The saved gallery must come from the MToolKit package.");
      var root = Path.Combine(package.resolvedPath, "Samples~", "HierarchicalActionMenus");
      string GuidOf(string relative)
      {
        var metadata = File.ReadAllLines(Path.Combine(root, relative + ".meta"));
        foreach (var line in metadata)
          if (line.StartsWith("guid: ", StringComparison.Ordinal)) return line.Substring(6).Trim();
        Assert.Fail("Missing asset GUID: " + relative);
        return null;
      }
      string menu = GuidOf("Input/MenuContext.asset");
      string opening = GuidOf("Input/OpeningContext.asset");
      string prompt = GuidOf("Input/Glyphs/MenuPromptSettings.asset");
      foreach (string name in new[] { "ListContextMenu", "WheelContextMenu", "PieContextMenu", "NestedWheelContextMenu", "ReplacementCards" })
        Assert.That(File.ReadAllText(Path.Combine(root, "Profiles", name + ".asset")),
          Does.Contain("<ContextInputProfile>k__BackingField: {fileID: 11400000, guid: " + menu), name);
      var scene = File.ReadAllText(Path.Combine(root, "ActionMenuGallery.unity"));
      Assert.That(scene, Does.Contain("<OpeningInputProfile>k__BackingField: {fileID: 11400000, guid: " + opening));
      Assert.That(scene, Does.Contain("<PromptSettings>k__BackingField: {fileID: 11400000, guid: " + prompt));
      var profile = File.ReadAllText(Path.Combine(root, "Input", "MenuContext.asset"));
      foreach (string name in new[] { "UI_Click", "UI_Point", "Menu_Navigate", "Menu_Submit", "Menu_Back", "Menu_Secondary" })
        Assert.That(profile, Does.Contain("guid: " + GuidOf("Input/" + name + ".asset")), name);
    }

    [Test]
    public void RuntimeRebindingIsObservedByTheActiveMenu()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.RuntimeSubmit.ApplyBindingOverride("<Keyboard>/space");
          fixture.Press(Key.Enter);
          Assert.That(target.Confirms, Is.Zero);
          fixture.Press(Key.Space);
          Assert.That(target.Confirms, Is.EqualTo(1));
          Assert.That(fixture.AuthoredSubmit.bindings[0].overridePath, Is.Null);
        }
      }
    }

    [Test]
    public void IndependentModalContextsRestoreTheLatestGameplayMode()
    {
      using (var fixture = new Fixture())
      {
        var firstTarget = new Target();
        var secondTarget = new Target();
        using (var first = fixture.Open(firstTarget, 100))
        {
          using (var second = fixture.Open(secondTarget, 200))
          {
            Assert.That(fixture.Source.Ownership.HasModal, Is.True);
            fixture.Press(Key.Escape);
            Assert.That(secondTarget.Backs, Is.EqualTo(1));
            Assert.That(firstTarget.Backs, Is.Zero);
            fixture.Source.Ownership.SetDesiredMap(fixture.GameplayMap, false);
          }
          Assert.That(fixture.Source.Ownership.HasModal, Is.True);
          fixture.Press(Key.Escape);
          Assert.That(firstTarget.Backs, Is.EqualTo(1));
        }
        Assert.That(fixture.Source.Ownership.HasModal, Is.False);
        Assert.That(fixture.GameplayMap.enabled, Is.False, "Closing a menu must respect mode changes made while it was open.");
      }
    }

    [Test]
    public void StickNeutralAndDpadUseDistinctNavigationSemantics()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.Navigate(new Vector2(0.9f, 0), false);
          Assert.That(target.Navigation.Count, Is.GreaterThan(0));
          Assert.That(target.Navigation[target.Navigation.Count - 1].analog, Is.True);
          fixture.Navigate(Vector2.zero, false);
          Assert.That(target.Navigation[target.Navigation.Count - 1].analog, Is.True);
          Assert.That(target.Navigation[target.Navigation.Count - 1].direction, Is.EqualTo(Vector2.zero));
          target.Navigation.Clear();
          fixture.Navigate(Vector2.zero, true);
          Assert.That(target.Navigation.Count, Is.EqualTo(1));
          Assert.That(target.Navigation[0].analog, Is.False);
          Assert.That(target.Navigation[0].direction.x, Is.GreaterThan(0));
          fixture.Navigate(Vector2.zero, false);
          Assert.That(target.Navigation.Count, Is.EqualTo(1), "D-pad release must not navigate again.");
        }
      }
    }

    [Test]
    public void OpeningHoldTransfersItsPhysicalReleaseWithoutReplayingThePress()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        fixture.OpenByHolding(target);
        Assert.That(fixture.TransferAccepted, Is.True);
        Assert.That(target.HoldBegins, Is.EqualTo(1));
        Assert.That(target.Confirms, Is.Zero, "The opening press must not activate the new menu.");
        Assert.That(target.HoldEnds, Is.Zero);
        fixture.ReleaseKeyboard();
        Assert.That(target.HoldEnds, Is.EqualTo(1));
        Assert.That(target.Cancels, Is.Zero);
      }
    }

    [Test]
    public void LosingTheOpeningDeviceCancelsWithoutConfirmingTheHold()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        fixture.OpenByHolding(target);
        Assert.That(fixture.TransferAccepted, Is.True);
        fixture.DisableKeyboard();
        Assert.That(target.HoldEnds, Is.Zero, "Device loss cannot commit the selection.");
        Assert.That(target.Cancels, Is.EqualTo(1));
        Assert.That(target.Confirms, Is.Zero);
      }
    }

    [Test]
    public void TouchSubmitUsesPositionAwareConfirmation()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.Touch(true, new Vector2(120, 75));
          Assert.That(target.PointerConfirms, Is.EqualTo(1));
          Assert.That(target.Confirms, Is.Zero);
          Assert.That(target.LastPoint, Is.EqualTo(new Vector2(120, 75)));
        }
      }
    }

    [Test]
    public void DistinctPointerAndKeyboardSubmitActionsEachConfirmOnce()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.Press(Key.Enter);
          fixture.Touch(true, new Vector2(120, 75));
          Assert.That(target.Confirms, Is.EqualTo(1));
          Assert.That(target.PointerConfirms, Is.EqualTo(1));
          Assert.That(target.LastPoint, Is.EqualTo(new Vector2(120, 75)));
        }
      }
    }

    [Test]
    public void TouchConfirmationUsesTouchPositionAfterAnotherPointerWasActive()
    {
      using (var fixture = new Fixture())
      {
        var target = new Target();
        using (var router = fixture.Open(target))
        {
          fixture.MousePosition(new Vector2(610, 430));
          Assert.That(target.LastPoint, Is.EqualTo(new Vector2(610, 430)), "SETUP: mouse was the last pointer.");
          fixture.Touch(true, new Vector2(120, 75));
          Assert.That(target.PointerConfirms, Is.EqualTo(1));
          Assert.That(target.PointAtConfirm, Is.EqualTo(new Vector2(120, 75)),
            "The touch's own same-event position must be used, not the previous mouse position.");
        }
      }
    }

    [Test]
    public void HostUsesSharedContextAndDoesNotAlsoSubscribeLegacyBindings()
    {
      using (var fixture = new Fixture())
      {
        var canvas = new GameObject("context-host-canvas", typeof(RectTransform), typeof(Canvas));
        var prefab = new GameObject("context-host-presenter", typeof(RectTransform), typeof(MenuHostLifecyclePresenter));
        var profile = ScriptableObject.CreateInstance<MenuProfile>();
        var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
        var oldReference = InputActionReference.Create(fixture.AuthoredBack);
        try
        {
          profile.PresenterPrefab = prefab;
          profile.ContextInputProfile = fixture.Profile;
          profile.InputBindings.Configure(back: oldReference);
          hostConfig.DefaultProfile = profile;
          using var host = new ContextMenuHostService(hostConfig, actions: fixture.Source, coordinator: fixture.Coordinator);
          host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
            new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero)).GetAwaiter().GetResult();
          var presenter = (MenuHostLifecyclePresenter)host.Presenter;
          Assert.That(fixture.Source.Ownership.HasModal, Is.True, "The host must register a shared modal context.");
          fixture.Press(Key.Escape);
          Assert.That(presenter.BackCalls, Is.EqualTo(1), "A legacy binding must not duplicate the contextual Back command.");
          host.Close();
          Assert.That(fixture.Source.Ownership.HasModal, Is.False);
        }
        finally
        {
          Object.DestroyImmediate(oldReference);
          Object.DestroyImmediate(hostConfig);
          Object.DestroyImmediate(profile);
          Object.DestroyImmediate(prefab);
          Object.DestroyImmediate(canvas);
        }
      }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PendingHostTransfersTheOpeningGestureAndHandlesReleaseOrDeviceLoss(bool loseDevice)
    {
      using (var fixture = new Fixture())
      {
        var canvas = new GameObject("pending-host-canvas", typeof(RectTransform), typeof(Canvas));
        var prefab = new GameObject("pending-host-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
        var profile = ScriptableObject.CreateInstance<MenuProfile>();
        var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
        var loader = new DeferredLoader();
        try
        {
          profile.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
          profile.ContextInputProfile = fixture.Profile;
          hostConfig.DefaultProfile = profile;
          using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
          UniTask opening = default;
          fixture.BeginOpening((owner, gesture) =>
          {
            opening = host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
              new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero,
              openingOwner: owner, openingGesture: gesture)).Preserve();
          });
          Assert.That(fixture.Source.Ownership.HasModal, Is.True, "Pending loading must already own the opening gesture and modal input.");
          if (loseDevice) fixture.DisableKeyboard(); else fixture.ReleaseKeyboard();
          loader.Completion.TrySetResult(prefab);
          opening.GetAwaiter().GetResult();
          if (loseDevice)
          {
            Assert.That(host.IsOpen, Is.False, "A cancelled pending opener must never reopen from a late load.");
            Assert.That(fixture.Source.Ownership.HasModal, Is.False);
          }
          else
          {
            Assert.That(host.IsOpen, Is.True);
            var presenter = (ContextualHostHoldPresenter)host.Presenter;
            Assert.That(presenter.Begins, Is.EqualTo(1));
            Assert.That(presenter.Ends, Is.EqualTo(1), "The physical release must be delivered once after binding.");
            Assert.That(presenter.Cancels, Is.Zero);
          }
        }
        finally
        {
          loader.Completion.TrySetResult(prefab);
          Object.DestroyImmediate(hostConfig);
          Object.DestroyImmediate(profile);
          Object.DestroyImmediate(prefab);
          Object.DestroyImmediate(canvas);
        }
      }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PendingHeldMenuReplaysPhysicalSelectionBeforeRelease(bool pointer)
    {
      using (var fixture = new Fixture())
      {
        var canvas = new GameObject("pending-selection-canvas", typeof(RectTransform), typeof(Canvas));
        var prefab = new GameObject("pending-selection-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
        var profile = ScriptableObject.CreateInstance<MenuProfile>();
        var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
        var loader = new DeferredLoader();
        try
        {
          profile.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
          profile.ContextInputProfile = fixture.Profile;
          hostConfig.DefaultProfile = profile;
          using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
          UniTask opening = default;
          var position = new Vector2(172, 85);
          var direction = Vector2.right;
          fixture.BeginOpening((owner, gesture) =>
          {
            opening = host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
              new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero,
              openingOwner: owner, openingGesture: gesture)).Preserve();
          }, pointer);
          Assert.That(fixture.Source.Ownership.HasModal, Is.True);
          if (pointer) { fixture.MouseHold(position, false); fixture.MousePosition(new Vector2(300, 200)); }
          else { fixture.Navigate(direction, false); fixture.ReleaseKeyboard(); fixture.Navigate(Vector2.left, false); }
          loader.Completion.TrySetResult(prefab);
          opening.GetAwaiter().GetResult();
          var presenter = (ContextualHostHoldPresenter)host.Presenter;
          Assert.That(presenter.Ends, Is.EqualTo(1));
          if (pointer) Assert.That(presenter.PointAtRelease, Is.EqualTo(position), "The opening pointer's release position must reach the presenter before release.");
          else
          {
            Assert.That(presenter.LastAnalog, Is.True);
            Assert.That(presenter.DirectionAtRelease.x, Is.EqualTo(direction.x).Within(.001f));
            Assert.That(presenter.DirectionAtRelease.y, Is.EqualTo(direction.y).Within(.001f));
          }
        }
        finally
        {
          loader.Completion.TrySetResult(prefab);
          Object.DestroyImmediate(hostConfig);
          Object.DestroyImmediate(profile);
          Object.DestroyImmediate(prefab);
          Object.DestroyImmediate(canvas);
        }
      }
    }

    [Test]
    public void VisualOverrideInheritsRootContextWithoutLegacyBindings()
    {
      using (var fixture = new Fixture())
      {
        var canvas = new GameObject("override-canvas", typeof(RectTransform), typeof(Canvas));
        var rootPrefab = new GameObject("root-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
        var overridePrefab = new GameObject("override-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
        var root = ScriptableObject.CreateInstance<MenuProfile>();
        var visualOverride = ScriptableObject.CreateInstance<MenuProfile>();
        var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
        try
        {
          root.PresenterPrefab = rootPrefab;
          root.ContextInputProfile = fixture.Profile;
          root.InputBindings = null;
          visualOverride.PresenterPrefab = overridePrefab;
          visualOverride.InputBindings = null;
          hostConfig.DefaultProfile = root;
          var branch = new MenuAction("branch", new MenuLabel("Branch"),
            children: new[] { new MenuAction("child", new MenuLabel("Child")) }, presentationOverride: visualOverride);
          using var host = new ContextMenuHostService(hostConfig, actions: fixture.Source, coordinator: fixture.Coordinator);
          host.OpenAsync(new MenuOpenRequest(new[] { branch }, new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero))
            .GetAwaiter().GetResult();
          var initial = host.Presenter;
          host.Session.EnterSubmenuAsync(branch.Id).GetAwaiter().GetResult();
          Assert.That(host.IsOpen, Is.True, "A visual override inherits the active contextual input profile.");
          Assert.That(host.Presenter, Is.Not.SameAs(initial));
          Assert.That(host.Presenter.Root.name, Does.StartWith("override-presenter"));
          Assert.That(fixture.Source.Ownership.HasModal, Is.True);
        }
        finally
        {
          Object.DestroyImmediate(hostConfig);
          Object.DestroyImmediate(visualOverride);
          Object.DestroyImmediate(root);
          Object.DestroyImmediate(overridePrefab);
          Object.DestroyImmediate(rootPrefab);
          Object.DestroyImmediate(canvas);
        }
      }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PendingHostBackRespectsTheInputGuardAndCannotReopenAfterCancellation(bool allowed)
    {
      using (var fixture = new Fixture())
      {
        var canvas = new GameObject("pending-back-canvas", typeof(RectTransform), typeof(Canvas));
        var prefab = new GameObject("pending-back-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
        var profile = ScriptableObject.CreateInstance<MenuProfile>();
        var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
        var loader = new DeferredLoader();
        try
        {
          profile.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
          profile.ContextInputProfile = fixture.Profile;
          hostConfig.DefaultProfile = profile;
          using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
          var opening = host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
            new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero, backInputAllowed: () => allowed)).Preserve();
          Assert.That(fixture.Source.Ownership.HasModal, Is.True);
          fixture.Press(Key.Escape);
          Assert.That(fixture.Source.Ownership.HasModal, Is.EqualTo(!allowed),
            "Allowed Back must cancel the pending menu; a denied Back must leave it owned.");
          loader.Completion.TrySetResult(prefab);
          opening.GetAwaiter().GetResult();
          Assert.That(host.IsOpen, Is.EqualTo(!allowed), "A cancelled pending load must never reopen later.");
        }
        finally
        {
          loader.Completion.TrySetResult(prefab);
          Object.DestroyImmediate(hostConfig); Object.DestroyImmediate(profile);
          Object.DestroyImmediate(prefab); Object.DestroyImmediate(canvas);
        }
      }
    }

    private sealed class DeferredLoader : IRuntimeAssetService
    {
      public readonly UniTaskCompletionSource<GameObject> Completion = new UniTaskCompletionSource<GameObject>();
      public async UniTask<T> LoadAsync<T>(string key, CancellationToken token = default) where T : Object
        => (T)(Object)await Completion.Task;
      public void Release(Object asset) { }
    }

    private sealed class Target : IMenuInputTarget, IMenuPointerConfirmationTarget
    {
      public int Confirms, Backs, Cancels, HoldBegins, HoldEnds;
      public int PointerConfirms, PointerHoldEnds;
      public Vector2 LastPoint, PointAtConfirm;
      public readonly List<int> Pages = new List<int>();
      public readonly List<int> Secondaries = new List<int>();
      public readonly List<(Vector2 direction, bool analog)> Navigation = new List<(Vector2, bool)>();
      public void Navigate(Vector2 direction, bool analog) => Navigation.Add((direction, analog));
      public void Point(Vector2 position) => LastPoint = position;
      public void Confirm() => Confirms++;
      public void ConfirmPointer() { PointerConfirms++; PointAtConfirm = LastPoint; }
      public void Back() => Backs++;
      public void Cancel() => Cancels++;
      public void InvokeSecondary(int index) => Secondaries.Add(index);
      public void Page(int direction) => Pages.Add(direction);
      public void SwitchRing() { }
      public void BeginHold() => HoldBegins++;
      public void EndHold() => HoldEnds++;
      public void EndPointerHold() => PointerHoldEnds++;
    }

    private sealed class Fixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldPlayerUpdates;
      private readonly Keyboard previousKeyboard;
      private readonly Gamepad previousGamepad;
      private readonly Touchscreen previousTouchscreen;
      private readonly Mouse previousMouse;
      private readonly Keyboard keyboard;
      private readonly Gamepad gamepad;
      private readonly Touchscreen touchscreen;
      private readonly Mouse mouse;
      private readonly InputActionAsset asset;
      private readonly InputContextProfile profile;
      private readonly InputPressActivation activation;
      private readonly InputContinuousValueActivation continuous;
      private readonly List<Object> owned = new List<Object>();
      private readonly ContextualInputCoordinator coordinator;
      public readonly InputService Source;
      public readonly InputAction AuthoredSubmit;
      public InputAction AuthoredBack { get; private set; }
      public InputContextProfile Profile => profile;
      public IContextualInputCoordinator Coordinator => coordinator;
      private readonly InputAction authoredOpen;
      private IInputContextLease openingLease;
      private ContextualMenuInputRouter heldRouter;
      public bool TransferAccepted;
      public InputAction RuntimeSubmit => Source.RuntimeActions.FindAction(AuthoredSubmit.id);
      public InputActionMap GameplayMap => Source.RuntimeActions.FindActionMap("Gameplay");
      public int GameplayInvocations;

      public Fixture(bool useDedicatedMenuMap = false)
      {
        oldMode = settings.updateMode;
        oldBackground = settings.backgroundBehavior;
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        oldPlayerUpdates = (bool)feature.Invoke(settings, new object[] { Feature });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        previousKeyboard = Keyboard.current;
        previousGamepad = Gamepad.current;
        previousTouchscreen = Touchscreen.current;
        previousMouse = Mouse.current;
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.SetInternalFeatureFlag(Feature, true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        gamepad = InputSystem.AddDevice<Gamepad>();
        touchscreen = InputSystem.AddDevice<Touchscreen>();
        mouse = InputSystem.AddDevice<Mouse>();
        asset = ScriptableObject.CreateInstance<InputActionAsset>();
        var ui = asset.AddActionMap("UI");
        authoredOpen = asset.AddActionMap("Opening").AddAction("Open", InputActionType.Button, "<Keyboard>/h");
        authoredOpen.AddBinding("<Mouse>/rightButton");
        var menu = useDedicatedMenuMap ? asset.AddActionMap("Menu") : ui;
        AuthoredSubmit = menu.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        var pointerSubmit = ui.AddAction("Click", InputActionType.Button, "<Touchscreen>/primaryTouch/press");
        pointerSubmit.AddBinding("<Mouse>/leftButton");
        var back = ui.AddAction("Back", InputActionType.Button, "<Keyboard>/escape");
        AuthoredBack = back;
        var next = ui.AddAction("Next", InputActionType.Button, "<Keyboard>/pageDown");
        var previous = ui.AddAction("Previous", InputActionType.Button, "<Keyboard>/pageUp");
        var auxiliary = ui.AddAction("Auxiliary", InputActionType.Button, "<Keyboard>/q");
        var navigate = ui.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2");
        navigate.AddBinding("<Gamepad>/leftStick");
        navigate.AddBinding("<Gamepad>/dpad");
        var point = ui.AddAction("Point", InputActionType.PassThrough, "<Touchscreen>/primaryTouch/position", expectedControlLayout: "Vector2");
        point.AddBinding("<Mouse>/position");
        var gameplay = asset.AddActionMap("Gameplay");
        gameplay.AddAction("Fire", InputActionType.Button, "<Keyboard>/enter");
        activation = ScriptableObject.CreateInstance<InputPressActivation>();
        continuous = ScriptableObject.CreateInstance<InputContinuousValueActivation>();
        profile = ScriptableObject.CreateInstance<InputContextProfile>();
        var data = new SerializedObject(profile);
        var bindings = data.FindProperty("bindings");
        bindings.arraySize = 8;
        Bind(bindings, 0, InputStandardRoles.Submit, AuthoredSubmit);
        Bind(bindings, 1, InputStandardRoles.Back, back);
        Bind(bindings, 2, InputStandardRoles.Next, next);
        Bind(bindings, 3, InputStandardRoles.Previous, previous);
        Bind(bindings, 4, InputStandardRoles.Auxiliary, auxiliary);
        Bind(bindings, 5, InputStandardRoles.Navigate, navigate, continuous);
        Bind(bindings, 6, InputStandardRoles.Point, point, continuous);
        Bind(bindings, 7, InputStandardRoles.PointerSubmit, pointerSubmit);
        data.ApplyModifiedPropertiesWithoutUndo();
        Source = new InputService();
        Source.Initialize(asset);
        Source.RuntimeActions.devices = new InputDevice[] { keyboard, gamepad, touchscreen, mouse };
        Source.Enable();
        Source.Ownership.TrackGameplayMap(GameplayMap);
        Source.Ownership.SetDesiredMap(GameplayMap, true);
        GameplayMap.FindAction("Fire").performed += _ => GameplayInvocations++;
        coordinator = new ContextualInputCoordinator(Source);
      }

      private void Bind(SerializedProperty bindings, int index, InputRoleId id, InputAction action,
        InputActivationDefinition policy = null)
      {
        var role = ScriptableObject.CreateInstance<InputRoleDefinition>();
        var roleData = new SerializedObject(role);
        roleData.FindProperty("stableGuid").stringValue = id.Value.ToString("D");
        roleData.ApplyModifiedPropertiesWithoutUndo();
        var reference = InputActionReference.Create(action);
        owned.Add(role);
        owned.Add(reference);
        var binding = bindings.GetArrayElementAtIndex(index);
        binding.FindPropertyRelative("stableGestureGuid").stringValue = Guid.NewGuid().ToString("D");
        binding.FindPropertyRelative("role").objectReferenceValue = role;
        binding.FindPropertyRelative("action").objectReferenceValue = reference;
        binding.FindPropertyRelative("activation").objectReferenceValue = policy != null ? policy : activation;
      }

      public ContextualMenuInputRouter Open(Target target, int priority = 100)
        => new ContextualMenuInputRouter(target, profile, Source, coordinator, priority);

      public void Press(Key key)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        InputSystem.Update();
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        InputSystem.Update();
      }

      public void Navigate(Vector2 stick, bool dpadRight)
      {
        var state = new GamepadState { leftStick = stick };
        if (dpadRight) state = state.WithButton(GamepadButton.DpadRight);
        InputSystem.QueueStateEvent(gamepad, state);
        InputSystem.Update();
      }

      public void Touch(bool down, Vector2 position)
      {
        InputSystem.QueueStateEvent(touchscreen, new TouchState
        {
          touchId = 1, position = position,
          phase = down ? UnityEngine.InputSystem.TouchPhase.Began : UnityEngine.InputSystem.TouchPhase.Ended
        });
        InputSystem.Update();
      }

      public void MousePosition(Vector2 position)
      {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        InputSystem.Update();
      }

      public void OpenByHolding(Target target)
      {
        BeginOpening((owner, gesture) =>
        {
          heldRouter = Open(target);
          TransferAccepted = heldRouter.TryTransferHeldActivation(owner, gesture);
        });
      }

      public void BeginOpening(Action<IInputContextLease, InputGestureId> open, bool pointer = false)
      {
        var gesture = new InputGestureId(Guid.NewGuid());
        var command = InputCommand.Create(new InputCommandId(Guid.NewGuid()), this,
          new InputCommandState(true, true), (fixture, origin, cancellation) =>
          {
            open(fixture.openingLease, gesture);
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(InputStandardRoles.OpenContext, Source.ResolveRuntimeAction(authoredOpen),
          command, gesture, activation);
        openingLease = coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
          10, false, false, new[] { claim }));
        if (pointer) MouseHold(new Vector2(20, 20), true);
        else { InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H)); InputSystem.Update(); }
      }

      public void MouseHold(Vector2 position, bool down)
      {
        var state = new MouseState { position = position };
        if (down) state = state.WithButton(MouseButton.Right);
        InputSystem.QueueStateEvent(mouse, state);
        InputSystem.Update();
      }

      public void ReleaseKeyboard()
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        InputSystem.Update();
      }

      public void DisableKeyboard() => InputSystem.DisableDevice(keyboard);

      public void Dispose()
      {
        heldRouter?.Dispose();
        openingLease?.Dispose();
        coordinator.Dispose();
        Source.Dispose();
        if (keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (gamepad.added) InputSystem.RemoveDevice(gamepad);
        if (touchscreen.added) InputSystem.RemoveDevice(touchscreen);
        if (mouse.added) InputSystem.RemoveDevice(mouse);
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
        if (previousGamepad != null && previousGamepad.added) previousGamepad.MakeCurrent();
        if (previousTouchscreen != null && previousTouchscreen.added) previousTouchscreen.MakeCurrent();
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        settings.SetInternalFeatureFlag(Feature, oldPlayerUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
        foreach (var item in owned) Object.DestroyImmediate(item);
        Object.DestroyImmediate(profile);
        Object.DestroyImmediate(activation);
        Object.DestroyImmediate(continuous);
        Object.DestroyImmediate(asset);
      }
    }
  }
}
