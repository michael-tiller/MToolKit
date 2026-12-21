using System;
using System.Collections.Generic;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Presentation;
using MToolKit.ContextMenus.Rendering;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using MToolKit.ContextMenus.Input;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using UnityEngine.InputSystem.UI;
using System.Reflection;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenus
{
  public sealed class MenuPresenterTests
  {
    private readonly List<Object> cleanup = new List<Object>();
    private MenuSession session;
    private MenuPresentationContext context;
    private EventSystem previousEventSystem;
    private bool capturedEventSystem;

    [TearDown]
    public void Cleanup()
    {
      for (int i = cleanup.Count - 1; i >= 0; i--)
        if (cleanup[i] != null) Object.DestroyImmediate(cleanup[i]);
      cleanup.Clear();
      context?.Dispose(); context = null;
      session?.Dispose(); session = null;
      if (capturedEventSystem && previousEventSystem != null) EventSystem.current = previousEventSystem;
      capturedEventSystem = false; previousEventSystem = null;
    }

    private T Presenter<T>(IReadOnlyList<MenuAction> actions, out MenuProfile profile, MenuContext openContext = null,
      MenuWheelGroup wheelGroup = null) where T : Component
    {
      var canvasObject = new GameObject("Menu presenter test canvas", typeof(RectTransform), typeof(Canvas));
      cleanup.Add(canvasObject);
      var canvas = canvasObject.GetComponent<Canvas>();
      canvas.renderMode = RenderMode.WorldSpace;
      ((RectTransform)canvas.transform).sizeDelta = new Vector2(1200, 900);
      var root = new GameObject("Presenter", typeof(RectTransform));
      root.transform.SetParent(canvas.transform, false);
      profile = ScriptableObject.CreateInstance<MenuProfile>();
      cleanup.Add(profile);
      session = new MenuSession();
      if (wheelGroup == null) session.Open(actions, openContext ?? new MenuContext());
      else session.OpenGroup(wheelGroup, openContext ?? new MenuContext());
      context = new MenuPresentationContext(canvas, Vector2.zero, labelOverride: label => label.Fallback);
      var component = root.AddComponent<T>();
      ((IContextMenuPresenter)component).Bind(session, profile, context);
      return component;
    }

    private static MenuAction Command(string id, Action callback = null)
      => new MenuAction(id, new MenuLabel(id), new MenuCommandBehavior(_ => callback?.Invoke(), MenuActionOutcome.Keep));

    [TestCase(true)]
    [TestCase(false)]
    public void PresentationWithoutLocalBindingsRequiresInheritedContextualInput(bool inheritsInput)
    {
      var canvasObject = new GameObject("Inherited input canvas", typeof(RectTransform), typeof(Canvas));
      cleanup.Add(canvasObject);
      var canvas = canvasObject.GetComponent<Canvas>();
      canvas.renderMode = RenderMode.WorldSpace;
      ((RectTransform)canvas.transform).sizeDelta = new Vector2(1200, 900);
      var root = new GameObject("Replacement presenter", typeof(RectTransform));
      root.transform.SetParent(canvas.transform, false);
      var presenter = root.AddComponent<ListMenuPresenter>();
      var profile = ScriptableObject.CreateInstance<MenuProfile>();
      cleanup.Add(profile);
      profile.InputBindings = null;
      session = new MenuSession();
      session.Open(new[] { Command("child") }, new MenuContext());
      Func<InputRoleId, InputAction> activeRoles = inheritsInput ? _ => null : null;
      context = new MenuPresentationContext(canvas, Vector2.zero,
        themes: null, prompts: null, labelOverride: label => label.Fallback,
        resolveInput: null, anchorOverride: null, backInputAllowed: null,
        inputOwnership: null, focusInstaller: null, resolveRole: activeRoles);

      if (inheritsInput)
      {
        presenter.Bind(session, profile, context);
        Assert.That(presenter.VisibleWidgetCount, Is.EqualTo(1));
      }
      else
      {
        Assert.That(() => presenter.Bind(session, profile, context), Throws.ArgumentException
          .With.Message.Contains("InputBindings"));
      }
    }

    [Test]
    public void ListDefault_ExpandsInlineAndBackCollapsesWithoutExecutingParent()
    {
      int calls = 0;
      var parent = new MenuAction("parent", new MenuLabel("Parent"), children: new[] { Command("child") },
        primary: new MenuCommandBehavior(_ => calls++));
      var presenter = Presenter<ListMenuPresenter>(new[] { parent, Command("other") }, out _);
      presenter.Confirm();
      Assert.That(session.Rows.Count, Is.EqualTo(3));
      Assert.That(session.Path.Count, Is.Zero);
      Assert.That(presenter.VisibleWidgetCount, Is.EqualTo(3));
      Assert.That(calls, Is.Zero);
      presenter.Back();
      Assert.That(session.Rows.Count, Is.EqualTo(2));
      Assert.That(session.IsOpen, Is.True);
    }

    [Test]
    public void ListKeyboardNavigation_ExecutesOnlySelectedLeaf()
    {
      int first = 0, second = 0;
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first", () => first++), Command("second", () => second++) }, out _);
      presenter.Navigate(Vector2.down, false);
      presenter.Confirm();
      Assert.That(first, Is.Zero);
      Assert.That(second, Is.EqualTo(1));
    }

    [Test]
    public void ListPagination_UsesSessionStateAndBackDoesNotPopFrameworkNavigation()
    {
      var actions = new List<MenuAction>();
      for (int i = 0; i < 20; i++) actions.Add(Command("action" + i));
      var presenter = Presenter<ListMenuPresenter>(actions, out _);
      Assert.That(session.PageCount, Is.GreaterThan(1));
      presenter.Page(1);
      Assert.That(session.PageIndex, Is.EqualTo(1));
      presenter.Back();
      Assert.That(session.IsOpen, Is.False);
    }

    [Test]
    public void ReplacementRadial_TraversesMoreThanTwoHierarchyLevels()
    {
      var third = new MenuAction("third", new MenuLabel("Third"), children: new[] { Command("leaf") });
      var second = new MenuAction("second", new MenuLabel("Second"), children: new[] { third });
      var first = new MenuAction("first", new MenuLabel("First"), children: new[] { second });
      var presenter = Presenter<RadialMenuPresenter>(new[] { first }, out var profile);
      profile.Navigation = MenuNavigationPolicy.Replacement;
      presenter.Confirm(); presenter.Confirm(); presenter.Confirm();
      Assert.That(session.Path.Count, Is.EqualTo(3));
      Assert.That(session.Selected.Id.Value, Is.EqualTo("leaf"));
      presenter.Back(); presenter.Back(); presenter.Back();
      Assert.That(session.Path.Count, Is.Zero);
      Assert.That(session.IsOpen, Is.True);
    }

    [Test]
    public void ConcentricRadial_ShowsParentAndPartialChildGeometry()
    {
      var parent = new MenuAction("parent", new MenuLabel("Parent"), children: new[] { Command("child1"), Command("child2") });
      var presenter = Presenter<RadialMenuPresenter>(new[] { parent }, out var profile);
      profile.Navigation = MenuNavigationPolicy.Concentric;
      presenter.Confirm();
      Assert.That(presenter.InnerGeometry, Is.Not.Null);
      Assert.That(presenter.OuterGeometry, Is.Not.Null);
      Assert.That(presenter.OuterGeometry.Segments.Count, Is.EqualTo(2));
      float sweep = 0;
      foreach (var segment in presenter.OuterGeometry.Segments) sweep += Math.Abs(segment.SweepAngle);
      Assert.That(sweep, Is.LessThan(360));
      Assert.That(session.ParentSelected, Is.SameAs(parent));
    }

    [Test]
    public void RadialDeadZone_PreventsHoldReleaseExecutingPreviousSelection()
    {
      int calls = 0;
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("one", () => calls++) }, out _);
      presenter.BeginHold();
      presenter.Navigate(Vector2.right, true);
      presenter.Navigate(Vector2.zero, true);
      presenter.EndHold();
      Assert.That(calls, Is.Zero);
    }

    [Test]
    public void PieUsesSmallerPagesWhenTheViewportShrinksAndBackStillLeavesTheSubmenu()
    {
      var leaves = new List<MenuAction>();
      for (int i = 0; i < 14; i++) leaves.Add(Command("action-" + i));
      var branch = new MenuAction("branch", new MenuLabel("Branch"), children: leaves);
      var actions = new List<MenuAction> { branch };
      for (int i = 0; i < 13; i++) actions.Add(Command("root-" + i));
      var presenter = Presenter<RadialMenuPresenter>(actions, out var profile);
      profile.DrawSegments = false;
      profile.ShowCenter = false;
      profile.ShowBackControl = false;
      profile.ShowBackControlInSubmenus = true;
      profile.Navigation = MenuNavigationPolicy.Replacement;
      profile.InnerRadius = 200;
      profile.RingWidth = 48;
      profile.WidgetSize = new Vector2(175, 48);
      var canvas = (RectTransform)context.Canvas.transform;

      void Resize(Vector2 size)
      {
        presenter.Unbind();
        canvas.sizeDelta = size;
        presenter.Bind(session, profile, context);
      }

      Resize(new Vector2(1200, 900));
      Assert.That(presenter.FitsViewport, Is.True, presenter.PlacementDiagnostic);
      int widePageSize = session.PageSize;
      Resize(new Vector2(460, 380));
      Assert.That(presenter.FitsViewport, Is.True, presenter.PlacementDiagnostic);
      Assert.That(session.PageSize, Is.LessThan(widePageSize));
      Assert.That(session.PageSize, Is.GreaterThan(1));
      Assert.That(presenter.Root.Find("Menu navigation/Next").gameObject.activeSelf, Is.True);

      Assert.That(session.Select(branch.Id), Is.True);
      presenter.Confirm();
      Assert.That(session.Path.Count, Is.EqualTo(1));
      presenter.Page(1);
      Assert.That(session.PageIndex, Is.EqualTo(1));
      Assert.That(session.Path.Count, Is.EqualTo(1), "Paging must stay inside the same submenu.");
      Assert.That(presenter.Root.Find("Menu navigation/Previous").gameObject.activeSelf, Is.True);
      presenter.Back();
      Assert.That(session.IsOpen, Is.True);
      Assert.That(session.Path, Is.Empty, "Hierarchy Back leaves the submenu even on a later page.");
      Assert.That(session.PageIndex, Is.Zero);
    }

    [Test]
    public void WheelSwitchControls_UseOuterPositionsAndClearTheHeldAim()
    {
      int calls = 0;
      var sets = new MenuWheelGroup(new[]
      {
        new MenuWheelSet("equipment", new MenuLabel("Equipment"), new[] { Command("equip", () => calls++) }),
        new MenuWheelSet("supplies", new MenuLabel("Supplies"), new[] { Command("supply", () => calls++) })
      });
      var presenter = Presenter<RadialMenuPresenter>(Array.Empty<MenuAction>(), out _, wheelGroup: sets);
      presenter.BeginHold();
      presenter.Navigate(Vector2.up, true);
      Assert.That(session.Selected.Id.Value, Is.EqualTo("equip"));

      var previous = (RectTransform)presenter.Root.Find("Menu navigation/Previous wheel");
      var next = (RectTransform)presenter.Root.Find("Menu navigation/Next wheel");
      Assert.That(previous, Is.Not.Null);
      Assert.That(next, Is.Not.Null);
      Assert.That(previous.GetComponent<MenuActionWidget>().Label.text, Is.EqualTo("Previous"));
      Assert.That(next.GetComponent<MenuActionWidget>().Label.text, Is.EqualTo("Next"));
      float radius = presenter.InnerGeometry.Segments[0].OuterRadius;
      Assert.That(previous.anchoredPosition.x, Is.LessThan(0));
      Assert.That(next.anchoredPosition.x, Is.GreaterThan(0));
      Assert.That(Vector2.Angle(previous.anchoredPosition, Vector2.up), Is.EqualTo(60).Within(.1f));
      Assert.That(Vector2.Angle(next.anchoredPosition, Vector2.up), Is.EqualTo(60).Within(.1f));
      Assert.That(previous.anchoredPosition.magnitude, Is.GreaterThan(radius));
      Assert.That(next.anchoredPosition.magnitude, Is.GreaterThan(radius));

      next.GetComponent<Button>().onClick.Invoke();
      Assert.That(presenter.Root.Find("Wheel title").GetComponent<TMP_Text>().text, Is.EqualTo("Supplies"));
      Assert.That(session.Selected, Is.Null);
      Assert.That(session.IsOpen, Is.True);
      presenter.EndLeafHold(false);
      Assert.That(calls, Is.Zero);
      Assert.That(session.IsOpen, Is.False);
    }

    [Test]
    public void SingleWheelDoesNotShowCycleControlsAndReleasingOnABranchDoesNotEnterIt()
    {
      int calls = 0;
      var branch = new MenuAction("branch", new MenuLabel("Branch"), children: new[] { Command("child") },
        primary: new MenuCommandBehavior(_ => calls++));
      var sets = new MenuWheelGroup(new[] { new MenuWheelSet("equipment", new MenuLabel("Equipment"), new[] { branch }) });
      var presenter = Presenter<RadialMenuPresenter>(Array.Empty<MenuAction>(), out _, wheelGroup: sets);
      Assert.That(presenter.Root.Find("Menu navigation/Previous wheel"), Is.Null);
      Assert.That(presenter.Root.Find("Menu navigation/Next wheel"), Is.Null);
      presenter.BeginHold();
      // Pointing down stays inside the sole full-circle sector, away from its seam.
      presenter.Navigate(Vector2.down, true);
      Assert.That(session.Selected, Is.SameAs(branch));
      presenter.EndLeafHold(false);
      Assert.That(calls, Is.Zero);
      Assert.That(session.Path, Is.Empty);
      Assert.That(session.IsOpen, Is.False);
    }

    [Test]
    public void ListFallbackKeepsWheelSwitchControlsReachable()
    {
      var sets = new MenuWheelGroup(new[]
      {
        new MenuWheelSet("equipment", new MenuLabel("Equipment"), new[] { Command("equip") }),
        new MenuWheelSet("supplies", new MenuLabel("Supplies"), new[] { Command("supply") })
      });
      var presenter = Presenter<ListMenuPresenter>(Array.Empty<MenuAction>(), out _, wheelGroup: sets);
      var next = presenter.Root.Find("Menu navigation/Next wheel");
      Assert.That(next, Is.Not.Null);
      Assert.That(next.gameObject.activeInHierarchy, Is.True);
      next.GetComponent<Button>().onClick.Invoke();
      Assert.That(session.ActiveWheel.Id, Is.EqualTo("supplies"));
      Assert.That(session.IsOpen, Is.True);
    }

    [Test]
    public void RadialPromptLayoutKeepsWedgeGlyphsAndCornerActionsOutsideTheCenter()
    {
      int inspectCalls = 0;
      var owner = new MenuAction("owner", new MenuLabel("Owner"),
        new MenuCommandBehavior(_ => { }, MenuActionOutcome.Keep),
        secondaryActions: new[] { Command("Next variant"), Command("Inspect", () => inspectCalls++),
          Command("Previous variant") });
      var presenter = Presenter<RadialMenuPresenter>(new[] { owner }, out var profile);
      profile.UseRadialPromptLayout = true;
      profile.RadialLeftAuxiliaryIndex = 2;
      profile.RadialRightAuxiliaryIndex = 0;
      profile.RingWidth = 144;
      using var auxiliary = new InputAction("Auxiliary", InputActionType.Button, "<Keyboard>/q");
      var canvas = presenter.GetComponentInParent<Canvas>();
      presenter.Unbind();
      context.Dispose();
      context = new MenuPresentationContext(canvas, Vector2.zero, null, new RecordingPromptService(),
        label => label.Fallback, null, null, null, null, null, _ => auxiliary);
      presenter.Bind(session, profile, context);
      presenter.Navigate(Vector2.down, true);
      var left = presenter.Root.Find("Left wedge hint").GetComponent<TMP_Text>();
      var right = presenter.Root.Find("Right wedge hint").GetComponent<TMP_Text>();
      Assert.That(left.text, Is.EqualTo("Runtime hint"));
      Assert.That(right.text, Is.EqualTo("Runtime hint"));
      Assert.That(presenter.Root.Find("Left wedge action"), Is.Null);
      Assert.That(presenter.Root.Find("Right wedge action"), Is.Null);
      Assert.That(presenter.GetComponentInChildren<MenuCenterWidget>().BindingHint.text,
        Does.Contain("Confirm").And.Contain("Runtime hint"));
      Assert.That(left.raycastTarget || right.raycastTarget, Is.False);
      Assert.That(left.rectTransform.anchoredPosition.x, Is.LessThan(right.rectTransform.anchoredPosition.x));
      Assert.That(left.rectTransform.anchoredPosition.y, Is.EqualTo(right.rectTransform.anchoredPosition.y).Within(.01f));
      var corner = canvas.transform.Find("Radial additional actions");
      Assert.That(corner, Is.Not.Null, "Additional actions belong to the viewport rather than wheel bounds.");
      var row = corner.GetComponentInChildren<MenuActionWidget>();
      Assert.That(row.Label.text, Is.EqualTo("Inspect"));
      Assert.That(row.BindingHint.text, Is.EqualTo("Runtime hint"));
      row.Button.onClick.Invoke();
      Assert.That(inspectCalls, Is.EqualTo(1));
      Assert.That(session.Selected, Is.SameAs(owner));
      session.ClearSelection();
      Assert.That(left.gameObject.activeSelf || right.gameObject.activeSelf, Is.False);
      Assert.That(corner.gameObject.activeSelf, Is.False);

      profile.RingWidth = profile.MinimumTargetSize;
      presenter.Navigate(Vector2.down, true);
      Assert.That(left.gameObject.activeSelf || right.gameObject.activeSelf, Is.False);
      CollectionAssert.AreEquivalent(new[] { "Next variant", "Inspect", "Previous variant" },
        Array.ConvertAll(corner.GetComponentsInChildren<MenuActionWidget>(), widget => widget.Label.text));
    }

    [Test]
    public void SelectionChanges_ReuseCachedRadialGeometry()
    {
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("one"), Command("two") }, out _);
      var geometry = presenter.InnerGeometry;
      presenter.Navigate(Vector2.right, true);
      presenter.Navigate(Vector2.left, true);
      Assert.That(presenter.InnerGeometry, Is.SameAs(geometry));
    }

    [Test]
    public void RadialWholeVisibleWedge_IsARaycastTargetBeyondItsContentWidget()
    {
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("one"), Command("two") }, out _);
      var wedges = presenter.GetComponentsInChildren<NativeRadialGraphic>();
      Assert.That(wedges.Length, Is.EqualTo(2));
      Assert.That(wedges[0].raycastTarget, Is.True);
      Assert.That(wedges[0].GetComponent<MenuSectorPointer>(), Is.Not.Null);
    }

    [Test]
    public void HoldWithoutDirectionalSelection_CancelsRatherThanInvokingDefaultLeaf()
    {
      int calls = 0;
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("one", () => calls++) }, out _);
      presenter.BeginHold();
      presenter.EndHold();
      Assert.That(calls, Is.Zero);
      Assert.That(session.IsOpen, Is.False);
    }

    [UnityTest]
    public IEnumerator WorkerCancellation_DoesNotTouchUnityOrUnbindANewerSession()
    {
      using var cancellation = new CancellationTokenSource();
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("old") }, out var profile,
        new MenuContext(cancellationToken: cancellation.Token));
      Assert.DoesNotThrow(() => Task.Run(() => cancellation.Cancel()).GetAwaiter().GetResult(),
        "External cancellation must not access Unity objects on its worker thread.");
      using var replacement = new MenuSession();
      replacement.Open(new[] { Command("replacement") }, new MenuContext());
      presenter.gameObject.SetActive(true);
      presenter.Bind(replacement, profile, context);
      yield return null;
      yield return null;
      Assert.That(replacement.IsOpen, Is.True);
      Assert.That(presenter.VisibleWidgetCount, Is.EqualTo(1));
    }

    [Test]
    public void CustomItemAndCenter_AreBoundThroughContracts()
    {
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("one") }, out var profile);
      var customItem = new GameObject("Custom menu item", typeof(RectTransform));
      cleanup.Add(customItem);
      customItem.AddComponent<RecordingMenuWidget>();
      profile.ItemPrefab = customItem;
      presenter.Unbind();
      presenter.Bind(session, profile, context);
      var widgets = presenter.GetComponentsInChildren<RecordingMenuWidget>(true);
      Assert.That(widgets.Length, Is.GreaterThanOrEqualTo(1));
      Assert.That(widgets[0].State.Action.Id.Value, Is.EqualTo("one"));
      Assert.That(widgets[0].GetComponent<MenuActionWidget>(), Is.Null);
    }

    [Test]
    public void PresenterHint_UsesOwnedRuntimeBindingIdentity()
    {
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("one") }, out var profile);
      var authoredAsset = ScriptableObject.CreateInstance<InputActionAsset>();
      cleanup.Add(authoredAsset);
      var authoredMap = new InputActionMap("Menu");
      authoredAsset.AddActionMap(authoredMap);
      var authored = authoredMap.AddAction("authored submit", InputActionType.Button, "<Keyboard>/enter");
      using var runtime = authored.Clone();
      runtime.ApplyBindingOverride(0, "<Keyboard>/space");
      var reference = InputActionReference.Create(authored);
      cleanup.Add(reference);
      profile.InputBindings.Configure(submit: reference);
      var prompts = new RecordingPromptService();
      var canvas = presenter.GetComponentInParent<Canvas>();
      presenter.Unbind();
      context.Dispose();
      context = new MenuPresentationContext(canvas, Vector2.zero, prompts: prompts,
        resolveInput: action => ReferenceEquals(action, authored) ? runtime : action);
      presenter.Bind(session, profile, context);
      Assert.That(prompts.LastAction, Is.SameAs(runtime));
      Assert.That(prompts.LastAction.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/space"));
      var center = presenter.GetComponentInChildren<MenuCenterWidget>();
      Assert.That(center, Is.Not.Null);
      Assert.That(center.BindingHint.text, Is.EqualTo("Runtime hint"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SemanticPointerClickOnOverlappingSecondaryExecutesOnlyAuxiliary(bool primaryEnabled)
    {
      int primary = 0, auxiliary = 0;
      var events = CreateEventSystem();
      var owner = new MenuAction("owner", new MenuLabel("Owner"),
        new MenuCommandBehavior(_ => primary++, MenuActionOutcome.Keep),
        secondaryActions: new[] { Command("auxiliary", () => auxiliary++) },
        state: _ => new MenuActionState(true, primaryEnabled));
      var presenter = Presenter<RadialMenuPresenter>(new[] { owner }, out var profile);
      var control = ConfigureOverlappingCenter(presenter, profile);
      using var input = new PointerInputScope();
      profile.InputBindings.Configure(point: input.Reference(input.Point), click: input.Reference(input.Click), routePointerClick: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      control = presenter.GetComponentInChildren<AuxiliaryCenterWidget>().Control;
      ConfigureKnownControlRaycast(presenter.GetComponentInParent<Canvas>(), control.gameObject);
      Canvas.ForceUpdateCanvases();
      var screen = RectTransformUtility.WorldToScreenPoint(presenter.GetComponentInParent<Canvas>().worldCamera, control.transform.position);
      var local = (Vector2)presenter.Root.InverseTransformPoint(control.transform.position);
      Assert.That(presenter.InnerGeometry.HitTest(local), Is.EqualTo(0), "The auxiliary intentionally overlaps the visible primary wedge.");
      var hits = new List<RaycastResult>();
      events.RaycastAll(new PointerEventData(events) { position = screen }, hits);
      TestContext.Out.WriteLine("EditMode auxiliary Graphic depth=" + control.GetComponent<Image>().depth +
        ", cull=" + control.GetComponent<Image>().canvasRenderer.cull + "; rendered overlap proof belongs to the PlayMode gallery.");
      Assert.That(hits.Count, Is.GreaterThan(0), "The ownership unit fixture must publish its known control hit.");
      TestContext.Out.WriteLine("Ownership unit UI endpoint: " + string.Join(", ", hits.ConvertAll(hit => hit.gameObject.name)));
      Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject), Is.SameAs(control.gameObject),
        "The known overlapping auxiliary must own the routed UI endpoint.");
      using var router = new MenuInputRouter(presenter, profile.InputBindings);
      input.Send(screen, false);
      input.Send(screen, true); // Router Point/Confirm runs during the Input System callback, before uGUI processes release.
      input.Send(screen, false);
      ExecuteEvents.Execute(control.gameObject, new PointerEventData(events) { position = screen, button = PointerEventData.InputButton.Left },
        ExecuteEvents.pointerClickHandler);
      Assert.That(primary, Is.Zero, "A click owned by the center must never execute the wedge behind it.");
      Assert.That(auxiliary, Is.EqualTo(1));
    }

    [Test]
    public void SemanticFocusedSecondarySubmitHasOneOwner()
    {
      int primary = 0, auxiliary = 0;
      var events = CreateEventSystem();
      var owner = new MenuAction("owner", new MenuLabel("Owner"), new MenuCommandBehavior(_ => primary++, MenuActionOutcome.Keep),
        secondaryActions: new[] { Command("auxiliary", () => auxiliary++) });
      var presenter = Presenter<RadialMenuPresenter>(new[] { owner }, out var profile);
      var control = ConfigureOverlappingCenter(presenter, profile);
      events.SetSelectedGameObject(control.gameObject);
      presenter.Confirm();
      // InputSystemUIInputModule.ProcessNavigation returns before Submit/Cancel when this flag is false.
      if (events.sendNavigationEvents) ExecuteEvents.Execute(control.gameObject, new BaseEventData(events), ExecuteEvents.submitHandler);
      Assert.That(primary, Is.Zero);
      Assert.That(auxiliary, Is.EqualTo(1));
    }

    [Test]
    public void RoutedOutsideClickHasOneSemanticOwnerAndKeepsTheBackdropRaycastable()
    {
      int commands = 0;
      CreateEventSystem();
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("leaf", () => commands++) }, out var profile);
      ConfigureOverlappingCenter(presenter, profile);
      profile.DrawSegments = false; profile.ShowCenter = false;
      using var input = new PointerInputScope();
      profile.InputBindings.Configure(point: input.Reference(input.Point), click: input.Reference(input.Click), routePointerClick: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      var backdrop = FindOutsideButton(presenter);
      Assert.That(backdrop, Is.Not.Null);
      Assert.That(backdrop.enabled, Is.False, "Native release must not dismiss a submenu opened by the semantic press.");
      Assert.That(backdrop.GetComponent<Image>().raycastTarget, Is.True, "The same owned backdrop remains the outside hit surface.");
      var canvas = presenter.GetComponentInParent<Canvas>();
      ConfigureKnownControlRaycast(canvas, backdrop.gameObject);
      Canvas.ForceUpdateCanvases();
      var canvasRect = (RectTransform)canvas.transform;
      Vector2 screen = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,
        canvasRect.TransformPoint(new Vector2(canvasRect.rect.xMin + 8, canvasRect.rect.yMin + 8)));
      using var router = new MenuInputRouter(presenter, profile.InputBindings);
      input.Send(screen, false);
      Assert.That(session.IsOpen, Is.True, "Hover alone cannot dismiss a menu.");
      input.Send(screen, true); input.Send(screen, false);
      Assert.That(session.IsOpen, Is.False, "A new routed outside click still dismisses through its shared semantic path.");
      Assert.That(commands, Is.Zero);
    }

    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    public void UnavailablePointerRoutingRetainsNativeOutsideDismissal(bool route, bool hasPoint, bool hasClick)
    {
      int commands = 0;
      var events = CreateEventSystem();
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("leaf", () => commands++) }, out var profile);
      ConfigureOverlappingCenter(presenter, profile);
      profile.DrawSegments = false; profile.ShowCenter = false;
      using var input = new PointerInputScope();
      profile.InputBindings.Configure(point: hasPoint ? input.Reference(input.Point) : null,
        click: hasClick ? input.Reference(input.Click) : null, routePointerClick: route);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      var backdrop = FindOutsideButton(presenter);
      Assert.That(backdrop, Is.Not.Null);
      Assert.That(backdrop.enabled, Is.True, "Native dismissal remains available when semantic Point/Click routing is incomplete or disabled.");
      var canvas = presenter.GetComponentInParent<Canvas>();
      ConfigureKnownControlRaycast(canvas, backdrop.gameObject);
      Canvas.ForceUpdateCanvases();
      var canvasRect = (RectTransform)canvas.transform;
      Vector2 screen = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,
        canvasRect.TransformPoint(new Vector2(canvasRect.rect.xMin + 8, canvasRect.rect.yMin + 8)));
      presenter.Point(screen); presenter.ConfirmPointer();
      Assert.That(session.IsOpen, Is.True, "Incomplete routing must not claim semantic outside-click ownership.");
      ExecuteEvents.Execute(backdrop.gameObject, new PointerEventData(events) { position = screen, button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
      Assert.That(session.IsOpen, Is.False, "The actual native Button retains its existing outside-click callback.");
      Assert.That(commands, Is.Zero);
    }

    private static Button FindOutsideButton(MenuPresenterBase presenter)
    {
      foreach (Transform child in presenter.Root.parent)
        if (child.name == "Menu outside click") return child.GetComponent<Button>();
      return null;
    }

    [Test]
    public void RoutedPieButtonReportsInteractivityWithoutOwningNativeActivation()
    {
      int calls = 0, external = 0;
      var events = CreateEventSystem();
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("floor", () => calls++) }, out var profile);
      ConfigureOverlappingCenter(presenter, profile);
      profile.DrawSegments = false; profile.ShowCenter = false;
      using var input = new PointerInputScope();
      profile.InputBindings.Configure(point: input.Reference(input.Point), click: input.Reference(input.Click), routePointerClick: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      MenuActionWidget widget = null;
      foreach (var item in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (item.Label != null && item.Label.text == "floor") { widget = item; break; }
      Assert.That(widget, Is.Not.Null);
      var state = RoutedWidgetState(widget);
      Assert.That(state.Availability.Visible && state.Availability.Enabled && state.Action.Behavior.IsInteractive, Is.True);
      Assert.That(state.Activate, Is.Null, "Semantic routing retains the sole gameplay activation callback.");
      Assert.That(widget.Button.enabled, Is.False, "Native pointer dispatch remains disabled for this routed item.");
      Assert.That(widget.Button.IsInteractable(), Is.True, "An available routed action must not advertise a disabled cursor or Selectable state.");
      widget.Button.onClick.AddListener(() => external++);
      widget.Button.onClick.Invoke();
      Assert.That(external, Is.EqualTo(1), "Existing prefab callbacks remain independent of menu routing.");
      Assert.That(calls, Is.Zero, "Invoking a native Button event must not execute the semantic gameplay command.");
      ConfigureKnownControlRaycast(presenter.GetComponentInParent<Canvas>(), widget.gameObject);
      Canvas.ForceUpdateCanvases();
      var rect = (RectTransform)widget.transform;
      var screen = RectTransformUtility.WorldToScreenPoint(presenter.GetComponentInParent<Canvas>().worldCamera, rect.TransformPoint(rect.rect.center));
      using var router = new MenuInputRouter(presenter, profile.InputBindings);
      input.Send(screen, false); input.Send(screen, true); input.Send(screen, false);
      ExecuteEvents.Execute(widget.gameObject, new PointerEventData(events) { position = screen, button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
      Assert.That(calls, Is.EqualTo(1), "The routed press/release plus native event dispatch executes the gameplay command exactly once.");
      Assert.That(external, Is.EqualTo(1), "A disabled native Button receives no duplicate pointer click.");
      Assert.That(session.IsOpen, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RoutedPieDisabledAndHeaderButtonsRemainNonInteractable(bool header)
    {
      int calls = 0;
      var target = new MenuAction("target", new MenuLabel("target"),
        header ? (IMenuActionBehavior)new MenuHeaderBehavior() : new MenuCommandBehavior(_ => calls++, MenuActionOutcome.Keep),
        state: _ => new MenuActionState(true, header));
      var presenter = Presenter<RadialMenuPresenter>(new[] { target }, out var profile);
      profile.DrawSegments = false; profile.ShowCenter = false;
      profile.InputBindings.Configure(routePointerClick: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      MenuActionWidget widget = null;
      foreach (var item in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (item.Label != null && item.Label.text == "target") { widget = item; break; }
      Assert.That(widget, Is.Not.Null);
      Assert.That(widget.Button.enabled, Is.False);
      Assert.That(widget.Button.IsInteractable(), Is.False, "Disabled commands and noninteractive headers retain disabled feedback.");
      Assert.That(RoutedWidgetState(widget).Activate, Is.Null);
      widget.Button.onClick.Invoke();
      Assert.That(calls, Is.Zero);
    }

    [Test]
    public void NativeFooterButtonWithoutAnActionDescriptorRemainsInteractable()
    {
      var root = new GameObject("Native footer control", typeof(RectTransform), typeof(Image), typeof(Button)); cleanup.Add(root);
      var widget = root.AddComponent<MenuActionWidget>(); widget.UseSkin = false; widget.Button = root.GetComponent<Button>();
      int calls = 0;
      widget.Bind(new MenuWidgetState(null, MenuActionState.Available, activate: () => calls++));
      Assert.That(widget.Button.enabled, Is.True);
      Assert.That(widget.Button.IsInteractable(), Is.True);
      widget.Button.onClick.Invoke();
      Assert.That(calls, Is.EqualTo(1));
    }

    private static MenuWidgetState RoutedWidgetState(MenuActionWidget widget)
      => (MenuWidgetState)typeof(MenuActionWidget).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(widget);

    [Test]
    public void ButtonOnlyRadialAcceptsVisibleItemCornerOutsideTheAnnulus()
    {
      int first = 0, second = 0;
      var events = CreateEventSystem();
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("first", () => first++), Command("second", () => second++) }, out var profile);
      ConfigureOverlappingCenter(presenter, profile);
      profile.DrawSegments = false;
      profile.ShowCenter = false;
      using var input = new PointerInputScope();
      profile.InputBindings.Configure(point: input.Reference(input.Point), click: input.Reference(input.Click), routePointerClick: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      MenuActionWidget secondWidget = null;
      foreach (var widget in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (widget.Label != null && widget.Label.text == "second") { secondWidget = widget; break; }
      Assert.That(secondWidget, Is.Not.Null);
      ConfigureKnownControlRaycast(presenter.GetComponentInParent<Canvas>(), secondWidget.gameObject);
      Canvas.ForceUpdateCanvases();
      var rect = (RectTransform)secondWidget.transform;
      var world = rect.TransformPoint(new Vector3(rect.rect.xMin + 1, rect.rect.yMax - 1));
      var screen = RectTransformUtility.WorldToScreenPoint(presenter.GetComponentInParent<Canvas>().worldCamera, world);
      Assert.That(presenter.InnerGeometry.HitTest((Vector2)presenter.Root.InverseTransformPoint(world)), Is.EqualTo(-1),
        "The visible button corner intentionally lies outside annular selection.");
      Assert.That(presenter.Root.rect.Contains((Vector2)presenter.Root.InverseTransformPoint(world)), Is.True,
        "The unchanged menu bounds must contain the whole button target without reducing its dimensions.");
      var hits = new List<RaycastResult>(); events.RaycastAll(new PointerEventData(events) { position = screen }, hits);
      Assert.That(hits.Count, Is.GreaterThan(0));
      Assert.That(hits[0].gameObject.transform.IsChildOf(secondWidget.transform), Is.True,
        "The actual visible item must own the corner hit before routing input.");
      using var router = new MenuInputRouter(presenter, profile.InputBindings);
      input.Send(screen, false); input.Send(screen, true); input.Send(screen, false);
      ExecuteEvents.Execute(secondWidget.gameObject, new PointerEventData(events) { position = screen, button = PointerEventData.InputButton.Left },
        ExecuteEvents.pointerClickHandler);
      Assert.That(session.IsOpen, Is.True, "An item corner must not fall through to outside dismissal.");
      Assert.That(first, Is.Zero);
      Assert.That(second, Is.EqualTo(1));
      Assert.That(session.Selected.Id.Value, Is.EqualTo("second"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NativeCancelIsConsumedOnlyByTheProfileOwningNativeNavigation(bool native)
    {
      var events = CreateEventSystem();
      var parent = new MenuAction("parent", new MenuLabel("Parent"), children: new[] { Command("child") });
      var presenter = Presenter<ListMenuPresenter>(new[] { parent }, out var profile);
      profile.InputBindings.Configure(useNativeUguiNavigation: native);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      session.EnterSubmenuAsync(parent.Id).GetAwaiter().GetResult();
      var data = new BaseEventData(events);
      presenter.OnCancel(data);
      Assert.That(session.Path.Count, Is.EqualTo(native ? 0 : 1));
      Assert.That(data.used, Is.EqualTo(native));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NavigationOwnershipRestoresTheOriginalFlagAcrossOverlappingHosts(bool original)
    {
      var events = CreateEventSystem();
      events.sendNavigationEvents = original;
      var first = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      Assert.That(events.sendNavigationEvents, Is.False);
      var secondRoot = new GameObject("Native second host", typeof(RectTransform));
      secondRoot.transform.SetParent(first.Root.parent, false);
      var second = secondRoot.AddComponent<ListMenuPresenter>();
      var secondProfile = ScriptableObject.CreateInstance<MenuProfile>(); cleanup.Add(secondProfile);
      secondProfile.InputBindings.Configure(useNativeUguiNavigation: true);
      using var secondSession = new MenuSession();
      secondSession.Open(new[] { Command("second") }, new MenuContext());
      second.Bind(secondSession, secondProfile, context);
      Assert.That(events.sendNavigationEvents, Is.True);
      first.Unbind();
      Assert.That(events.sendNavigationEvents, Is.True, "Closing an older host must retain the active host's ownership.");
      second.Unbind();
      Assert.That(events.sendNavigationEvents, Is.EqualTo(original));
    }

    [Test]
    public void ClosingSemanticPresenterDoesNotReleaseIndependentNativeNavigationOwner()
    {
      var events = CreateEventSystem();
      events.sendNavigationEvents = true;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      using var boundary = new NativeUiInputBoundary(events, module, source);
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      Assert.That(events.sendNavigationEvents, Is.False);
      using var capture = boundary.AcquireNavigationOwnership();
      presenter.Unbind();
      Assert.That(events.sendNavigationEvents, Is.False,
        "Closing the menu must not release another owner's native input fence.");
    }

    [Test]
    public void ContextualNavigationAuthorityIsDerivedFromRolesRatherThanLegacyFlags()
    {
      var events = CreateEventSystem(); events.sendNavigationEvents = true;
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out var profile);
      presenter.Unbind();
      profile.InputBindings.Configure(useNativeUguiNavigation: true);
      context.Dispose();
      var canvas = presenter.Root.GetComponentInParent<Canvas>();
      using var back = new InputAction("Context Back", InputActionType.Button, "<Keyboard>/escape");
      context = new MenuPresentationContext(canvas, Vector2.zero, null, null, null, null, null, null, null, null,
        role => role.Equals(InputStandardRoles.Back) ? back : null);
      presenter.Bind(session, profile, context);
      Assert.That(events.sendNavigationEvents, Is.False,
        "A contextual Back owner must fence native navigation even when the old serialized flag says otherwise.");
      presenter.Unbind();
      context.Dispose();
      profile.InputBindings.Configure(useNativeUguiNavigation: false);
      context = new MenuPresentationContext(canvas, Vector2.zero, null, null, null, null, null, null, null, null,
        role => null);
      presenter.Bind(session, profile, context);
      Assert.That(events.sendNavigationEvents, Is.True,
        "A contextual profile with no semantic navigation or pointer roles can leave native navigation in ownership.");
    }

    [Test]
    public void ContextualProfileValidationIgnoresConflictingRetiredLegacyFlags()
    {
      var profile = ScriptableObject.CreateInstance<MenuProfile>(); cleanup.Add(profile);
      var inputProfile = ScriptableObject.CreateInstance<InputContextProfile>(); cleanup.Add(inputProfile);
      profile.ContextInputProfile = inputProfile;
      profile.InputBindings.Configure(useNativeUguiNavigation: true, routePointerClick: true);
      Assert.That(profile.Validate(out var diagnostic, false), Is.True,
        "Contextual input roles, not retired legacy flags, determine authority: " + diagnostic);
    }

    [Test]
    public void ContextualProfileValidatesWithoutLegacyBindingsButLegacyProfileStillRequiresThem()
    {
      var profile = ScriptableObject.CreateInstance<MenuProfile>(); cleanup.Add(profile);
      var inputProfile = ScriptableObject.CreateInstance<InputContextProfile>(); cleanup.Add(inputProfile);
      profile.InputBindings = null;
      profile.ContextInputProfile = inputProfile;
      Assert.That(profile.Validate(out var contextualDiagnostic, false), Is.True, contextualDiagnostic);
      profile.ContextInputProfile = null;
      Assert.That(profile.Validate(out _, false), Is.False, "A legacy profile still needs its bindings.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ContextualPresentersBindAndSelectWithoutLegacyBindings(bool radial)
    {
      CreateEventSystem();
      var auxiliary = Command("auxiliary");
      var action = new MenuAction("owner", new MenuLabel("Owner"),
        new MenuCommandBehavior(_ => { }, MenuActionOutcome.Keep), secondaryActions: new[] { auxiliary });
      MenuProfile profile;
      MenuPresenterBase presenter = radial
        ? Presenter<RadialMenuPresenter>(new[] { action }, out profile)
        : Presenter<ListMenuPresenter>(new[] { action }, out profile);
      presenter.Unbind();
      profile.InputBindings = null;
      var inputProfile = ScriptableObject.CreateInstance<InputContextProfile>(); cleanup.Add(inputProfile);
      profile.ContextInputProfile = inputProfile;
      context.Dispose();
      var canvas = presenter.Root.GetComponentInParent<Canvas>();
      using var actionInput = new InputAction("context input", InputActionType.Button, "<Keyboard>/enter");
      context = new MenuPresentationContext(canvas, Vector2.zero, null, null, null, null, null, null, null, null,
        role => actionInput);
      Assert.DoesNotThrow(() => presenter.Bind(session, profile, context));
      Assert.DoesNotThrow(() => session.Select(action.Id));
      Assert.That(session.Selected, Is.SameAs(action));
    }

    [Test]
    public void NativePresenterDoesNotOverrideExistingNativeNavigationOwner()
    {
      var events = CreateEventSystem();
      events.sendNavigationEvents = true;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      using var boundary = new NativeUiInputBoundary(events, module, source);
      using var capture = boundary.AcquireNavigationOwnership();
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out var profile);
      profile.InputBindings.Configure(useNativeUguiNavigation: true);
      presenter.Unbind(); presenter.Bind(session, profile, context);
      Assert.That(events.sendNavigationEvents, Is.False,
        "A native menu may not enable navigation while capture owns the endpoint.");
      presenter.Unbind();
    }

    [Test]
    public void ClosingSemanticPresenterPreservesBoundaryDesiredNavigationState()
    {
      var events = CreateEventSystem();
      events.sendNavigationEvents = true;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      using var boundary = new NativeUiInputBoundary(events, module, source);
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      boundary.SetDesiredNavigationEnabled(false);
      presenter.Unbind();
      Assert.That(events.sendNavigationEvents, Is.False,
        "A newer desired state must not be overwritten by the menu's saved flag.");
    }

    [Test]
    public void BoundaryCreatedAfterStandaloneMenuDoesNotLoseCaptureOnMenuClose()
    {
      var events = CreateEventSystem();
      events.sendNavigationEvents = true;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      Assert.That(events.sendNavigationEvents, Is.False);
      using var boundary = new NativeUiInputBoundary(events, module, source);
      using var capture = boundary.AcquireNavigationOwnership();
      presenter.Unbind();
      Assert.That(events.sendNavigationEvents, Is.False,
        "A boundary created after the menu must still protect its independent capture.");
    }

    [Test]
    public void PresenterInstallsAndRetiresNativeTextFocusForItsDynamicWidgets()
    {
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first"), Command("second") }, out var profile);
      var canvas = presenter.GetComponentInParent<Canvas>();
      presenter.Unbind(); context.Dispose();
      var installer = new RecordingFocusInstaller();
      ConstructorInfo constructor = null;
      foreach (var candidate in typeof(MenuPresentationContext).GetConstructors())
      {
        var parameters = candidate.GetParameters();
        if (parameters.Length == 10 && parameters[9].ParameterType == typeof(INativeFocusViewInstaller))
          constructor = candidate;
      }
      Assert.That(constructor, Is.Not.Null, "Menu presentation must accept the shared native text-focus installer.");
      context = (MenuPresentationContext)constructor.Invoke(new object[]
        { canvas, Vector2.zero, null, null, (Func<MenuLabel, string>)(label => label.Fallback), null, null, null, null, installer });
      var field = new GameObject("Custom text widget", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
      field.transform.SetParent(presenter.transform, false);
      presenter.Bind(session, profile, context);
      Assert.That(installer.Active, Is.EqualTo(1), "The bound presenter must own a text-focus installation.");
      Assert.That(installer.LastRoot, Is.SameAs(presenter.transform));
      Assert.That(installer.FieldCount, Is.GreaterThanOrEqualTo(1));
      var laterField = new GameObject("Later text widget", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
      laterField.transform.SetParent(presenter.transform, false);
      session.Select(new MenuActionId("second"));
      Assert.That(installer.FieldCount, Is.GreaterThanOrEqualTo(2), "Re-rendering must install dynamically added fields.");
      Assert.That(installer.Active, Is.EqualTo(1), "Refreshing must retire its previous installation.");
      presenter.Unbind();
      Assert.That(installer.Active, Is.Zero, "Closing the presenter must release its focus installation.");
    }

    [Test]
    public void ReentrantTextFocusInstallationDoesNotReplaceNewerWidgetScope()
    {
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first"), Command("second") }, out var profile);
      var canvas = presenter.GetComponentInParent<Canvas>();
      presenter.Unbind(); context.Dispose();
      var installer = new RecordingFocusInstaller();
      ConstructorInfo constructor = null;
      foreach (var candidate in typeof(MenuPresentationContext).GetConstructors())
      {
        var parameters = candidate.GetParameters();
        if (parameters.Length == 10 && parameters[9].ParameterType == typeof(INativeFocusViewInstaller))
          constructor = candidate;
      }
      Assert.That(constructor, Is.Not.Null);
      context = (MenuPresentationContext)constructor.Invoke(new object[]
        { canvas, Vector2.zero, null, null, (Func<MenuLabel, string>)(label => label.Fallback), null, null, null, null, installer });
      var initialField = new GameObject("Initial text widget", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
      initialField.transform.SetParent(presenter.transform, false);
      installer.OnInstall = () =>
      {
        installer.OnInstall = null;
        var newField = new GameObject("Reentrant text widget", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
        newField.transform.SetParent(presenter.transform, false);
        session.Select(new MenuActionId("second"));
      };
      presenter.Bind(session, profile, context);
      Assert.That(installer.Active, Is.EqualTo(1));
      Assert.That(installer.ActiveFieldCount, Is.EqualTo(2),
        "The older outer installation must not replace the newer reentrant widget scope.");
      presenter.Unbind();
      Assert.That(installer.Active, Is.Zero);
    }

    [Test]
    public void LateBoundaryKeepsOverlappingMenusAndDesiredDisabledState()
    {
      var events = CreateEventSystem(); events.sendNavigationEvents = false;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      var first = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      var secondObject = new GameObject("Second presenter", typeof(RectTransform));
      secondObject.transform.SetParent(first.transform.parent, false);
      var second = secondObject.AddComponent<ListMenuPresenter>();
      var secondProfile = ScriptableObject.CreateInstance<MenuProfile>(); cleanup.Add(secondProfile);
      using var secondSession = new MenuSession();
      secondSession.Open(new[] { Command("second") }, new MenuContext());
      second.Bind(secondSession, secondProfile, context);
      using var boundary = new NativeUiInputBoundary(events, module, source);
      boundary.SetDesiredNavigationEnabled(true);
      Assert.That(events.sendNavigationEvents, Is.False, "Both menu leases must transfer to the boundary.");
      first.Unbind();
      Assert.That(events.sendNavigationEvents, Is.False, "Closing one host must retain the other host's fence.");
      boundary.SetDesiredNavigationEnabled(false);
      second.Unbind();
      Assert.That(events.sendNavigationEvents, Is.False, "The latest disabled desired state must survive both closes.");
    }

    [Test]
    public void FailingBoundaryObserverCannotUndoAnOpenMenusOwnership()
    {
      var events = CreateEventSystem(); events.sendNavigationEvents = true;
      var module = events.gameObject.AddComponent<InputSystemUIInputModule>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>(); cleanup.Add(asset);
      asset.AddActionMap("UI");
      using var source = new InputService(); source.Initialize(asset);
      var presenter = Presenter<ListMenuPresenter>(new[] { Command("first") }, out _);
      Assert.That(events.sendNavigationEvents, Is.False);
      Action<EventSystem, NativeUiInputBoundary> failing = (_, _) => throw new InvalidOperationException("observer failure");
      NativeUiInputBoundary.Created += failing;
      NativeUiInputBoundary boundary = null;
      try
      {
        Assert.DoesNotThrow(() => boundary = new NativeUiInputBoundary(events, module, source),
          "An unrelated observer failure must not roll back another owner's live menu lease.");
        Assert.That(NativeUiInputBoundary.TryGet(events, out var registered), Is.True);
        Assert.That(registered, Is.SameAs(boundary));
        Assert.That(events.sendNavigationEvents, Is.False, "The menu must continue owning navigation.");
        presenter.Unbind();
      }
      finally
      {
        NativeUiInputBoundary.Created -= failing;
        boundary?.Dispose();
      }
    }

    private sealed class RecordingFocusInstaller : INativeFocusViewInstaller
    {
      public int Active { get; private set; }
      public int FieldCount { get; private set; }
      private readonly List<FocusScope> scopes = new List<FocusScope>();
      public int ActiveFieldCount => scopes.Count == 0 ? 0 : scopes[scopes.Count - 1].FieldCount;
      public Transform LastRoot { get; private set; }
      public Action OnInstall { get; set; }
      public IDisposable Install(Transform root)
      {
        LastRoot = root;
        FieldCount = root.GetComponentsInChildren<TMP_InputField>(true).Length;
        int count = FieldCount;
        OnInstall?.Invoke();
        Active++;
        var scope = new FocusScope(this, count); scopes.Add(scope); return scope;
      }
      private sealed class FocusScope : IDisposable
      {
        private RecordingFocusInstaller owner;
        public int FieldCount { get; }
        public FocusScope(RecordingFocusInstaller owner, int fieldCount) { this.owner = owner; FieldCount = fieldCount; }
        public void Dispose() { if (owner == null) return; owner.Active--; owner.scopes.Remove(this); owner = null; }
      }
    }

    [Test]
    public void WheelSelectionChangesFillWhileKeepingTheSameVisibleOutline()
    {
      var first = Command("first"); var second = Command("second");
      var presenter = Presenter<RadialMenuPresenter>(new[] { first, second }, out var profile);
      var skin = ScriptableObject.CreateInstance<MenuSkin>(); cleanup.Add(skin);
      skin.SetColor(MenuVisualRole.Selected, Color.blue); skin.SetColor(MenuVisualRole.Label, Color.white);
      skin.SetColor(MenuVisualRole.Normal, Color.black);
      skin.SetColor(MenuVisualRole.OuterBorder, Color.gray);
      profile.Skin = skin; profile.ShowCenter = false; profile.ShowBackControl = false;
      var initialTheme = ScriptableObject.CreateInstance<MToolKit.Theme.Theme>(); cleanup.Add(initialTheme);
      using var themes = new MenuThemeLayerTests.FakeThemeService(initialTheme);
      var canvas = presenter.GetComponentInParent<Canvas>(); presenter.Unbind(); context.Dispose();
      context = new MenuPresentationContext(canvas, Vector2.zero, themes: themes, labelOverride: label => label.Fallback);
      presenter.Bind(session, profile, context);
      Assert.That(presenter.GetComponentsInChildren<NativeRadialGraphic>().Length, Is.EqualTo(2));
      // Wedges are inserted at the first sibling; hierarchy order is not action order.
      var sectors = new[] { ArcSector(presenter, 0, 0), ArcSector(presenter, 0, 1) };
      var geometry = sectors[1].Geometry;
      Assert.That(sectors[0].BorderWidth, Is.EqualTo(sectors[1].BorderWidth),
        "Selecting a wedge should keep the regular outline thickness.");
      Assert.That(sectors[0].BorderColor, Is.EqualTo(sectors[1].BorderColor));
      Assert.That(sectors[0].OuterHighlightWidth, Is.Zero, "The selection fill must leave the outer outline visible.");
      Assert.That(sectors[0].color, Is.EqualTo(Color.blue));
      Assert.That(sectors[1].color, Is.EqualTo(Color.black));
      foreach (var widget in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (widget.Highlight != null) Assert.That(widget.Highlight.enabled, Is.False, "Native ring sectors replace their default rectangular selection bars.");
      Assert.That(session.Select(second.Id), Is.True);
      Assert.That(sectors[0].color, Is.EqualTo(Color.black));
      Assert.That(sectors[1].color, Is.EqualTo(Color.blue));
      Assert.That(sectors[1].OuterHighlightWidth, Is.Zero);
      Assert.That(sectors[1].Geometry, Is.EqualTo(geometry));
      skin.SetColor(MenuVisualRole.Selected, Color.cyan); skin.SetColor(MenuVisualRole.Label, Color.yellow);
      var nextTheme = ScriptableObject.CreateInstance<MToolKit.Theme.Theme>(); cleanup.Add(nextTheme); themes.SetTheme(nextTheme);
      Assert.That(sectors[1].color, Is.EqualTo(Color.cyan), "The fill follows the Selected swatch after a live theme notification.");
      Assert.That(sectors[1].BorderColor, Is.EqualTo(Color.gray),
        "The outline keeps its border swatch when the selected fill and label colors change.");
      foreach (var widget in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (widget.Highlight != null) Assert.That(widget.Highlight.enabled, Is.False, "Live theme updates preserve the native selection fill.");
      session.ClearSelection();
      foreach (var sector in sectors) Assert.That(sector.color, Is.EqualTo(Color.black));
    }

    [Test]
    public void ConcentricSelectionFillTracksThePathParentAndVisibleChild()
    {
      var first = new MenuAction("parent", new MenuLabel("parent"), children: new[] { Command("child-one"), Command("child-two") });
      var second = new MenuAction("other", new MenuLabel("other"), children: new[] { Command("other-child") });
      var presenter = Presenter<RadialMenuPresenter>(new[] { first, second }, out var profile);
      profile.Navigation = MenuNavigationPolicy.Concentric; profile.ShowCenter = false; profile.ShowBackControl = false;
      profile.WidgetSize = new Vector2(40, 40); profile.MinimumTargetSize = 32; profile.ChildArcDegrees = 150;
      var skin = ScriptableObject.CreateInstance<MenuSkin>(); cleanup.Add(skin);
      skin.SetColor(MenuVisualRole.Selected, Color.blue);
      skin.SetColor(MenuVisualRole.Normal, Color.black);
      profile.Skin = skin;
      presenter.Unbind(); presenter.Bind(session, profile, context);
      session.EnterSubmenuAsync(first.Id).GetAwaiter().GetResult();
      Assert.That(presenter.OuterGeometry, Is.Not.Null);
      Assert.That(ArcSector(presenter, 0, 0).color, Is.EqualTo(Color.blue));
      Assert.That(ArcSector(presenter, 0, 1).color, Is.EqualTo(Color.black));
      Assert.That(ArcSector(presenter, 1, 0).color, Is.EqualTo(Color.blue));
      Assert.That(ArcSector(presenter, 0, 0).OuterHighlightWidth, Is.Zero);
      Assert.That(ArcSector(presenter, 1, 0).OuterHighlightWidth, Is.Zero);
      Assert.That(ArcSector(presenter, 1, 0).BorderWidth, Is.EqualTo(ArcSector(presenter, 1, 1).BorderWidth));
      Assert.That(session.Select("child-two"), Is.True);
      Assert.That(ArcSector(presenter, 1, 0).color, Is.EqualTo(Color.black));
      Assert.That(ArcSector(presenter, 1, 1).color, Is.EqualTo(Color.blue));
      session.ClearSelection();
      Assert.That(ArcSector(presenter, 1, 1).color, Is.EqualTo(Color.black));
      Assert.That(ArcSector(presenter, 0, 0).color, Is.EqualTo(Color.blue), "The navigation parent keeps its selected fill.");
      session.GoBack(); session.EnterSubmenuAsync(second.Id).GetAwaiter().GetResult();
      Assert.That(ArcSector(presenter, 0, 0).color, Is.EqualTo(Color.black));
      Assert.That(ArcSector(presenter, 0, 1).color, Is.EqualTo(Color.blue));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PieAndListKeepTheirDefaultRectangularSelectionBars(bool list)
    {
      MenuProfile profile;
      MenuPresenterBase presenter = list ? (MenuPresenterBase)Presenter<ListMenuPresenter>(new[] { Command("first"), Command("second") }, out profile)
        : Presenter<RadialMenuPresenter>(new[] { Command("first"), Command("second") }, out profile);
      profile.DrawSegments = false; profile.ShowCenter = false; profile.ShowBackControl = false;
      presenter.Unbind(); presenter.Bind(session, profile, context);
      foreach (var widget in presenter.GetComponentsInChildren<MenuActionWidget>())
        if (widget.Label != null && widget.Label.text == "first")
        { Assert.That(widget.Highlight.enabled, Is.True); return; }
      Assert.Fail("The selected default item must remain present.");
    }

    [Test]
    public void NativeSectorSelectionDoesNotTakeOverCustomWidgetVisuals()
    {
      var presenter = Presenter<RadialMenuPresenter>(new[] { Command("first") }, out var profile);
      var prefab = new GameObject("Custom selection widget", typeof(RectTransform), typeof(RecordingMenuWidget)); cleanup.Add(prefab);
      var marker = new GameObject("Authored marker", typeof(RectTransform), typeof(Image)); marker.transform.SetParent(prefab.transform, false);
      marker.GetComponent<Image>().color = Color.magenta;
      profile.ItemPrefab = prefab; profile.ShowCenter = false; profile.ShowBackControl = false;
      presenter.Unbind(); presenter.Bind(session, profile, context);
      var custom = presenter.GetComponentInChildren<RecordingMenuWidget>();
      Assert.That(custom.State.IsSelected, Is.True);
      Assert.That(custom.GetComponentInChildren<Image>().enabled, Is.True);
      Assert.That(custom.GetComponentInChildren<Image>().color, Is.EqualTo(Color.magenta));
      Assert.That(presenter.GetComponentInChildren<NativeRadialGraphic>().OuterHighlightWidth, Is.Zero);
    }

    private static NativeRadialGraphic ArcSector(RadialMenuPresenter presenter, int ring, int segment)
    {
      foreach (var sector in presenter.GetComponentsInChildren<NativeRadialGraphic>())
        if (sector.Geometry.RingIndex == ring && sector.Geometry.SegmentIndex == segment) return sector;
      Assert.Fail("Expected visible sector " + ring + "/" + segment); return null;
    }

    private EventSystem CreateEventSystem()
    {
      if (!capturedEventSystem) { previousEventSystem = EventSystem.current; capturedEventSystem = true; }
      var root = new GameObject("Menu test EventSystem", typeof(MenuTestEventSystem)); cleanup.Add(root);
      var events = root.GetComponent<EventSystem>(); EventSystem.current = events; return events;
    }

    private static void ConfigureKnownControlRaycast(Canvas canvas, GameObject control)
    {
      var raycaster = canvas.GetComponent<MenuTestControlRaycaster>();
      if (raycaster == null) raycaster = canvas.gameObject.AddComponent<MenuTestControlRaycaster>();
      raycaster.Target = control; raycaster.Camera = canvas.worldCamera;
    }

    private Button ConfigureOverlappingCenter(RadialMenuPresenter presenter, MenuProfile profile)
    {
      var canvas = presenter.GetComponentInParent<Canvas>();
      presenter.Unbind(); context.Dispose();
      canvas.renderMode = RenderMode.WorldSpace;
      var cameraObject = new GameObject("Menu pointer test camera", typeof(Camera)); cleanup.Add(cameraObject);
      var camera = cameraObject.GetComponent<Camera>();
      camera.orthographic = true; camera.orthographicSize = 450;
      camera.transform.position = new Vector3(0, 0, -10);
      canvas.worldCamera = camera;
      if (canvas.GetComponent<GraphicRaycaster>() == null) canvas.gameObject.AddComponent<MenuTestGraphicRaycaster>();
      Canvas.ForceUpdateCanvases();
      context = new MenuPresentationContext(canvas, new Vector2(Screen.width * .5f, Screen.height * .5f),
        labelOverride: label => label.Fallback);
      var prefab = new GameObject("Custom auxiliary center", typeof(RectTransform)); cleanup.Add(prefab);
      ((RectTransform)prefab.transform).sizeDelta = new Vector2(170, 150);
      var widget = prefab.AddComponent<AuxiliaryCenterWidget>();
      var child = new GameObject("Overlapping auxiliary", typeof(RectTransform), typeof(Image), typeof(Button));
      child.transform.SetParent(prefab.transform, false);
      var rect = (RectTransform)child.transform; rect.anchoredPosition = new Vector2(0, -100); rect.sizeDelta = new Vector2(160, 64);
      widget.Control = child.GetComponent<Button>();
      profile.CenterPrefab = prefab; profile.RingWidth = 60;
      presenter.Bind(session, profile, context);
      return presenter.GetComponentInChildren<AuxiliaryCenterWidget>().Control;
    }

    [TestCase(-500, -300, -450, -250)]
    [TestCase(500, 300, 450, 250)]
    [TestCase(0, 0, 0, 0)]
    public void ScreenPlacement_ClampsCompleteBoundsWithoutScaling(float x, float y, float expectedX, float expectedY)
    {
      var viewport = new Rect(-500, -300, 1000, 600);
      var bounds = new Rect(-50, -50, 100, 100);
      Assert.That(MenuScreenPlacement.TryClamp(viewport, bounds, new Vector2(x, y), out var point), Is.True);
      Assert.That(point.x, Is.EqualTo(expectedX));
      Assert.That(point.y, Is.EqualTo(expectedY));
    }

    [Test]
    public void ScreenPlacement_ReportsInsufficientCapacityRatherThanShrinkingTargets()
      => Assert.That(MenuScreenPlacement.TryClamp(new Rect(0, 0, 50, 50), new Rect(-50, -50, 100, 100),
        Vector2.zero, out _), Is.False);

    public sealed class RecordingMenuWidget : MonoBehaviour, IMenuWidget
    {
      public MenuWidgetState State { get; private set; }
      public void Bind(MenuWidgetState state) => State = state;
      public void Unbind() => State = null;
    }

    public sealed class AuxiliaryCenterWidget : MonoBehaviour, IMenuWidget
    {
      public Button Control;
      private MenuWidgetState state;
      public void Bind(MenuWidgetState value) { Unbind(); state = value; Control.onClick.AddListener(Activate); }
      public void Unbind() { if (Control != null) Control.onClick.RemoveListener(Activate); state = null; }
      private void Activate()
      { if (state != null && state.SecondaryStates.Count > 0 && state.SecondaryStates[0].Availability.Enabled) state.SecondaryStates[0].Activate?.Invoke(); }
    }

    [ExecuteAlways]
    public sealed class MenuTestEventSystem : EventSystem { }

    [ExecuteAlways]
    public sealed class MenuTestGraphicRaycaster : GraphicRaycaster { }

    /// <summary>
    /// Tests semantic ownership against a known uGUI endpoint without claiming EditMode rendered
    /// geometry. Real GraphicRaycaster/depth/hit behavior is verified separately in PlayMode.
    /// </summary>
    [ExecuteAlways]
    public sealed class MenuTestControlRaycaster : BaseRaycaster
    {
      public GameObject Target;
      public Camera Camera;
      public override Camera eventCamera => Camera;
      public override void Raycast(PointerEventData eventData, List<RaycastResult> results)
      {
        if (Target == null || !Target.activeInHierarchy || !RectTransformUtility.RectangleContainsScreenPoint(
            Target.GetComponent<RectTransform>(), eventData.position, Camera)) return;
        results.Add(new RaycastResult { gameObject = Target, module = this, index = results.Count,
          distance = 0, depth = int.MaxValue, sortingOrder = int.MaxValue, screenPosition = eventData.position });
      }
    }

    private sealed class PointerInputScope : IDisposable
    {
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode previousMode;
      private readonly bool previousFeature;
      private readonly Mouse previousMouse = Mouse.current;
      private readonly List<InputActionReference> references = new List<InputActionReference>();
      private readonly InputActionAsset asset = ScriptableObject.CreateInstance<InputActionAsset>();
      private readonly Mouse mouse;
      public InputAction Point { get; }
      public InputAction Click { get; }
      public PointerInputScope()
      {
        previousMode = settings.updateMode;
        previousFeature = (bool)typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic)
          .Invoke(settings, new object[] { PlayerUpdates });
        settings.SetInternalFeatureFlag(PlayerUpdates, true);
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
        mouse = InputSystem.AddDevice<Mouse>();
        asset.devices = new InputDevice[] { mouse };
        var map = asset.AddActionMap("Menu");
        Point = map.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position", expectedControlLayout: "Vector2");
        Click = map.AddAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton");
      }
      public InputActionReference Reference(InputAction action)
      { var reference = InputActionReference.Create(action); references.Add(reference); return reference; }
      public void Send(Vector2 position, bool pressed)
      { InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = pressed ? (ushort)1 : (ushort)0 }); InputSystem.Update(); }
      public void Dispose()
      {
        try
        {
          asset.Disable();
          if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
          foreach (var reference in references) Object.DestroyImmediate(reference);
          Object.DestroyImmediate(asset);
        }
        finally
        {
          settings.SetInternalFeatureFlag(PlayerUpdates, previousFeature); settings.updateMode = previousMode;
          if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        }
      }
    }

    private sealed class RecordingPromptService : IInputPromptService
    {
      public InputAction LastAction { get; private set; }
      public Observable<Unit> Changed => Observable.Empty<Unit>();
      public InputPromptContext Context => default;
      public string Resolve(InputAction action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
      { LastAction = action; return "Runtime hint"; }
      public string ResolveReference(InputActionReference action, InputPromptStyle style = InputPromptStyle.Auto,
        InputPromptContext? context = null) => throw new AssertionException("Presenter must resolve the host-owned runtime clone first.");
      public string ResolvePath(string path, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null) => string.Empty;
      public string Localize(string key, string fallback, params object[] arguments) => string.Format(fallback, arguments);
      public string Compose(string key, string fallback, params InputPromptArgument[] arguments) => fallback;
      public IDisposable Bind(TMP_Text text, Func<string> render) => Disposable.Empty;
    }
  }
}
