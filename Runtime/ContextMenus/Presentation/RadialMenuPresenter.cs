using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Geometry;
using MToolKit.ContextMenus.Input;
using MToolKit.ContextMenus.Rendering;
using MToolKit.ContextMenus.Widgets;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace MToolKit.ContextMenus.Presentation
{
  /// <summary>Single, replacement and sliding concentric windows over the same session hierarchy.</summary>
  public sealed class RadialMenuPresenter : MenuPresenterBase, ICanvasElement, IMenuHeldLeafConfirmationTarget,
    IMenuHeldRootLeafConfirmationTarget
  {
    private readonly List<MenuAction> innerActions = new List<MenuAction>();
    private readonly List<MenuAction> outerActions = new List<MenuAction>();
    private readonly List<NativeRadialGraphic> graphics = new List<NativeRadialGraphic>();
    private RadialAnalogSelector selector;
    private MenuWheelSet activeWheel;
    private TMP_Text wheelTitle;
    private RadialWheelStrip wheelStrip;
    private RadialActionPrompts actionPrompts;
    private readonly MenuWidgetThemeBindings wheelTitleTheme = new();
    private (int, int, float, float, float, float, float, bool, float, float, float, float, float) shapeKey;
    private bool hasShape, hasTarget = true;
    private bool submittedDuringRootHold;
    private int focusedRing;
    private int parentStart;
    private long branchRequest;
    private readonly List<RectTransform> contentRects = new List<RectTransform>();
    private readonly Vector3[] contentCorners = new Vector3[4];
    private bool layoutCheckQueued, layoutPostScheduled;
    private long boundsBindingGeneration;
    private MenuSession layoutSession;
    public RadialRingGeometry InnerGeometry { get; private set; }
    public RadialRingGeometry OuterGeometry { get; private set; }
    public int FocusedRing => focusedRing;
    public bool UsesRadialPromptLayout => IsBound && Profile.UseRadialPromptLayout;
    public float CornerActionHudHeight => actionPrompts?.RailHeight ?? 0;

    protected override void Render(bool forceLayout)
    {
      if (!ReferenceEquals(activeWheel, Session.ActiveWheel))
      {
        if (activeWheel != null)
        {
          branchRequest++;
          focusedRing = 0;
          hasTarget = false;
          selector?.Reset();
          CancelSelectionReset();
          SetPointerHovered(null);
        }
        activeWheel = Session.ActiveWheel;
      }
      if (Profile.RingWidth < Profile.MinimumTargetSize)
      { ReportCannotFit("The configured radial band is thinner than the minimum hit target; use the accessible fallback profile."); return; }
      bool concentric = Profile.Navigation == MenuNavigationPolicy.Concentric && Session.ParentActions.Count > 0;
      if (Profile.ChildRingWidth < Profile.MinimumTargetSize) concentric = false;
      bool pie = !Profile.DrawSegments && Profile.Navigation != MenuNavigationPolicy.Concentric && !Session.CanCycleWheels;
      float innerRadius = Profile.InnerRadius;
      float outerRadius = innerRadius + Profile.RingWidth;
      float maximumRadius = concentric ? outerRadius + Profile.RingGap + Profile.ChildRingWidth : outerRadius;
      float extent = maximumRadius + Mathf.Max(Profile.WidgetSize.x, Profile.WidgetSize.y) * .5f;
      float pagingCenterY = 0;
      bool canCenterBack = false;
      if (pie)
      {
        if (!TryPlacePie(out innerRadius, out outerRadius, out pagingCenterY, out canCenterBack)) return;
        maximumRadius = outerRadius;
        extent = (innerRadius + outerRadius + Mathf.Max(Profile.WidgetSize.x, Profile.WidgetSize.y)) * .5f;
      }
      else if (!MenuScreenPlacement.TryPlace(Root, Context.Canvas, Context.ScreenPosition,
          new Vector2(extent * 2, extent * 2), out var diagnostic, Context.ResolveAnchor(Profile.Anchor)))
      {
        // Preserve the hierarchy and use a one-ring sliding window if only the outer arc cannot fit.
        if (concentric)
        {
          concentric = false;
          maximumRadius = outerRadius;
          extent = maximumRadius + Mathf.Max(Profile.WidgetSize.x, Profile.WidgetSize.y) * .5f;
        }
        if (!MenuScreenPlacement.TryPlace(Root, Context.Canvas, Context.ScreenPosition,
            new Vector2(extent * 2, extent * 2), out diagnostic, Context.ResolveAnchor(Profile.Anchor)))
        { ReportCannotFit(diagnostic); return; }
      }
      FitsViewport = true; PlacementDiagnostic = null;
      int innerCapacity = Capacity(360, (innerRadius + outerRadius) * .5f, pie);
      int currentCapacity = concentric ? Capacity(Profile.ChildArcDegrees,
        outerRadius + Profile.RingGap + Profile.ChildRingWidth * .5f) : innerCapacity;
      Session.PageSize = currentCapacity;
      innerActions.Clear(); outerActions.Clear();
      if (concentric)
      {
        int selectedParent = 0;
        for (int i = 0; i < Session.ParentActions.Count; i++)
          if (Session.ParentActions[i] == Session.ParentSelected) { selectedParent = i; break; }
        parentStart = selectedParent / innerCapacity * innerCapacity;
        for (int i = parentStart; i < Session.ParentActions.Count && innerActions.Count < innerCapacity; i++)
          innerActions.Add(Session.ParentActions[i]);
        for (int i = 0; i < Session.Rows.Count; i++) outerActions.Add(Session.Rows[i].Action);
      }
      else
      {
        parentStart = 0;
        for (int i = 0; i < Session.Rows.Count; i++) innerActions.Add(Session.Rows[i].Action);
      }
      float sign = Profile.Clockwise ? -1 : 1;
      int localParent = 0;
      for (int i = 0; i < innerActions.Count; i++) if (innerActions[i] == Session.ParentSelected) { localParent = i; break; }
      float parentCenter = Profile.StartAngle + sign * 360 / Math.Max(1, innerActions.Count) * (localParent + .5f);
      float childStart = parentCenter - sign * Profile.ChildArcDegrees * .5f;
      var key = (innerActions.Count, outerActions.Count, innerRadius,
        outerRadius - innerRadius, Profile.RingGap, Profile.ChildRingWidth, Profile.StartAngle, Profile.Clockwise,
        Profile.AngularGap, Profile.ChildArcDegrees, concentric ? childStart : 0, Profile.AnalogDeadZone, Profile.AnalogHysteresis);
      if (!hasShape || !key.Equals(shapeKey))
      {
        bool hadOuter = OuterGeometry != null;
        InnerGeometry = innerActions.Count == 0 ? null : new RadialRingGeometry(0, innerActions.Count,
          innerRadius, outerRadius, Profile.StartAngle, sign * 360, Profile.AngularGap);
        OuterGeometry = outerActions.Count == 0 ? null : new RadialRingGeometry(1, outerActions.Count,
          outerRadius + Profile.RingGap, outerRadius + Profile.RingGap + Profile.ChildRingWidth,
          childStart, sign * Profile.ChildArcDegrees, Profile.AngularGap);
        selector = new RadialAnalogSelector(Profile.AnalogDeadZone, Profile.AnalogHysteresis);
        if (!hadOuter && OuterGeometry != null) focusedRing = 1;
        if (OuterGeometry == null) focusedRing = 0;
        shapeKey = key; hasShape = true;
      }
      int index = 0;
      RenderRing(InnerGeometry, innerActions, 0, ref index);
      RenderRing(OuterGeometry, outerActions, 1, ref index);
      for (int i = index; i < graphics.Count; i++) graphics[i].gameObject.SetActive(false);
      FinishItems(index);
      int pageIndex = Session.PageIndex, pageCount = Session.PageCount;
      if (concentric && focusedRing == 0)
      {
        pageIndex = parentStart / innerCapacity;
        pageCount = Math.Max(1, (Session.ParentActions.Count - 1) / innerCapacity + 1);
      }
      var theme = Profile.GetTheme(Context.Themes);
      float navigationGap = theme.GetSpacing()?.Gap ?? 8;
      float navigationExtent = extent;
      if (activeWheel != null && Profile.Navigation == MenuNavigationPolicy.Concentric &&
          Profile.ChildRingWidth >= Profile.MinimumTargetSize)
        navigationExtent = Mathf.Max(extent,
          extent + outerRadius + Profile.RingGap + Profile.ChildRingWidth - maximumRadius);
      var wheelNames = UsesRadialPromptLayout
        ? (wheelStrip ??= new RadialWheelStrip(Root)).Bind(Session, Context, theme, navigationExtent, navigationGap)
        : null;
      if (UsesRadialPromptLayout)
      {
        if (wheelTitle != null) wheelTitle.gameObject.SetActive(false);
        BindRadialPrompts(theme);
      }
      else
      {
        wheelStrip?.Dispose();
        wheelStrip = null;
        actionPrompts?.Dispose();
        actionPrompts = null;
        SetWheelTitle(theme, navigationExtent, navigationGap);
        if (Context.Confirmation == MenuConfirmationPolicy.ReleaseRootLeafToConfirm)
          BindCenter(true, showConfirmation: false, resolveConfirmation: ConfirmationPromptFor(hasTarget ? Session.Selected : null));
        else BindCenter(true);
      }
      if (pie) SetPieNavigation(pagingCenterY, pageIndex, pageCount, canCenterBack);
      else SetRadialNavigation(navigationExtent, navigationGap, pageIndex, pageCount, wheelNames);
      PlaceBoundContent(false);
      QueueContentLayoutCheck();
    }

    private void BindRadialPrompts(MenuThemeContext theme)
    {
      var selected = hasTarget ? Session.Selected : null;
      var viewport = Context.Foreground != null ? Context.Foreground : (RectTransform)Context.Canvas.transform;
      BindCenter(true, includeSecondary: false, showConfirmation: false, resolveConfirmation: ConfirmationPromptFor(selected));
      var optionList = BindCenterOptions(selected, !Profile.DrawSegments, out bool hasCenterChoiceSteps);
      (actionPrompts ??= new RadialActionPrompts(Root, viewport)).Bind(selected,
        FindSelectedSector(selected), Profile, theme, AuxiliaryStateFor, optionList, hasCenterChoiceSteps);
    }

    private Func<string> ConfirmationPromptFor(MenuAction selected)
    {
      if (selected == null || !selected.Behavior.IsInteractive) return null;
      var availability = selected.Evaluate(Session.Context);
      if (!availability.Visible || !availability.Enabled) return null;
      bool releaseAtAnyDepth = Context.IsActivationHeld && Context.Confirmation == MenuConfirmationPolicy.ReleaseToConfirm;
      bool releaseAtRoot = Context.IsActivationHeld && Context.Confirmation == MenuConfirmationPolicy.ReleaseRootLeafToConfirm &&
        Session.Path.Count == 0 && !submittedDuringRootHold;
      if ((releaseAtAnyDepth || releaseAtRoot) && !selected.HasChildren && CanUseHoldAim(selected))
        return Context.ResolveHeldConfirmation;
      if (releaseAtAnyDepth) return null;
      return ResolveExplicitConfirmation;
    }

    private string ResolveExplicitConfirmation()
    {
      var bindings = Profile.InputBindings;
      var submit = Context.ResolveRoleAction(InputStandardRoles.Submit, bindings?.Submit);
      var pointerSubmit = Context.ResolveRoleAction(InputStandardRoles.PointerSubmit, bindings?.Click);
      var prompts = Context.Prompts;
      string glyph = MenuPresentationContext.ResolvePrimaryGlyph(prompts, submit, pointerSubmit);
      return string.IsNullOrEmpty(glyph) ? string.Empty : prompts.Localize("menu.prompt.confirm", "Confirm {0}", glyph);
    }

    private RadialSegmentGeometry? FindSelectedSector(MenuAction selected)
    {
      if (selected == null) return null;
      int inner = innerActions.IndexOf(selected);
      if (inner >= 0 && InnerGeometry != null) return InnerGeometry.Segments[inner];
      int outer = outerActions.IndexOf(selected);
      return outer >= 0 && OuterGeometry != null ? OuterGeometry.Segments[outer] : null;
    }

    protected override bool OwnsAdditionalControl(GameObject control) => actionPrompts?.Owns(control) == true;

    private void SetWheelTitle(MenuThemeContext theme, float extent, float spacing)
    {
      string title = activeWheel == null ? string.Empty : Context.Resolve(activeWheel.Label);
      if (string.IsNullOrWhiteSpace(title))
      {
        if (wheelTitle != null) wheelTitle.gameObject.SetActive(false);
        return;
      }
      if (wheelTitle == null) wheelTitle = MenuWidgetFactory.Text("Wheel title", Root);
      wheelTitle.text = title;
      wheelTitleTheme.ApplyTypography(wheelTitle, theme.GetTypeset());
      wheelTitle.color = theme.GetColor(MenuVisualRole.Label);
      var size = wheelTitle.GetPreferredValues();
      size.x = Mathf.Min(size.x, extent * 2);
      MenuWidgetFactory.Place(wheelTitle.rectTransform,
        Vector2.up * (extent + Mathf.Max(0, spacing) + size.y * .5f), size);
      wheelTitle.gameObject.SetActive(true);
    }

    protected override void OnNavigationLayoutChanged() => QueueContentLayoutCheck();

    private void PlaceBoundContent(bool notify)
    {
      if (!IsBound) return;
      bool fitted = FitsViewport;
      string previousDiagnostic = PlacementDiagnostic;
      contentRects.Clear();
      // Include inactive candidates while the host binds an inactive root, but exclude
      // hidden pooled widgets and their descendants using their authored activeSelf path.
      Root.GetComponentsInChildren(true, contentRects);
      Vector2 minimum = new Vector2(float.MaxValue, float.MaxValue);
      Vector2 maximum = new Vector2(float.MinValue, float.MinValue);
      for (int i = 0; i < contentRects.Count; i++)
      {
        var rect = contentRects[i];
        if (rect == null || !InActiveComposition(rect)) continue;
        rect.GetWorldCorners(contentCorners);
        for (int corner = 0; corner < contentCorners.Length; corner++)
        {
          Vector2 point = Root.InverseTransformPoint(contentCorners[corner]);
          minimum = Vector2.Min(minimum, point);
          maximum = Vector2.Max(maximum, point);
        }
      }
      var bounds = Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
      if (MenuScreenPlacement.TryPlaceBounds(Root, Context.Canvas, Context.ScreenPosition,
          bounds, out var diagnostic, Context.ResolveAnchor(Profile.Anchor)))
      { FitsViewport = true; PlacementDiagnostic = null; }
      else
      {
        diagnostic = "Bound menu content, including center and auxiliary widgets, cannot fit. " + diagnostic;
        if (FitsViewport || !string.Equals(PlacementDiagnostic, diagnostic, StringComparison.Ordinal)) ReportCannotFit(diagnostic);
      }
      if (notify && (fitted != FitsViewport || !string.Equals(previousDiagnostic, PlacementDiagnostic, StringComparison.Ordinal)))
        NotifyContainmentChanged();
    }

    private bool InActiveComposition(Transform item)
    {
      for (var current = item; current != null && current != Root; current = current.parent)
        if (!current.gameObject.activeSelf) return false;
      return true;
    }

    private void QueueContentLayoutCheck()
    {
      if (!IsBound || layoutCheckQueued) return;
      if (!PlayerLoopHelper.IsMainThread || CanvasUpdateRegistry.IsRebuildingLayout() || CanvasUpdateRegistry.IsRebuildingGraphics())
      {
        if (layoutPostScheduled) return;
        layoutPostScheduled = true;
        long binding = boundsBindingGeneration;
        var observed = Session;
        UniTask.Post(() =>
        {
          if (this == null || binding != boundsBindingGeneration || !ReferenceEquals(observed, Session)) return;
          layoutPostScheduled = false;
          QueueContentLayoutCheck();
        });
        return;
      }
      layoutSession = Session;
      layoutCheckQueued = CanvasUpdateRegistry.TryRegisterCanvasElementForLayoutRebuild(this);
    }

    public void Rebuild(CanvasUpdate executing)
    {
      if (executing != CanvasUpdate.PostLayout || !layoutCheckQueued) return;
      var observed = layoutSession;
      layoutCheckQueued = false; layoutSession = null;
      if (this == null || !IsBound || !ReferenceEquals(observed, Session)) return;
      PlaceBoundContent(true);
    }
    public void LayoutComplete() { layoutCheckQueued = false; layoutSession = null; }
    public void GraphicUpdateComplete() { }
    public bool IsDestroyed() => this == null;

    private bool TryPlacePie(out float inner, out float outer, out float pagingCenterY, out bool centerBack)
    {
      inner = outer = pagingCenterY = 0;
      centerBack = true;
      Vector2 viewport = MenuScreenPlacement.LogicalCapacity(Root, Context.Canvas);
      Vector2 widget = Profile.WidgetSize;
      float preferredRadius = Profile.InnerRadius + Profile.RingWidth * .5f;
      float gap = Mathf.Max(4, Profile.GetTheme(Context.Themes).GetSpacing()?.Gap ?? 8);
      float radius = Mathf.Min(preferredRadius, Mathf.Min(viewport.x - widget.x, viewport.y - widget.y) * .5f);
      bool paged = Session.Actions.Count > Capacity(360, radius, true);
      float footerHeight = 0;
      float footerSpace = 0;
      // Pagination and an off-center Back can each add controls to the footer.
      // Both decisions are monotonic, so at most one retry is needed per decision.
      for (int attempt = 0; attempt < 3; attempt++)
      {
        SetPieNavigation(0, 0, paged ? 2 : 1, centerBack);
        footerHeight = Mathf.Max(NavigationControlSize.y, Profile.ShowCenter ? NavigationBackSize.y : 0);
        footerSpace = footerHeight > 0 ? footerHeight + gap : 0;
        radius = Mathf.Min(preferredRadius,
          Mathf.Min(viewport.x - widget.x, viewport.y - widget.y - footerSpace) * .5f);
        bool needsPages = Session.Actions.Count > Capacity(360, radius, true);
        bool movesBack = centerBack && NavigationBackSize != Vector2.zero &&
          radius < (NavigationBackSize.magnitude + widget.magnitude) * .5f;
        if ((!needsPages || paged) && !movesBack) break;
        paged |= needsPages;
        centerBack &= !movesBack;
      }
      if (radius < .5f || NavigationControlSize.x > viewport.x)
      {
        ReportCannotFit("The Pie menu and its navigation controls need more viewport space at the current size.");
        return false;
      }
      var body = widget + Vector2.one * (radius * 2);
      Root.sizeDelta = body;
      pagingCenterY = -body.y * .5f - gap - footerHeight * .5f;
      float fullWidth = Mathf.Max(body.x, NavigationControlSize.x);
      var bounds = new Rect(-fullWidth * .5f, -body.y * .5f - footerSpace, fullWidth, body.y + footerSpace);
      if (!MenuScreenPlacement.TryPlaceBounds(Root, Context.Canvas, Context.ScreenPosition, bounds,
          out var diagnostic, Context.ResolveAnchor(Profile.Anchor)))
      {
        ReportCannotFit(diagnostic);
        return false;
      }
      float halfBand = Mathf.Min(Profile.RingWidth * .5f, radius);
      inner = radius - halfBand;
      outer = radius + halfBand;
      return true;
    }

    private int Capacity(float arcDegrees, float radius, bool pie = false)
    {
      double availableArc = arcDegrees * Math.PI / 180 * radius;
      double target = Math.Max(Profile.MinimumTargetSize, pie ? Profile.WidgetSize.magnitude : Profile.WidgetSize.x);
      int count = Math.Max(1, Math.Min(Profile.MaximumVisibleItems, (int)Math.Floor(availableArc / target)));
      while (count > 1 && 2 * radius * Math.Sin(Math.Min(Math.PI, arcDegrees * Math.PI / 180 / count) * .5) < target) count--;
      return count;
    }

    private void RenderRing(RadialRingGeometry ring, List<MenuAction> actions, int ringIndex, ref int index)
    {
      if (ring == null) return;
      for (int i = 0; i < actions.Count; i++, index++)
      {
        var action = actions[i];
        var geometry = ring.Segments[i];
        while (graphics.Count <= index)
        {
          var rect = MenuWidgetFactory.Rect("Native menu wedge", Root);
          rect.SetAsFirstSibling();
          graphics.Add(rect.gameObject.AddComponent<NativeRadialGraphic>());
        }
        var graphic = graphics[index];
        graphic.gameObject.SetActive(Profile.DrawSegments);
        graphic.rectTransform.anchoredPosition = Vector2.zero;
        graphic.SetGeometry(geometry);
        graphic.raycastTarget = true;
        bool selected = ringIndex == 0 && OuterGeometry != null ? action == Session.ParentSelected
          : hasTarget && action == Session.Selected;
        var availability = action.Evaluate(Session.Context);
        var state = MenuThemeContext.SelectState(availability, selected, IsPointerHovered(action));
        graphic.color = ColorFor(!availability.Enabled ? MenuVisualRole.Disabled : IsPointerHovered(action)
          ? MenuVisualRole.Hovered : selected ? MenuVisualRole.Selected : MenuVisualRole.Normal, state);
        graphic.BorderColor = ColorFor(MenuVisualRole.OuterBorder, state);
        var item = Item(index);
        MenuWidgetFactory.Place(item.Rect, geometry.ContentAnchor, Profile.WidgetSize);
        var filter = item.GameObject.GetComponent<MenuSectorHitFilter>();
        if (filter == null) filter = item.GameObject.AddComponent<MenuSectorHitFilter>();
        filter.enabled = Profile.DrawSegments;
        filter.Configure(Root, geometry);
        int selectedRing = ringIndex;
        var pointer = graphic.GetComponent<MenuSectorPointer>();
        if (pointer == null) pointer = graphic.gameObject.AddComponent<MenuSectorPointer>();
        pointer.Configure(() => SelectPointerAction(action, selectedRing), SemanticPointerRouting || !action.Behavior.IsInteractive ? null
          : () => ActivateRingActionAsync(action, selectedRing).Forget(), () => ClearPointerHover(action), HandlePointerExit);
        var itemState = StateFor(action, selected,
          SemanticPointerRouting || !action.Behavior.IsInteractive ? null : () => ActivateRingActionAsync(action, selectedRing).Forget(),
          () => SelectRingAction(action, selectedRing));
        item.Bind(Profile.DrawSegments ? itemState : ResolveDisplayLabel(itemState));
        ConfigureNavigation(item);
        // Factory-owned widgets use the sector fill for selection on native wheels.
        if (item.DefaultWidget != null) item.DefaultWidget.SuppressSelectionHighlight = Profile.DrawSegments;
        if (item.DefaultWidget?.Background != null && Profile.DrawSegments)
          item.DefaultWidget.Background.color = Color.clear;
      }
    }

    private void SelectPointerAction(MenuAction action, int ring)
    {
      var observed = Session; long generation = BindingGeneration;
      if (!OwnsBinding(observed, generation)) return;
      CancelSelectionReset();
      if (!OwnsBinding(observed, generation)) return;
      bool interactive = action.Behavior.IsInteractive;
      if (!OwnsBinding(observed, generation)) return;
      if (!interactive)
      {
        observed.InteractionMode = MenuInteractionMode.Pointer;
        if (!OwnsBinding(observed, generation)) return;
        hasTarget = false;
        ClearPointerSelection();
        return;
      }
      var before = observed.Selected; var mode = observed.InteractionMode;
      bool changed = SetPointerHovered(action);
      if (!OwnsBinding(observed, generation)) return;
      observed.InteractionMode = MenuInteractionMode.Pointer;
      if (!OwnsBinding(observed, generation)) return;
      SelectRingAction(action, ring);
      if (!OwnsBinding(observed, generation)) return;
      if (changed && ReferenceEquals(before, observed.Selected) && mode == observed.InteractionMode) Refresh(false);
    }

    private void SelectRingAction(MenuAction action, int ring)
    {
      var observed = Session; long generation = BindingGeneration;
      if (!OwnsBinding(observed, generation)) return;
      bool interactive = action.Behavior.IsInteractive;
      if (!OwnsBinding(observed, generation)) return;
      bool feedbackChanged = !hasTarget || focusedRing != ring;
      hasTarget = interactive;
      focusedRing = ring;
      if (!hasTarget) { Refresh(false); return; }
      if (ring == 0 && OuterGeometry != null)
      {
        if (action != observed.ParentSelected) ChangeParentAsync(action, 0).Forget();
        else if (feedbackChanged) Refresh(false);
      }
      else
      {
        bool same = observed.Selected == action;
        bool selected = observed.Select(action.Id);
        if (!OwnsBinding(observed, generation)) return;
        if (!selected) hasTarget = false;
        if (same && feedbackChanged || !hasTarget) Refresh(false);
      }
    }

    private async UniTask ActivateRingActionAsync(MenuAction action, int ring)
    {
      var observed = Session; long generation = BindingGeneration;
      if (!OwnsBinding(observed, generation)) return;
      hasTarget = true;
      if (ring == 0 && OuterGeometry != null)
      {
        if (action != observed.ParentSelected) await ChangeParentAsync(action, 1);
        else { focusedRing = 1; Refresh(false); }
        return;
      }
      focusedRing = ring;
      bool selected = observed.Select(action.Id);
      if (OwnsBinding(observed, generation) && selected) ConfirmChosenWidget();
    }

    private async UniTask ChangeParentAsync(MenuAction action, int focus)
    {
      var observed = Session; long generation = BindingGeneration;
      if (!OwnsBinding(observed, generation)) return;
      long request = ++branchRequest;
      observed.GoBack();
      if (!OwnsBinding(observed, generation)) return;
      if (!observed.Select(action.Id)) return;
      if (!OwnsBinding(observed, generation)) return;
      if (action.HasChildren) await observed.EnterSubmenuAsync(action.Id);
      if (!OwnsBinding(observed, generation) || request != branchRequest) return;
      focusedRing = OuterGeometry != null ? focus : 0;
      Refresh(false);
    }

    public override void Point(Vector2 screenPosition)
    {
      var observed = Session; long generation = BindingGeneration;
      if (!OwnsBinding(observed, generation)) return;
      bool hadControl = PointerControlOwnsInput;
      base.Point(screenPosition);
      if (!OwnsBinding(observed, generation)) return;
      if (PointerControlOwnsInput)
      {
        if (!hadControl && UsesRadialPromptLayout && Context.IsActivationHeld) Refresh(false);
        return;
      }
      var camera = Context.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : Context.Canvas.worldCamera;
      if (!Profile.DrawSegments)
      {
        // A button-only composition owns its complete authored widget hit shape. The annulus remains
        // the directional keyboard/controller layout, but cannot clip a visible PieContextMenu button.
        for (int i = VisibleWidgetCount - 1; i >= 0; i--)
        {
          var item = Item(i);
          bool hit = PointerHitObject != null ? PointerHitObject.transform.IsChildOf(item.Rect)
            : RectTransformUtility.RectangleContainsScreenPoint(item.Rect, screenPosition, camera);
          if (!hit) continue;
          int ring = i < innerActions.Count ? 0 : 1;
          var action = ring == 0 ? innerActions[i] : outerActions[i - innerActions.Count];
          SelectPointerAction(action, ring);
          return;
        }
        hasTarget = false;
        ClearPointerSelection();
        return;
      }
      if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screenPosition, camera, out var point))
      {
        hasTarget = false;
        ClearPointerSelection();
        return;
      }
      int outer = OuterGeometry?.HitTest(point) ?? -1;
      if (outer >= 0) { SelectPointerAction(outerActions[outer], 1); return; }
      int inner = InnerGeometry?.HitTest(point) ?? -1;
      if (inner >= 0)
      {
        var action = innerActions[inner];
        bool preview = Profile.Navigation == MenuNavigationPolicy.Concentric && OuterGeometry == null && action.HasChildren;
        SelectPointerAction(action, 0);
        if (!OwnsBinding(observed, generation)) return;
        if (preview) observed.EnterSubmenuAsync(action.Id).Forget();
        return;
      }
      hasTarget = false;
      ClearPointerSelection();
    }

    public override void Navigate(Vector2 direction, bool analog)
    {
      if (!IsBound) return;
      if (TryRouteControlNavigation(direction, analog)) { CancelSelectionReset(); return; }
      if (HandleSelectionReset(direction, analog))
      {
        if (Session.InteractionMode == MenuInteractionMode.Controller)
        { hasTarget = false; selector?.Reset(); Refresh(false); }
        return;
      }
      Session.InteractionMode = analog ? MenuInteractionMode.Controller : MenuInteractionMode.Keyboard;
      SetPointerHovered(null);
      if (!analog)
      {
        if (direction == Vector2.zero) return;
        bool hadTarget = hasTarget;
        hasTarget = true;
        if (focusedRing == 0 && OuterGeometry != null && innerActions.Count > 0)
        {
          int current = innerActions.IndexOf(Session.ParentSelected);
          int step = direction.y > 0 || direction.x < 0 ? -1 : 1;
          for (int offset = 1; offset <= innerActions.Count; offset++)
          {
            int candidate = (Math.Max(0, current) + step * offset + innerActions.Count) % innerActions.Count;
            if (!innerActions[candidate].Behavior.IsInteractive) continue;
            SelectRingAction(innerActions[candidate], 0);
            break;
          }
          return;
        }
        base.Navigate(direction, false);
        if (!hadTarget) Refresh(false);
        return;
      }
      var ring = focusedRing == 1 ? OuterGeometry : InnerGeometry;
      int selected = selector == null ? -1 : selector.Select(direction, ring);
      if (selected >= 0)
      {
        ClearPointerControl();
        var actions = focusedRing == 1 ? outerActions : innerActions;
        SelectRingAction(actions[selected], focusedRing);
      }
      else if (hasTarget)
      {
        hasTarget = false;
        Refresh(false);
      }
    }

    public override void Confirm()
    {
      if (!IsBound || TryRouteControlSubmit() || !hasTarget) return;
      if (focusedRing == 0 && OuterGeometry != null) { focusedRing = 1; Refresh(false); return; }
      var session = Session;
      var selected = session.Selected;
      if (selected == null) return;
      if (selected.HasChildren)
      {
        session.EnterSubmenuAsync(selected.Id).Forget();
        return;
      }
      if (Context.IsActivationHeld && Context.Confirmation == MenuConfirmationPolicy.ReleaseRootLeafToConfirm &&
          session.Path.Count == 0 && !submittedDuringRootHold)
      {
        if (session.IsExecuting) return;
        long generation = BindingGeneration;
        var availability = selected.Evaluate(session.Context);
        if (!OwnsBinding(session, generation) || !ReferenceEquals(session.Selected, selected) ||
            !availability.Visible || !availability.Enabled) return;
        submittedDuringRootHold = true;
      }
      session.ActivateAsync().Forget();
    }

    public override void Back()
    {
      if (!IsBound) return;
      hasTarget = true;
      selector?.Reset();
      base.Back();
    }

    public override void SwitchRing()
    {
      if (!IsBound || OuterGeometry == null) return;
      CancelSelectionReset();
      focusedRing = focusedRing == 0 ? 1 : 0;
      selector?.Reset();
      hasTarget = true;
      Refresh(false);
    }

    public override void Page(int direction)
    {
      if (IsBound && focusedRing == 0 && OuterGeometry != null) Session.GoBack();
      selector?.Reset();
      base.Page(direction);
    }

    public override void EndHold()
    {
      if (!hasTarget && !PointerControlOwnsInput && !NativeControlHasFocus) Cancel();
      base.EndHold();
    }

    public void EndLeafHold(bool pointer) => FinishLeafHold(pointer, rootOnly: false);

    public void EndRootLeafHold(bool pointer) => FinishLeafHold(pointer, rootOnly: true);

    private bool CanUseHoldAim(MenuAction action)
      => hasTarget && (focusedRing != 0 || OuterGeometry == null) && !PointerControlOwnsInput &&
        !NativeControlHasFocus && action != null && action.Behavior.IsInteractive;

    private void FinishLeafHold(bool pointer, bool rootOnly)
    {
      var session = Session;
      long generation = BindingGeneration;
      if (!OwnsBinding(session, generation)) return;
      if (rootOnly && (session.Path.Count != 0 || submittedDuringRootHold))
      {
        RetainAfterHold();
        return;
      }
      var selected = session.Selected;
      if (!CanUseHoldAim(selected) || !rootOnly && selected.HasChildren)
      {
        Cancel();
        return;
      }
      var availability = selected.Evaluate(session.Context);
      if (!OwnsBinding(session, generation)) return;
      if (!availability.Visible || !availability.Enabled || !ReferenceEquals(session.Selected, selected))
      {
        Cancel();
        return;
      }
      if (selected.HasChildren) RetainAfterHold();
      else if (pointer) EndPointerHold();
      else EndHold();
    }

    private void RetainAfterHold()
    {
      StopHold();
      Refresh(false);
    }

    public override void InvokeSecondary(int index)
    { if (hasTarget || PointerControlOwnsInput || NativeControlHasFocus) base.InvokeSecondary(index); }

    public override void BeginHold()
    {
      base.BeginHold();
      submittedDuringRootHold = false;
      hasTarget = false;
      selector?.Reset();
      Refresh(false);
    }

    public override void Unbind()
    {
      branchRequest++;
      boundsBindingGeneration++;
      bool registered = layoutCheckQueued;
      layoutCheckQueued = false; layoutPostScheduled = false; layoutSession = null;
      // During a registry callback the queue owns iteration. Leave the entry inert until
      // that pass clears it; otherwise unregister immediately on disable/replacement.
      if (registered && !CanvasUpdateRegistry.IsRebuildingLayout() && !CanvasUpdateRegistry.IsRebuildingGraphics())
        CanvasUpdateRegistry.UnRegisterCanvasElementForRebuild(this);
      contentRects.Clear();
      var retiringPrompts = actionPrompts;
      var retiringStrip = wheelStrip;
      wheelStrip = null;
      var oldTitle = wheelTitle;
      wheelTitle = null;
      activeWheel = null;
      wheelTitleTheme.Restore();
      if (oldTitle != null)
      {
        if (Application.isPlaying) Destroy(oldTitle.gameObject); else DestroyImmediate(oldTitle.gameObject);
      }
      for (int i = 0; i < graphics.Count; i++)
      {
        if (graphics[i] == null) continue;
        if (Application.isPlaying) Destroy(graphics[i].gameObject); else DestroyImmediate(graphics[i].gameObject);
      }
      graphics.Clear(); innerActions.Clear(); outerActions.Clear();
      InnerGeometry = OuterGeometry = null;
      selector = null; hasShape = false; hasTarget = true; focusedRing = 0;
      try { base.Unbind(); }
      finally
      {
        if (ReferenceEquals(actionPrompts, retiringPrompts)) actionPrompts = null;
        retiringPrompts?.Dispose();
        retiringStrip?.Dispose();
      }
    }
  }

  /// <summary>Rectangular content roots still obey the exact native wedge when wedge visuals are enabled.</summary>
  public sealed class MenuSectorHitFilter : MonoBehaviour, ICanvasRaycastFilter
  {
    private RectTransform coordinateFrame;
    private RadialSegmentGeometry geometry;
    public void Configure(RectTransform frame, RadialSegmentGeometry value) { coordinateFrame = frame; geometry = value; }
    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
      => !enabled || coordinateFrame != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(
        coordinateFrame, screenPoint, eventCamera, out var localPoint) && geometry.Contains(localPoint);
  }

  /// <summary>Whole visible wedges receive native pointer events; action execution remains in the session.</summary>
  public sealed class MenuSectorPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
  {
    private Action select, activate, exit;
    private Action<Vector2> exitAt;
    public void Configure(Action selection, Action activation, Action pointerExit = null, Action<Vector2> pointerExited = null)
    { select = selection; activate = activation; exit = pointerExit; exitAt = pointerExited; }
    public void OnPointerEnter(PointerEventData eventData) => select?.Invoke();
    public void OnPointerExit(PointerEventData eventData)
    { if (exitAt != null) exitAt(eventData.position); else exit?.Invoke(); }
    public void OnPointerClick(PointerEventData eventData)
    { if (eventData.button == PointerEventData.InputButton.Left) activate?.Invoke(); }
  }
}
