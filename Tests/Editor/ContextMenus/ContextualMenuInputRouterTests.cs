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
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.AssetLoader.Interfaces;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenus
{
  public sealed class ContextualHostHoldPresenter : MonoBehaviour, IContextMenuPresenter, IMenuPointerConfirmationTarget,
    IMenuHeldLeafConfirmationTarget
  {
    public int Begins, Ends, Cancels, LeafEnds;
    public Vector2 LastPoint, LastDirection, PointAtRelease, DirectionAtRelease;
    public bool LastAnalog;
    public MenuPresentationContext Presentation { get; private set; }
    public RectTransform Root => (RectTransform)transform;
    public void Bind(MenuSession session, MenuProfile profile, MenuPresentationContext context) => Presentation = context;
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
    public void EndLeafHold(bool pointer)
    {
      PointAtRelease = LastPoint;
      DirectionAtRelease = LastDirection;
      LeafEnds++;
    }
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
    public void WheelGroupRolesAndThirdAuxiliaryDoNotReusePagingOrRingFocus()
    {
      using var fixture = new Fixture();
      var target = new Target();
      using var router = fixture.Open(target);
      fixture.Press(Key.Z);
      fixture.Press(Key.X);
      fixture.Press(Key.V);
      fixture.Press(Key.PageDown);

      Assert.That(target.WheelChanges, Is.EqualTo(new[] { -1, 1 }));
      Assert.That(target.Secondaries, Is.EqualTo(new[] { 2 }));
      Assert.That(target.Pages, Is.EqualTo(new[] { 1 }));
      Assert.That(target.RingSwitches, Is.Zero);
    }

    [Test]
    public void RightStickUsesContinuousAngularValues()
    {
      using var fixture = new Fixture();
      var target = new Target();
      using var router = fixture.Open(target);
      fixture.AimRightStick(new Vector2(.3f, .6f));
      Assert.That(target.Navigation, Is.Not.Empty);
      var selected = target.Navigation[target.Navigation.Count - 1];
      Assert.That(selected.analog, Is.True);
      Assert.That(selected.direction.y, Is.GreaterThan(selected.direction.x));
      Assert.That(selected.direction.x, Is.Positive);
      fixture.AimRightStick(Vector2.zero);
      Assert.That(target.Navigation[target.Navigation.Count - 1], Is.EqualTo((Vector2.zero, true)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HeldMenuChoosesReleasePolicyFromItsPhysicalOpener(bool gamepadOpening)
    {
      using var fixture = new Fixture();
      var canvas = new GameObject("device-profile-canvas", typeof(RectTransform), typeof(Canvas));
      var prefab = new GameObject("device-profile-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      var gamepadProfile = ScriptableObject.CreateInstance<MenuDeviceInputProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      try
      {
        profile.PresenterPrefab = prefab;
        profile.ContextInputProfile = fixture.Profile;
        profile.Confirmation = MenuConfirmationPolicy.Explicit;
        gamepadProfile.Platforms = new[] { Application.platform };
        gamepadProfile.DeviceLayout = "Gamepad";
        gamepadProfile.Confirmation = MenuConfirmationPolicy.ReleaseToConfirm;
        profile.DeviceInputProfiles = new[] { gamepadProfile };
        hostConfig.DefaultProfile = profile;
        using var host = new ContextMenuHostService(hostConfig, actions: fixture.Source, coordinator: fixture.Coordinator);
        fixture.BeginOpening((owner, gesture) =>
        {
          host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
            new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero, openingOwner: owner,
            openingGesture: gesture, openingDevice: gamepadOpening ? (InputDevice)fixture.Pad : fixture.KeyboardDevice))
            .GetAwaiter().GetResult();
        }, gamepadOpening: gamepadOpening);
        Assert.That(host.IsOpen, Is.True);
        var presenter = (ContextualHostHoldPresenter)host.Presenter;
        Assert.That(presenter.Begins, Is.EqualTo(1));
        Assert.That(fixture.Source.Ownership.HasModal, Is.True);

        if (gamepadOpening) fixture.AimRightStick(Vector2.zero);
        else fixture.ReleaseKeyboard();

        if (gamepadOpening)
        {
          Assert.That(presenter.LeafEnds, Is.EqualTo(1));
          Assert.That(presenter.Ends, Is.Zero, "Release must use the leaf-only path.");
        }
        else
        {
          Assert.That(presenter.LeafEnds, Is.Zero);
          Assert.That(presenter.Ends, Is.Zero);
          Assert.That(host.IsOpen, Is.False, "Release dismisses the held explicit-confirm menu.");
          Assert.That(fixture.Source.Ownership.HasModal, Is.False);
        }
      }
      finally
      {
        Object.DestroyImmediate(hostConfig);
        Object.DestroyImmediate(gamepadProfile);
        Object.DestroyImmediate(profile);
        Object.DestroyImmediate(prefab);
        Object.DestroyImmediate(canvas);
      }
    }

    [Test]
    public void HeldConfirmationUsesThePhysicalControlAfterThePromptDeviceChanges()
    {
      using var fixture = new Fixture();
      var canvas = new GameObject("held-prompt-canvas", typeof(RectTransform), typeof(Canvas));
      var prefab = new GameObject("held-prompt-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      var gamepadProfile = ScriptableObject.CreateInstance<MenuDeviceInputProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      var catalog = ScriptableObject.CreateInstance<InputGlyphCatalog>();
      var promptSettings = ScriptableObject.CreateInstance<InputPromptSettings>();
      try
      {
        profile.PresenterPrefab = prefab;
        profile.ContextInputProfile = fixture.Profile;
        profile.Confirmation = MenuConfirmationPolicy.Explicit;
        gamepadProfile.DeviceLayout = "Gamepad";
        gamepadProfile.Confirmation = MenuConfirmationPolicy.ReleaseToConfirm;
        profile.DeviceInputProfiles = new[] { gamepadProfile };
        hostConfig.DefaultProfile = profile;
        catalog.SetEntries(
          new InputGlyphCatalog.Entry { Family = InputGlyphFamily.Generic, ControlPath = "leftShoulder", Symbol = "LB" },
          new InputGlyphCatalog.Entry { Family = InputGlyphFamily.Generic, ControlPath = "rightShoulder", Symbol = "RB" },
          new InputGlyphCatalog.Entry { Family = InputGlyphFamily.KeyboardAndMouse, ControlPath = "h", Symbol = "H" });
        promptSettings.Configure(catalog, InputPromptStyle.Glyph);
        using var prompts = new InputPromptService(promptSettings, fixture.Source);
        using var host = new ContextMenuHostService(hostConfig, actions: fixture.Source, prompts: prompts,
          coordinator: fixture.Coordinator);
        fixture.BeginOpening((owner, gesture, action, control) =>
        {
          var request = new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
            new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero, openingOwner: owner,
            openingGesture: gesture, openingAction: action, openingControl: control);
          host.OpenAsync(request).GetAwaiter().GetResult();
        }, gamepadOpening: true);

        var presentation = ((ContextualHostHoldPresenter)host.Presenter).Presentation;
        Assert.That(presentation.Confirmation, Is.EqualTo(MenuConfirmationPolicy.ReleaseToConfirm));
        Assert.That(presentation.IsActivationHeld, Is.True);
        Assert.That(presentation.ResolveHeldConfirmation(), Is.EqualTo("Release LB to confirm"),
          "The opened left shoulder must win over the earlier right-shoulder binding on the same action.");
        prompts.SetContext(new InputPromptContext(fixture.KeyboardDevice));
        Assert.That(presentation.ResolveHeldConfirmation(), Is.EqualTo("Release LB to confirm"),
          "A new prompt device must not replace the control that still owns release.");
        fixture.AimRightStick(Vector2.zero);
        Assert.That(presentation.IsActivationHeld, Is.False);
        Assert.That(presentation.ResolveHeldConfirmation(), Is.Empty);
      }
      finally
      {
        Object.DestroyImmediate(promptSettings);
        Object.DestroyImmediate(catalog);
        Object.DestroyImmediate(hostConfig);
        Object.DestroyImmediate(gamepadProfile);
        Object.DestroyImmediate(profile);
        Object.DestroyImmediate(prefab);
        Object.DestroyImmediate(canvas);
      }
    }

    [TestCase(false, false, false)]
    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    public void HeldRadialMenuUsesReleaseForRootLeavesAndSubmitForHierarchy(bool nested, bool releaseBeforeEntering,
      bool attemptDisabledSubmit)
    {
      using var fixture = new Fixture();
      fixture.RuntimeSubmit.ApplyBindingOverride(0, "<Gamepad>/rightShoulder");
      var canvas = new GameObject("held-radial-canvas", typeof(RectTransform), typeof(Canvas));
      canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
      ((RectTransform)canvas.transform).sizeDelta = new Vector2(1200, 900);
      var prefab = new GameObject("held-radial-presenter", typeof(RectTransform), typeof(RadialMenuPresenter));
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      var catalog = ScriptableObject.CreateInstance<InputGlyphCatalog>();
      var settings = ScriptableObject.CreateInstance<InputPromptSettings>();
      try
      {
        profile.PresenterPrefab = prefab;
        profile.Anchor = MenuAnchorPolicy.Centered;
        profile.Navigation = MenuNavigationPolicy.Concentric;
        profile.UseRadialPromptLayout = true;
        profile.ContextInputProfile = fixture.Profile;
        profile.Confirmation = MenuConfirmationPolicy.ReleaseRootLeafToConfirm;
        hostConfig.DefaultProfile = profile;
        catalog.SetEntries(
          new InputGlyphCatalog.Entry { Family = InputGlyphFamily.Generic, ControlPath = "leftShoulder", Symbol = "LB" },
          new InputGlyphCatalog.Entry { Family = InputGlyphFamily.Generic, ControlPath = "rightShoulder", Symbol = "RB" });
        settings.Configure(catalog, InputPromptStyle.Glyph);
        using var prompts = new InputPromptService(settings, fixture.Source);
        prompts.SetContext(new InputPromptContext(fixture.Pad));
        using var host = new ContextMenuHostService(hostConfig, actions: fixture.Source, prompts: prompts,
          coordinator: fixture.Coordinator);
        int invocations = 0;
        bool enabled = true;
        var leaf = new MenuAction("leaf", new MenuLabel("Leaf"),
          new MenuCommandBehavior(_ => invocations++, MenuActionOutcome.Keep),
          state: _ => new MenuActionState(true, enabled));
        var branch = new MenuAction("branch", new MenuLabel("Branch"), children: new[] { leaf });
        fixture.BeginOpening((owner, gesture, action, control) =>
          host.OpenAsync(new MenuOpenRequest(new[] { nested ? branch : leaf }, new MenuContext(),
            canvas.GetComponent<Canvas>(), Vector2.zero, openingOwner: owner, openingGesture: gesture,
            openingAction: action, openingControl: control)).GetAwaiter().GetResult(), gamepadOpening: true);

        string ConfirmationHint() => host.Presenter.Root.GetComponentInChildren<MenuCenterWidget>().BindingHint.text;
        fixture.AimRightStick(Vector2.down, holdOpen: true);
        if (!nested)
        {
          Assert.That(ConfirmationHint(), Is.EqualTo("Release LB to confirm"));
          if (attemptDisabledSubmit)
          {
            enabled = false;
            leaf.NotifyChanged();
            fixture.AimRightStick(Vector2.down, holdOpen: true, submit: true);
            Assert.That(invocations, Is.Zero);
            enabled = true;
            leaf.NotifyChanged();
          }
          fixture.AimRightStick(Vector2.down);
          Assert.That(invocations, Is.EqualTo(1));
          Assert.That(ConfirmationHint(), Is.EqualTo("Confirm RB"));
          return;
        }

        Assert.That(ConfirmationHint(), Is.EqualTo("Confirm RB"));
        if (releaseBeforeEntering)
        {
          fixture.AimRightStick(Vector2.down);
          Assert.That(host.IsOpen, Is.True);
          Assert.That(host.Session.Path, Is.Empty);
          Assert.That(invocations, Is.Zero);
        }

        fixture.AimRightStick(Vector2.down, holdOpen: !releaseBeforeEntering, submit: true);
        Assert.That(host.Session.Path.Count, Is.EqualTo(1));
        Assert.That(ConfirmationHint(), Is.EqualTo("Confirm RB"));
        fixture.AimRightStick(Vector2.down);
        Assert.That(host.IsOpen, Is.True);
        Assert.That(invocations, Is.Zero);
        fixture.AimRightStick(Vector2.down, submit: true);
        Assert.That(invocations, Is.EqualTo(1));
      }
      finally
      {
        Object.DestroyImmediate(settings);
        Object.DestroyImmediate(catalog);
        Object.DestroyImmediate(hostConfig);
        Object.DestroyImmediate(profile);
        Object.DestroyImmediate(prefab);
        Object.DestroyImmediate(canvas);
      }
    }

    [Test]
    public void LosingTheRetiredOpeningDeviceDoesNotCancelAReplacementRequest()
    {
      using var fixture = new Fixture();
      var canvas = new GameObject("replacement-context-canvas", typeof(RectTransform), typeof(Canvas));
      var prefab = new GameObject("replacement-context-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      var replacement = ScriptableObject.CreateInstance<MenuProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      var loader = new DeferredLoader();
      try
      {
        profile.PresenterPrefab = prefab;
        profile.ContextInputProfile = fixture.Profile;
        replacement.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
        replacement.ContextInputProfile = fixture.Profile;
        hostConfig.DefaultProfile = profile;
        var actions = new[] { new MenuAction("leaf", new MenuLabel("Leaf")) };
        var root = canvas.GetComponent<Canvas>();
        using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
        fixture.BeginOpening((owner, gesture) =>
          host.OpenAsync(new MenuOpenRequest(actions, new MenuContext(), root, Vector2.zero,
            openingOwner: owner, openingGesture: gesture, openingDevice: fixture.KeyboardDevice)).GetAwaiter().GetResult());
        Assert.That(host.IsOpen, Is.True);
        var next = host.OpenAsync(new MenuOpenRequest(actions, new MenuContext(), root, Vector2.zero,
          profile: replacement)).Preserve();
        fixture.DisableKeyboard();
        loader.Completion.TrySetResult(prefab);
        next.GetAwaiter().GetResult();
        Assert.That(host.IsOpen, Is.True, "A retired owner's cancellation must not close the replacement.");
        Assert.That(fixture.Source.Ownership.HasModal, Is.True);
      }
      finally
      {
        loader.Completion.TrySetResult(prefab);
        Object.DestroyImmediate(hostConfig);
        Object.DestroyImmediate(replacement);
        Object.DestroyImmediate(profile);
        Object.DestroyImmediate(prefab);
        Object.DestroyImmediate(canvas);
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
      string opening = GuidOf("Input/OpeningContext.asset");
      string prompt = GuidOf("Input/Glyphs/MenuPromptSettings.asset");
      string ProfileText(string name) => File.ReadAllText(Path.Combine(root, "Profiles", name + ".asset"));
      var rootInputs = new (string Style, string Input)[]
      {
        ("ListContextMenu", "MenuContext"), ("WheelContextMenu", "WheelContext"),
        ("PieContextMenu", "RadialContext"), ("NestedWheelContextMenu", "RadialContext")
      };
      foreach (var pair in rootInputs)
        Assert.That(ProfileText(pair.Style), Does.Contain("<ContextInputProfile>k__BackingField: {fileID: 11400000, guid: "
          + GuidOf("Input/" + pair.Input + ".asset")), pair.Style);
      foreach (string name in new[] { "ReplacementCards", "ListFallback" })
        Assert.That(ProfileText(name), Does.Contain("<ContextInputProfile>k__BackingField: {fileID: 0}"), name);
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
    public void PendingLeafReleaseUsesLatestAimFromADifferentDeviceThanTheOpener()
    {
      using var fixture = new Fixture();
      var canvas = new GameObject("mixed-input-pending-canvas", typeof(RectTransform), typeof(Canvas));
      var prefab = new GameObject("mixed-input-pending-presenter", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      var loader = new DeferredLoader();
      try
      {
        profile.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
        profile.ContextInputProfile = fixture.Profile;
        profile.Confirmation = MenuConfirmationPolicy.ReleaseToConfirm;
        hostConfig.DefaultProfile = profile;
        using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
        UniTask opening = default;
        var intendedPoint = new Vector2(172, 85);
        fixture.BeginOpening((owner, gesture) =>
        {
          opening = host.OpenAsync(new MenuOpenRequest(new[] { new MenuAction("leaf", new MenuLabel("Leaf")) },
            new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero, openingOwner: owner,
            openingGesture: gesture, openingDevice: fixture.KeyboardDevice)).Preserve();
        });
        fixture.AimRightStick(Vector2.right);
        fixture.MousePosition(intendedPoint);
        fixture.ReleaseKeyboard();
        fixture.MousePosition(new Vector2(300, 200));
        loader.Completion.TrySetResult(prefab);
        opening.GetAwaiter().GetResult();

        var presenter = (ContextualHostHoldPresenter)host.Presenter;
        Assert.That(presenter.LeafEnds, Is.EqualTo(1));
        Assert.That(presenter.PointAtRelease, Is.EqualTo(intendedPoint));
        Assert.That(presenter.DirectionAtRelease, Is.EqualTo(Vector2.zero));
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

    [TestCase(false)]
    [TestCase(true)]
    public void WheelCycleDuringPendingPresenterDropsAimFromTheRetiredWheel(bool directSession)
    {
      using var fixture = new Fixture();
      var canvas = new GameObject("pending-wheel-canvas", typeof(RectTransform), typeof(Canvas));
      var rootPrefab = new GameObject("root-wheel", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var latePrefab = new GameObject("late-wheel-child", typeof(RectTransform), typeof(ContextualHostHoldPresenter));
      var root = ScriptableObject.CreateInstance<MenuProfile>();
      var child = ScriptableObject.CreateInstance<MenuProfile>();
      var hostConfig = ScriptableObject.CreateInstance<MenuHostConfig>();
      var loader = new DeferredLoader();
      try
      {
        root.PresenterPrefab = rootPrefab;
        root.ContextInputProfile = fixture.Profile;
        root.Confirmation = MenuConfirmationPolicy.ReleaseToConfirm;
        child.PresenterReference = new ContextMenuPrefabReference(Guid.NewGuid().ToString("N"));
        hostConfig.DefaultProfile = root;
        var leaf = new MenuAction("leaf", new MenuLabel("Leaf"));
        var branch = new MenuAction("branch", new MenuLabel("Branch"), children: new[] { leaf },
          presentationOverride: child);
        var wheelGroup = new MenuWheelGroup(new[]
        {
          new MenuWheelSet("first", new MenuLabel("First"), new[] { branch }),
          new MenuWheelSet("second", new MenuLabel("Second"), new[] { leaf })
        });
        using var host = new ContextMenuHostService(hostConfig, loader, fixture.Source, coordinator: fixture.Coordinator);
        fixture.BeginOpening((owner, gesture) =>
          host.OpenAsync(new MenuOpenRequest(null, new MenuContext(), canvas.GetComponent<Canvas>(), Vector2.zero,
            openingOwner: owner, openingGesture: gesture, wheelGroup: wheelGroup, openingDevice: fixture.KeyboardDevice))
            .GetAwaiter().GetResult());
        var session = host.Session;
        var initial = (ContextualHostHoldPresenter)host.Presenter;
        Assert.That(initial.Begins, Is.EqualTo(1));
        session.EnterSubmenuAsync(branch.Id).GetAwaiter().GetResult();
        Assert.That(host.Presenter, Is.SameAs(initial));
        Assert.That(initial.gameObject.activeSelf, Is.False, "The visual override must be awaiting its Addressable.");

        if (directSession)
        {
          fixture.MousePosition(new Vector2(170, 85));
          Assert.That(session.CycleWheel(1), Is.True);
        }
        else
        {
          fixture.AimRightStick(Vector2.right);
          fixture.PressWhileHoldingOpen(Key.X);
        }

        Assert.That(host.Session, Is.SameAs(session));
        Assert.That(session.ActiveWheel.Id, Is.EqualTo("second"));
        Assert.That(session.Selected, Is.Null);
        Assert.That(session.Path, Is.Empty);
        Assert.That(fixture.Source.Ownership.HasModal, Is.True);
        fixture.ReleaseKeyboard();
        loader.Completion.TrySetResult(latePrefab);

        var current = (ContextualHostHoldPresenter)host.Presenter;
        Assert.That(current.Root.name, Does.StartWith("root-wheel"));
        Assert.That(current.Begins, Is.EqualTo(1));
        Assert.That(current.LeafEnds, Is.EqualTo(1));
        Assert.That(current.PointAtRelease, Is.EqualTo(Vector2.zero), "The retired wheel's pointer aim must be discarded.");
        Assert.That(current.DirectionAtRelease, Is.EqualTo(Vector2.zero), "The retired wheel's stick aim must be discarded.");
      }
      finally
      {
        loader.Completion.TrySetResult(latePrefab);
        Object.DestroyImmediate(hostConfig);
        Object.DestroyImmediate(child);
        Object.DestroyImmediate(root);
        Object.DestroyImmediate(latePrefab);
        Object.DestroyImmediate(rootPrefab);
        Object.DestroyImmediate(canvas);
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

    private sealed class Target : IMenuInputTarget, IMenuPointerConfirmationTarget, IMenuWheelGroupInputTarget
    {
      public int Confirms, Backs, Cancels, HoldBegins, HoldEnds;
      public int PointerConfirms, PointerHoldEnds, RingSwitches;
      public Vector2 LastPoint, PointAtConfirm;
      public readonly List<int> Pages = new List<int>();
      public readonly List<int> Secondaries = new List<int>();
      public readonly List<int> WheelChanges = new List<int>();
      public readonly List<(Vector2 direction, bool analog)> Navigation = new List<(Vector2, bool)>();
      public void Navigate(Vector2 direction, bool analog) => Navigation.Add((direction, analog));
      public void Point(Vector2 position) => LastPoint = position;
      public void Confirm() => Confirms++;
      public void ConfirmPointer() { PointerConfirms++; PointAtConfirm = LastPoint; }
      public void Back() => Backs++;
      public void Cancel() => Cancels++;
      public void InvokeSecondary(int index) => Secondaries.Add(index);
      public void Page(int direction) => Pages.Add(direction);
      public void SwitchRing() => RingSwitches++;
      public void CycleWheel(int direction) => WheelChanges.Add(direction);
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
      public Gamepad Pad => gamepad;
      public Keyboard KeyboardDevice => keyboard;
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
        authoredOpen.AddBinding("<Gamepad>/rightShoulder");
        authoredOpen.AddBinding("<Gamepad>/leftShoulder");
        var menu = useDedicatedMenuMap ? asset.AddActionMap("Menu") : ui;
        AuthoredSubmit = menu.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
        var pointerSubmit = ui.AddAction("Click", InputActionType.Button, "<Touchscreen>/primaryTouch/press");
        pointerSubmit.AddBinding("<Mouse>/leftButton");
        var back = ui.AddAction("Back", InputActionType.Button, "<Keyboard>/escape");
        AuthoredBack = back;
        var next = ui.AddAction("Next", InputActionType.Button, "<Keyboard>/pageDown");
        var previous = ui.AddAction("Previous", InputActionType.Button, "<Keyboard>/pageUp");
        var auxiliary = ui.AddAction("Auxiliary", InputActionType.Button, "<Keyboard>/q");
        var thirdAuxiliary = ui.AddAction("ThirdAuxiliary", InputActionType.Button, "<Keyboard>/v");
        var previousWheel = ui.AddAction("PreviousWheel", InputActionType.Button, "<Keyboard>/z");
        var nextWheel = ui.AddAction("NextWheel", InputActionType.Button, "<Keyboard>/x");
        var navigate = ui.AddAction("Navigate", InputActionType.Value, expectedControlLayout: "Vector2");
        navigate.AddBinding("<Gamepad>/leftStick");
        navigate.AddBinding("<Gamepad>/rightStick");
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
        bindings.arraySize = 11;
        Bind(bindings, 0, InputStandardRoles.Submit, AuthoredSubmit);
        Bind(bindings, 1, InputStandardRoles.Back, back);
        Bind(bindings, 2, InputStandardRoles.Next, next);
        Bind(bindings, 3, InputStandardRoles.Previous, previous);
        Bind(bindings, 4, InputStandardRoles.Auxiliary, auxiliary);
        Bind(bindings, 5, InputStandardRoles.Navigate, navigate, continuous);
        Bind(bindings, 6, InputStandardRoles.Point, point, continuous);
        Bind(bindings, 7, InputStandardRoles.PointerSubmit, pointerSubmit);
        Bind(bindings, 8, MenuInputRoles.PreviousWheel, previousWheel);
        Bind(bindings, 9, MenuInputRoles.NextWheel, nextWheel);
        Bind(bindings, 10, InputStandardRoles.FurtherAuxiliary1, thirdAuxiliary);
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

      public void PressWhileHoldingOpen(Key key)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H, key));
        InputSystem.Update();
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
        InputSystem.Update();
      }

      public void Navigate(Vector2 stick, bool dpadRight)
      {
        var state = new GamepadState { leftStick = stick };
        if (dpadRight) state = state.WithButton(GamepadButton.DpadRight);
        InputSystem.QueueStateEvent(gamepad, state);
        InputSystem.Update();
      }

      public void AimRightStick(Vector2 stick, bool holdOpen = false, bool submit = false)
      {
        var state = new GamepadState { rightStick = stick };
        if (holdOpen) state = state.WithButton(GamepadButton.LeftShoulder);
        if (submit) state = state.WithButton(GamepadButton.RightShoulder);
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

      public void BeginOpening(Action<IInputContextLease, InputGestureId> open, bool pointer = false, bool gamepadOpening = false)
        => BeginOpening((owner, gesture, _, _) => open(owner, gesture), pointer, gamepadOpening);

      public void BeginOpening(Action<IInputContextLease, InputGestureId, InputAction, InputControl> open,
        bool pointer = false, bool gamepadOpening = false)
      {
        var gesture = new InputGestureId(Guid.NewGuid());
        var action = Source.ResolveRuntimeAction(authoredOpen);
        var command = InputCommand.CreateWithContext(new InputCommandId(Guid.NewGuid()), this,
          new InputCommandState(true, true), (fixture, context, cancellation) =>
          {
            open(fixture.openingLease, gesture, action, context.Control);
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        var claim = new InputContextClaim(InputStandardRoles.OpenContext, action, command, gesture, activation);
        openingLease = coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
          10, false, false, new[] { claim }));
        if (pointer) MouseHold(new Vector2(20, 20), true);
        else if (gamepadOpening)
        {
          InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.LeftShoulder));
          InputSystem.Update();
        }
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
