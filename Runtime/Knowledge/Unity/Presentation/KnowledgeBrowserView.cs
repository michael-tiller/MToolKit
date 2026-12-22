using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.AssetLoader.Interfaces;
using MToolKit.Runtime.Input.Config;
using MToolKit.Runtime.Navigation.Views;
using MToolKit.Theme;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using VContainer;

namespace MToolKit.Knowledge.Unity.Presentation
{
  [RequireComponent(typeof(RectTransform))]
  public sealed class KnowledgeBrowserView : View
  {
    public const int ResultsPerPage = 24;
    private const int ContentPadding = 10;

    [SerializeField] private GamepadIconsData gamepadIcons = null;
    [SerializeField] private string bodyTypeset = "body";
    [SerializeField] private string headingTypeset = "heading";
    [SerializeField] private string[] categoryOrder = Array.Empty<string>();
    [SerializeField, Min(.1f)] private float textScale = 1;
    [SerializeField] private float[] textScaleSteps = { 1, 1.25f, 1.5f, 1.75f, 2, 2.5f, 3 };

    private readonly KnowledgeBrowserHistory history = new();
    private readonly List<Selectable> topControls = new();
    private readonly List<Selectable> bodyControls = new();
    private readonly List<Selectable> scrollControls = new();
    private readonly HashSet<string> categoryPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RectTransform> sectionAnchors = new(StringComparer.Ordinal);

    private KnowledgeRuntime runtime;
    private IRuntimeAssetService assets;
    private IThemeService theme;
    private KnowledgeCollection[] collections;
    private KnowledgeRendererRegistry renderers;
    private KnowledgeSearchIndex searchIndex;
    private IDisposable themeSubscription;
    private KnowledgeRenderScope presentation;
    private Image panel;
    private ScrollRect scroll;
    private RectTransform content;
    private RectTransform toolbar;
    private RectTransform compactToolbar;
    private RectTransform breadcrumbRoot;
    private TextMeshProUGUI pageTitle;
    private Button backButton;
    private Button forwardButton;
    private Button indexButton;
    private Button scaleButton;
    private Button upButton;
    private Button downButton;
    private TMP_InputField search;
    private Image backGlyph;
    private Func<UniTask> pop;
    private GameObject origin;
    private string deviceLayout;
    private IKnowledgeBrowsePlacementProvider browsePlacement;
    private IKnowledgeEntryPresentation entryPresentation;
    private bool refreshQueued;
    private bool accessCategoriesDirty;
    private bool attached;
    private bool restoringFocus;
    private bool rendering;
    private float lastWidth;

    [Inject]
    internal void Construct(KnowledgeRuntime knowledge,
      IEnumerable<KnowledgeCollection> availableCollections, IEnumerable<IKnowledgeSectionRenderer> extensions,
      IObjectResolver resolver, IEnumerable<IKnowledgeDynamicResolver> dynamicResolvers)
    {
      runtime = knowledge;
      if (resolver.TryResolve(out KnowledgePresentationAssets media)) assets = media.Service;
      else resolver.TryResolve(out assets);
      collections = availableCollections.OrderBy(collection => collection.Id).ToArray();
      renderers = new KnowledgeRendererRegistry(extensions, dynamicResolvers);
      resolver.TryResolve(out theme);
      resolver.TryResolve(out entryPresentation);
      resolver.TryResolve(out browsePlacement);
    }

    /// <summary>Apply the host's available text scale. The default toolbar also offers size steps.</summary>
    public void SetTextScale(float scale)
    {
      if (scale <= 0 || float.IsNaN(scale) || float.IsInfinity(scale))
        throw new ArgumentOutOfRangeException(nameof(scale));
      if (Mathf.Approximately(textScale, scale)) return;
      textScale = scale;
      if (attached) Refresh();
    }

    internal float TextScale => textScale;
    internal IRuntimeAssetService Assets => assets;
    internal string Locale => runtime.Locale;
    internal string TargetSection => history.Route.Page == KnowledgePage.Entry ? history.Route.Target : null;

    internal float ContentWidth => Mathf.Max(0, scroll.viewport.rect.width - 2 * ContentPadding);

    internal void Attach(KnowledgeRoute route, GameObject focusOrigin, Func<UniTask> close)
    {
      if (runtime == null) throw new InvalidOperationException("The Knowledge browser requires DI.");
      origin = focusOrigin;
      pop = close;
      history.Reset(route);
      attached = true;
      BuildLayout();
      UpdateCatalog();
      runtime.CatalogChanged += OnCatalogChanged;
      runtime.Access.Changed += OnAccessChanged;
      runtime.Disposed += OnRuntimeDisposed;
      runtime.State.Changed += OnStateChanged;
      if (theme != null) themeSubscription = theme.OnThemeUpdated.Subscribe(_ => QueueRefresh());
      if (gamepadIcons != null) InputSystem.onActionChange += OnInputActionChange;
      Render(history.Scroll, null, anchorSection: true);
      entryPresentation?.PreparePanel(panel.rectTransform);
    }

    internal void Open(KnowledgeRoute route)
    {
      if (!history.Open(route, scroll.verticalNormalizedPosition, CurrentFocusName())) return;
      Render(history.Scroll, null, anchorSection: true);
    }

    private void OpenIndex()
    {
      if (history.Route.Page != KnowledgePage.Index)
      {
        Open(KnowledgeRoute.Index);
        return;
      }
      history.Query = string.Empty;
      history.ResultPage = 0;
      Render(1, null);
    }

    public override void Hide()
    {
      Detach();
      base.Hide();
    }

    private void OnDestroy() => Detach();

    private void OnRectTransformDimensionsChange()
    {
      if (!attached || rendering || scroll == null || Mathf.Approximately(lastWidth, ((RectTransform)transform).rect.width))
        return;
      QueueRefresh();
    }

    private void OnRuntimeDisposed()
    {
      Detach();
      if (pop != null && isActiveAndEnabled) pop().Forget(Debug.LogException);
    }

    private void Detach()
    {
      if (!attached) return;
      attached = false;
      runtime.CatalogChanged -= OnCatalogChanged;
      runtime.Access.Changed -= OnAccessChanged;
      runtime.Disposed -= OnRuntimeDisposed;
      runtime.State.Changed -= OnStateChanged;
      themeSubscription?.Dispose();
      InputSystem.onActionChange -= OnInputActionChange;
      searchIndex?.Dispose();
      ResetPresentation();
      RestoreFocusAsync(origin).Forget();
    }

    private void OnCatalogChanged()
    {
      ResetPresentation();
      UpdateCatalog();
      QueueRefresh();
    }

    private void OnAccessChanged(IReadOnlyList<KnowledgeId> changed)
    {
      accessCategoriesDirty = true;
      QueueRefresh();
    }

    private void OnStateChanged(KnowledgeChange change)
    {
      if (change.Kind == KnowledgeChangeKind.Read && history.Route.Page == KnowledgePage.Entry)
      {
        if (change.EntryId == history.Route.Id)
        {
          var markRead = content.Find("read:" + change.EntryId);
          if (markRead != null)
          {
            markRead.gameObject.SetActive(false);
            Destroy(markRead.gameObject);
            RefreshRendererLayout();
          }
        }
        return;
      }

      if (change.Kind == KnowledgeChangeKind.Restored || change.Kind == KnowledgeChangeKind.Discovered ||
          change.Kind == KnowledgeChangeKind.Revealed)
        accessCategoriesDirty = true;

      QueueRefresh();
    }

    private void QueueRefresh()
    {
      if (!attached || refreshQueued) return;
      refreshQueued = true;
      RefreshLaterAsync().Forget(Debug.LogException);
    }

    private async UniTask RefreshLaterAsync()
    {
      await UniTask.Yield();
      refreshQueued = false;
      if (attached) Refresh();
    }

    private void Refresh()
    {
      string focus = CurrentFocusName();
      if (accessCategoriesDirty)
      {
        accessCategoriesDirty = false;
        RefreshCategories();
        const string entryPrefix = "entry:";
        if (focus != null && focus.StartsWith(entryPrefix, StringComparison.Ordinal))
        {
          var selected = runtime.Catalog.FindForBrowse(new KnowledgeId(focus.Substring(entryPrefix.Length)), runtime.State).Entry;
          if (selected != null) focus = entryPrefix + selected.Id;
        }
      }
      Render(scroll.verticalNormalizedPosition, focus);
    }

    private void UpdateCatalog()
    {
      searchIndex?.Dispose();
      searchIndex = runtime.IsReady
        ? new KnowledgeSearchIndex(runtime.Catalog, runtime.State, CategoryName,
          browsePlacement == null ? null : browsePlacement.GetPaths)
        : null;
      RefreshCategories();
    }

    private void RefreshCategories()
    {
      categoryPaths.Clear();
      if (searchIndex == null) return;
      foreach (var category in searchIndex.GetCategories()) AddCategoryPath(category);
    }

    private void AddCategoryPath(string path)
    {
      while (categoryPaths.Add(path))
      {
        int delimiter = path.LastIndexOf('/');
        if (delimiter < 0) break;
        path = path.Substring(0, delimiter);
      }
    }

    private async UniTask GoBackAsync()
    {
      if (history.TryBack(scroll.verticalNormalizedPosition, CurrentFocusName()))
      {
        Render(history.Scroll, history.Focus);
        return;
      }

      if (!attached) return;
      await pop();
    }

    private void GoForward()
    {
      if (!history.TryForward(scroll.verticalNormalizedPosition, CurrentFocusName())) return;
      Render(history.Scroll, history.Focus);
    }

    private static async UniTask RestoreFocusAsync(GameObject selected)
    {
      await UniTask.Yield();
      if (selected != null && selected.activeInHierarchy && EventSystem.current != null)
        EventSystem.current.SetSelectedGameObject(selected);
    }

    private void Render(float scrollPosition, string focus, bool anchorSection = false)
    {
      if (rendering) return;
      rendering = true;
      try { RenderBody(scrollPosition, focus, anchorSection); }
      finally { rendering = false; }
    }

    private void RenderBody(float scrollPosition, string focus, bool anchorSection)
    {
      ResetPresentation();
      presentation = new KnowledgeRenderScope();
      ClearChildren(content);
      ClearChildren(breadcrumbRoot);
      breadcrumbRoot.gameObject.SetActive(false);

      bodyControls.Clear();
      sectionAnchors.Clear();
      var route = history.Route;
      bool popup = route.ReadingMode == KnowledgeReadingMode.InformationPopup;
      panel.rectTransform.anchorMin = popup ? new Vector2(.1f, .06f) : Vector2.zero;
      panel.rectTransform.anchorMax = popup ? new Vector2(.9f, .94f) : Vector2.one;
      search.gameObject.SetActive(route.Page == KnowledgePage.Index || route.Page == KnowledgePage.Category ||
        route.Page == KnowledgePage.All);
      search.SetTextWithoutNotify(history.Query);
      RefreshChrome();
      UnityEngine.Canvas.ForceUpdateCanvases();

      ApplyToolbarLayout();
      lastWidth = ((RectTransform)transform).rect.width;
      var context = new KnowledgeRenderContext(this, content, presentation, default);
      if (!runtime.IsReady)
      {
        Title(Localize("knowledge.title", "Knowledge"));
        context.Text(Localize("knowledge.waiting", "Knowledge is loading."));
      }
      else
      {
        RenderBreadcrumbs(route, context);
        switch (route.Page)
        {
          case KnowledgePage.Entry:
            RenderEntry(route, context, anchorSection);
            break;
          case KnowledgePage.Collection:
            RenderCollection(route.Id, context);
            break;
          case KnowledgePage.Category:
          case KnowledgePage.Index:
          case KnowledgePage.All:
            RenderIndex(route, context);
            break;
        }
      }

      UnityEngine.Canvas.ForceUpdateCanvases();
      LayoutRebuilder.ForceRebuildLayoutImmediate(content);
      scroll.verticalNormalizedPosition = scrollPosition;
      if (anchorSection && route.Target != null && sectionAnchors.TryGetValue(route.Target, out var anchor) &&
          anchor.gameObject.activeInHierarchy)
      {
        ScrollTo(anchor);
        var targetControl = anchor.GetComponentsInChildren<Selectable>(false).FirstOrDefault(control => control.IsInteractable());
        if (targetControl != null) focus = FocusName(targetControl.transform);
      }

      ConfigureFocus(focus);
    }

    private static void ClearChildren(RectTransform root)
    {
      for (int i = root.childCount - 1; i >= 0; i--)
      {
        GameObject child = root.GetChild(i).gameObject;
        child.SetActive(false);
        Destroy(child);
      }
    }

    private void RenderBreadcrumbs(KnowledgeRoute route, KnowledgeRenderContext context)
    {
      if (route.Page == KnowledgePage.Index || route.ReadingMode != KnowledgeReadingMode.Continuous) return;
      string path = null;
      if (route.Page == KnowledgePage.Entry)
      {
        var placements = searchIndex.GetBrowsePaths(route.Id);
        path = route.BrowsePath != null && placements.Contains(route.BrowsePath, StringComparer.Ordinal)
          ? route.BrowsePath : placements.FirstOrDefault();
        if (path == null && TryGetVisibleEntry(route.Id, out var entry) &&
            categoryPaths.Contains(entry.Category))
          path = entry.Category;
      }
      if (route.Page == KnowledgePage.Category && categoryPaths.Contains(route.Target))
      {
        int slash = route.Target.LastIndexOf('/');
        if (slash >= 0) path = route.Target.Substring(0, slash);
      }

      var segments = path?.Split('/') ?? Array.Empty<string>();
      bool fits = context.AvailableWidth >= 152 * context.TextScale * (segments.Length + 1);
      breadcrumbRoot.gameObject.SetActive(fits);
      var breadcrumbs = fits
        ? new KnowledgeRenderContext(this, breadcrumbRoot, presentation, default)
        : context.Column("Breadcrumbs");
      breadcrumbs.Button("breadcrumb:index", Localize("knowledge.title", "Knowledge"), OpenIndex);
      string ancestor = string.Empty;
      foreach (var segment in segments)
      {
        ancestor = ancestor.Length == 0 ? segment : ancestor + "/" + segment;
        string destination = ancestor;
        breadcrumbs.Button("breadcrumb:" + destination, CategoryName(destination),
          () => Open(KnowledgeRoute.Category(destination)));
      }
    }

    private void RenderIndex(KnowledgeRoute route, KnowledgeRenderContext context)
    {
      string category = route.Target;
      if (category != null && !categoryPaths.Contains(category))
      {
        ShowUnavailable(context);
        return;
      }

      bool browsing = string.IsNullOrWhiteSpace(history.Query);
      bool sectionsOnly = route.Page == KnowledgePage.Index && browsing;
      bool all = route.Page == KnowledgePage.All;
      Title(all ? Localize("knowledge.all-entries", "All entries") :
        category == null ? Localize("knowledge.title", "Knowledge") : CategoryName(category));
      var children = browsing && !all ? ChildCategories(category) : Array.Empty<string>();
      var visibleCollections = sectionsOnly
        ? collections.Where(collection => collection.GetProgress(runtime.Catalog, runtime.State).Total > 0).ToArray()
        : Array.Empty<KnowledgeCollection>();
      int leadingRows = children.Length + visibleCollections.Length;
      int offset = Math.Max(0, history.ResultPage) * ResultsPerPage;
      var results = ResultsAt(offset);
      int count = leadingRows + results.Total;
      int clampedOffset = GetResultOffset(history.ResultPage, count);
      if (offset != clampedOffset)
      {
        offset = clampedOffset;
        history.ResultPage = offset / ResultsPerPage;
        results = ResultsAt(offset);
      }

      if (results.Undiscovered > 0)
        context.Text($"{results.Total - results.Undiscovered} {Localize("knowledge.known", "known")} · " +
          $"{results.Undiscovered} {Localize("knowledge.undiscovered", "undiscovered")}", KnowledgeTextStyle.Secondary);

      int remaining = ResultsPerPage;
      for (int i = offset; i < leadingRows && remaining > 0; i++, remaining--)
      {
        if (i < children.Length)
        {
          var path = children[i];
          AddButton("category:" + path, CategoryName(path) + "  ›", () => Open(KnowledgeRoute.Category(path)));
        }
        else
        {
          var collection = visibleCollections[i - children.Length];
          AddButton("collection:" + collection.Id, CollectionName(collection) + "  ›",
            () => Open(KnowledgeRoute.Collection(collection.Id)));
        }
      }

      if (results.Entries != null)
        foreach (var entry in results.Entries.Take(remaining)) AddEntryLink(entry, category);
      if (sectionsOnly)
        AddButton("all-entries", Localize("knowledge.all-entries", "All entries"), () => Open(KnowledgeRoute.All));
      else if (count == 0)
        context.Text(Localize("knowledge.no-results", "No matching entries."));
      AddPager(count, offset, page =>
      {
        history.ResultPage = page;
        Render(1, null);
      }, "results");

      KnowledgeSearchResult ResultsAt(int position)
      {
        if (sectionsOnly) return default;
        int skip = Math.Max(0, position - leadingRows);
        return browsing && category != null
          ? searchIndex.ListDirect(category, skip, ResultsPerPage)
          : searchIndex.Search(history.Query, category, skip, ResultsPerPage);
      }
    }

    private void RenderCollection(KnowledgeId id, KnowledgeRenderContext context)
    {
      var collection = collections.FirstOrDefault(item => item.Id == id);
      if (collection == null)
      {
        ShowUnavailable(context);
        return;
      }

      var progress = collection.GetProgress(runtime.Catalog, runtime.State);
      if (progress.Total == 0)
      {
        ShowUnavailable(context);
        return;
      }

      Title(CollectionName(collection));
      context.Text($"{progress.Discovered} / {progress.Total} {Localize("knowledge.discovered", "discovered")}");
      if (progress.Undiscovered > 0)
        context.Text($"{progress.Undiscovered} {Localize("knowledge.undiscovered", "undiscovered")}", KnowledgeTextStyle.Secondary);
      int offset = GetResultOffset(history.ResultPage, progress.Available.Count);
      foreach (var entry in progress.Available.Skip(offset).Take(ResultsPerPage)) AddEntryLink(entry);
      AddPager(progress.Available.Count, offset, page =>
      {
        history.ResultPage = page;
        Render(1, null);
      }, "collection");
    }

    private void RenderEntry(KnowledgeRoute route, KnowledgeRenderContext context, bool anchorSection)
    {
      var lookup = runtime.Catalog.FindForBrowse(route.Id, runtime.State);
      var entry = lookup.Entry;
      if (lookup.Availability != KnowledgeAvailability.Available)
      {
        if (lookup.Availability == KnowledgeAvailability.Undiscovered)
        {
          Title(entry?.Title ?? Localize("knowledge.undiscovered-title", "Undiscovered"));
          entryPresentation?.RenderUndiscovered(context);
          if (entry != null)
            context.Text(CategoryName(entry.Category), KnowledgeTextStyle.Secondary);
          context.Text(entry?.Summary ?? Localize("knowledge.undiscovered-entry", "Discover this entry to read it."));
        }
        else
        {
          ShowUnavailable(context);
        }
        return;
      }

      context = new KnowledgeRenderContext(this, context.Root, presentation, entry.Id);
      Title(entry.Title);
      bool informational = KnowledgeReading.IsInformational(route.ReadingMode);
      bool paginated = KnowledgeReading.IsPaginated(route.ReadingMode);
      int page = KnowledgeReading.ResolvePage(entry.Sections, history.ResultPage, anchorSection ? route.Target : null);
      if (paginated) history.ResultPage = page;
      if (informational)
        AddButton("reader:skip", Localize("knowledge.reader.skip", "Skip"), () => GoBackAsync().Forget(Debug.LogException));
      var cover = informational || paginated ? null :
        entry.Sections.FirstOrDefault(section => section.Id == "cover" && section.Kind == "media");
      if (!informational && !paginated)
      {
        if (cover != null) RenderEntrySection(entry, cover, context);
        else entryPresentation?.RenderHeader(entry, context);
      }
      if (!paginated || page == 0)
      {
        context.Text(CategoryName(entry.Category), KnowledgeTextStyle.Secondary);
        if (!string.IsNullOrWhiteSpace(entry.Summary)) context.Text(entry.Summary);
      }

      if (route.Target != null && !entry.Sections.Any(section => section.Id == route.Target))
        context.Text(Localize("knowledge.section-unavailable", "This section is unavailable."));
      IEnumerable<KnowledgeSection> visible = paginated ? entry.Sections.Skip(page).Take(1) : entry.Sections;
      foreach (var section in visible)
        if (section != cover) RenderEntrySection(entry, section, context, !informational && !paginated);

      if (paginated) RenderReaderPaging(page, entry.Sections.Count);
      if (informational)
        AddButton("reader:done", Localize("knowledge.reader.done", "Done"), () => GoBackAsync().Forget(Debug.LogException));
      else if (!runtime.State.IsRead(entry.Id))
        AddButton("read:" + entry.Id, Localize("knowledge.mark-read", "Mark as read"),
          () => runtime.State.MarkRead(entry.Id));
      if (!informational && !paginated) RenderRelationships(entry.Id, context);
    }

    private void RenderEntrySection(KnowledgeEntry entry, KnowledgeSection section, KnowledgeRenderContext context,
      bool allowPresentationOverride = false)
    {
      var sectionScope = new KnowledgeRenderScope();
      context.Own(sectionScope);
      var sectionRoot = KnowledgeBrowserControls.Column(content, "section:" + section.Id, 0, 6);
      if (!sectionAnchors.ContainsKey(section.Id)) sectionAnchors.Add(section.Id, sectionRoot);
      var sectionContext = new KnowledgeRenderContext(this, sectionRoot, sectionScope, entry.Id);
      try
      {
        if (allowPresentationOverride && entryPresentation?.TryRenderSection(entry, section, sectionContext) == true)
          return;
        if (renderers.TryGet(section.Kind, out var renderer)) renderer.Render(section, sectionContext);
        else if (!string.IsNullOrWhiteSpace(section.Content)) sectionContext.Text(section.Content);
      }
      catch (Exception error)
      {
        sectionScope.Dispose();
        sectionRoot.gameObject.SetActive(false);
        context.Text(Localize("knowledge.section-unavailable", "This section is unavailable."), KnowledgeTextStyle.Secondary);
        Debug.LogWarning($"Knowledge renderer for '{entry.Id}#{section.Id}' failed: {error.Message}");
      }
    }

    private void RenderReaderPaging(int page, int count)
    {
      if (count <= 1) return;
      if (page > 0)
        AddButton("reader:previous", Localize("knowledge.previous-page", "Previous page"), () => TurnPage(page - 1));
      AddText($"{page + 1} / {count}", KnowledgeTextStyle.Secondary);
      if (page + 1 < count)
        AddButton("reader:next", Localize("knowledge.next-page", "Next page"), () => TurnPage(page + 1));
    }

    private void TurnPage(int page)
    {
      history.ResultPage = page;
      Render(1, CurrentFocusName());
    }

    private void RenderRelationships(KnowledgeId id, KnowledgeRenderContext context)
    {
      var catalog = runtime.Catalog;
      var state = runtime.State;
      var related = catalog.GetOutgoing(id, state)
        .Select(edge => (Incoming: false, edge.Type, Other: edge.Target))
        .Concat(catalog.GetIncoming(id, state).Select(edge => (Incoming: true, edge.Type, Other: edge.Source)))
        .OrderBy(edge => edge.Incoming).ThenBy(edge => edge.Type, StringComparer.Ordinal)
        .ThenBy(edge => edge.Other).ToArray();
      var undiscovered = catalog.GetUndiscoveredRelationships(id, state);
      if (related.Length == 0 && undiscovered.Count == 0) return;
      context.Text(Localize("knowledge.related", "Related entries"), KnowledgeTextStyle.Heading);
      int offset = GetResultOffset(history.RelationshipPage, related.Length);
      foreach (var group in related.Skip(offset).Take(ResultsPerPage).GroupBy(edge => (edge.Incoming, edge.Type)))
      {
        context.Text(RelationshipLabel(group.Key.Incoming, group.Key.Type), KnowledgeTextStyle.Secondary);
        var groupContext = context.Column($"relationships:{group.Key.Incoming}:{group.Key.Type}");
        if (entryPresentation != null)
        {
          var targets = group.Select(edge => TryGetVisibleEntry(edge.Other, out var entry) ? entry : null)
            .Where(entry => entry != null).ToArray();
          if (entryPresentation.TryRenderRelationships(group.Key.Type, group.Key.Incoming, targets, groupContext))
            continue;
        }
        foreach (var edge in group) groupContext.Link(new KnowledgeReference(edge.Other));
      }

      foreach (var group in undiscovered)
        context.Text($"{RelationshipLabel(group.Incoming, group.Type)} · {group.Count} " +
          Localize("knowledge.undiscovered", "undiscovered"), KnowledgeTextStyle.Secondary);

      AddPager(related.Length, offset, page =>
      {
        history.RelationshipPage = page;
        Refresh();
      }, "relationships");
    }

    private string RelationshipLabel(bool incoming, string type)
    {
      string direction = incoming ? "incoming" : "outgoing";
      string defaultLabel = $"{Localize("knowledge." + direction, incoming ? "Incoming" : "Outgoing")} · {type.Replace('-', ' ')}";
      return Localize($"knowledge.relationship.{direction}.{type}", defaultLabel);
    }

    private void AddPager(int count, int offset, Action<int> changePage, string context)
    {
      if (count <= ResultsPerPage) return;
      int page = offset / ResultsPerPage;
      if (page > 0)
        AddButton(context + ":previous", Localize("knowledge.previous-page", "Previous page"), () => changePage(page - 1));
      AddText($"{offset + 1}–{Math.Min(offset + ResultsPerPage, count)} / {count}", KnowledgeTextStyle.Secondary);
      if (offset + ResultsPerPage < count)
        AddButton(context + ":next", Localize("knowledge.next-page", "Next page"), () => changePage(page + 1));
    }

    internal static int GetResultOffset(int page, int count) =>
      Mathf.Clamp(page, 0, Math.Max(0, (count - 1) / ResultsPerPage)) * ResultsPerPage;

    private string[] ChildCategories(string category)
    {
      string prefix = category == null ? string.Empty : category + "/";
      return categoryPaths.Where(path => path.StartsWith(prefix, StringComparison.Ordinal) &&
          path.Length > prefix.Length && path.IndexOf('/', prefix.Length) < 0)
        .OrderBy(path =>
        {
          int position = Array.IndexOf(categoryOrder, path);
          return position < 0 ? int.MaxValue : position;
        })
        .ThenBy(CategoryName, StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal)
        .ToArray();
    }

    private string CategoryName(string category)
    {
      string label = category.Substring(category.LastIndexOf('/') + 1).Replace('-', ' ');
      label = char.ToUpperInvariant(label[0]) + label.Substring(1);
      return Localize("knowledge.category." + category, label);
    }

    private string CollectionName(KnowledgeCollection collection) =>
      Localize("knowledge.collection." + collection.Id, collection.Title);

    private void ShowUnavailable(KnowledgeRenderContext context)
    {
      Title(Localize("knowledge.unavailable", "Knowledge unavailable"));
      context.Text(Localize("knowledge.unavailable-description", "This content is unavailable."));
    }

    private void AddEntryLink(KnowledgeEntry entry, string fromCategory = null)
    {
      bool locked = runtime.Catalog.FindForBrowse(entry.Id, runtime.State).Availability == KnowledgeAvailability.Undiscovered;
      string indicator = locked ? $"  ·  {Localize("knowledge.locked", "Locked")}" :
        runtime.State.IsRead(entry.Id) ? string.Empty : $"  ·  {Localize("knowledge.unread", "Unread")}";
      var paths = searchIndex.GetBrowsePaths(entry.Id);
      string path = paths.FirstOrDefault(candidate => candidate == fromCategory) ??
        paths.FirstOrDefault(candidate => fromCategory != null &&
          candidate.StartsWith(fromCategory + "/", StringComparison.Ordinal));
      AddButton("entry:" + entry.Id, entry.Title + indicator,
        () => Open(KnowledgeRoute.Entry(entry.Id, browsePath: path)));
    }

    internal bool TryGetVisibleEntry(KnowledgeId id, out KnowledgeEntry entry)
    {
      entry = runtime.IsReady ? runtime.Catalog.Find(id, runtime.State).Entry : null;
      return entry != null;
    }

    internal void OpenReference(KnowledgeReference reference) =>
      Open(KnowledgeRoute.Entry(reference.EntryId, reference.SectionId));

    internal string Localize(string key, string fallback) => runtime.Localize(key, fallback);

    internal void AddText(string styledText, KnowledgeTextStyle style) =>
      ApplyText(KnowledgeBrowserControls.Create<TextMeshProUGUI>(content, "Text"), styledText, style);

    internal void RefreshRendererLayout(string previousFocus = null)
    {
      if (!attached || rendering) return;
      var focus = previousFocus ?? CurrentFocusName();
      float scrollPosition = scroll.verticalNormalizedPosition;
      UnityEngine.Canvas.ForceUpdateCanvases();
      LayoutRebuilder.ForceRebuildLayoutImmediate(content);
      scroll.verticalNormalizedPosition = scrollPosition;
      ConfigureFocus(focus);
    }

    internal string CurrentFocusName()
    {
      var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
      return selected == null ? null : FocusName(selected.transform);
    }

    internal int GetRendererPage(Transform region) => history.GetRendererPage(FocusName(region));

    internal void SetRendererPage(Transform region, int page) => history.SetRendererPage(FocusName(region), page);

    internal void RegisterSectionAnchor(string sectionId, RectTransform root) => sectionAnchors[sectionId] = root;

    private string FocusName(Transform current)
    {
      string name = current.name;
      if (content == null || !current.IsChildOf(content)) return name;
      for (var parent = current.parent; parent != content && parent != null; parent = parent.parent)
        name = $"{parent.name}/{name}";
      return name;
    }

    private void ResetPresentation()
    {
      presentation?.Dispose();
      presentation = null;
    }

    private void BuildLayout()
    {
      var root = (RectTransform)transform;
      KnowledgeBrowserControls.Stretch(root);
      panel = KnowledgeBrowserControls.Create<Image>(root, "Knowledge Panel");
      KnowledgeBrowserControls.Stretch(panel.rectTransform);
      var column = KnowledgeBrowserControls.Column(panel.rectTransform, "Knowledge Browser", 14, 9);
      KnowledgeBrowserControls.Stretch(column);

      toolbar = KnowledgeBrowserControls.Row(column, "Navigation");
      compactToolbar = KnowledgeBrowserControls.Row(column, "Additional navigation");
      compactToolbar.gameObject.SetActive(false);
      backButton = KnowledgeBrowserControls.Button(toolbar, "back", () => GoBackAsync().Forget(Debug.LogException));
      forwardButton = KnowledgeBrowserControls.Button(toolbar, "forward", GoForward);
      indexButton = KnowledgeBrowserControls.Button(toolbar, "index", OpenIndex);
      scaleButton = KnowledgeBrowserControls.Button(toolbar, "text-size", CycleTextScale);
      topControls.AddRange(new Selectable[] { backButton, forwardButton, indexButton, scaleButton });

      backGlyph = KnowledgeBrowserControls.Create<Image>(backButton.transform, "Cancel glyph");
      backGlyph.raycastTarget = false;
      backGlyph.preserveAspect = true;
      backGlyph.rectTransform.anchorMin = new Vector2(0, .5f);
      backGlyph.rectTransform.anchorMax = new Vector2(0, .5f);
      backGlyph.rectTransform.anchoredPosition = new Vector2(16, 0);
      backGlyph.rectTransform.sizeDelta = new Vector2(20, 20);
      backGlyph.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
      backGlyph.gameObject.SetActive(false);

      pageTitle = KnowledgeBrowserControls.Create<TextMeshProUGUI>(column, "Page title");
      breadcrumbRoot = KnowledgeBrowserControls.Row(column, "Breadcrumbs");
      breadcrumbRoot.gameObject.SetActive(false);
      search = KnowledgeBrowserControls.SearchField(column, value =>
      {
        history.Query = value;
        history.ResultPage = 0;
        Render(1, search.name);
      });

      scroll = KnowledgeBrowserControls.Create<ScrollRect>(column, "Scrollable Knowledge");
      var scrollLayout = scroll.gameObject.AddComponent<LayoutElement>();
      scrollLayout.flexibleHeight = 1;
      scroll.horizontal = false;
      scroll.movementType = ScrollRect.MovementType.Clamped;
      var viewport = KnowledgeBrowserControls.Create<RectMask2D>(scroll.transform, "Viewport");
      scroll.viewport = viewport.rectTransform;
      KnowledgeBrowserControls.Stretch(viewport.rectTransform);
      // A transparent graphic lets touch drag and wheel scrolling reach ScrollRect.
      var hitTarget = viewport.gameObject.AddComponent<Image>();
      hitTarget.color = Color.clear;
      content = KnowledgeBrowserControls.Column(viewport.rectTransform, "Content", ContentPadding, 9);
      content.anchorMin = new Vector2(0, 1);
      content.anchorMax = new Vector2(1, 1);
      content.pivot = new Vector2(.5f, 1);
      content.anchoredPosition = Vector2.zero;
      content.sizeDelta = Vector2.zero;
      content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
      scroll.content = content;

      var footer = KnowledgeBrowserControls.Row(column, "Scrolling");
      upButton = KnowledgeBrowserControls.Button(footer, "scroll-up", () => ScrollBy(.65f));
      downButton = KnowledgeBrowserControls.Button(footer, "scroll-down", () => ScrollBy(-.65f));
      scrollControls.AddRange(new Selectable[] { upButton, downButton });
    }

    private void ApplyToolbarLayout()
    {
      bool compact = toolbar.rect.width < 240 * textScale;
      var destination = compact ? compactToolbar : toolbar;
      if (indexButton.transform.parent == destination) return;

      compactToolbar.gameObject.SetActive(compact);
      indexButton.transform.SetParent(destination, false);
      scaleButton.transform.SetParent(destination, false);
      UnityEngine.Canvas.ForceUpdateCanvases();
    }

    private void RefreshChrome()
    {
      panel.color = Swatch("panel", new Color32(22, 29, 40, 255));
      StyleButton(backButton, Localize("knowledge.back", "Back"));
      StyleButton(forwardButton, Localize("knowledge.forward", "Forward"));
      StyleButton(indexButton, Localize("knowledge.index", "Index"));
      StyleButton(scaleButton, Localize("knowledge.text-size", "Text size"));
      StyleButton(upButton, Localize("knowledge.scroll-up", "Scroll up"));
      StyleButton(downButton, Localize("knowledge.scroll-down", "Scroll down"));
      forwardButton.interactable = history.CanForward;
      ApplyText(search.textComponent, history.Query, KnowledgeTextStyle.Body);
      ApplyText((TextMeshProUGUI)search.placeholder,
        KnowledgeMarkdown.Escape(Localize("knowledge.search", "Search knowledge")), KnowledgeTextStyle.Secondary);
      search.GetComponent<LayoutElement>().minHeight = 44 * textScale;
      RefreshGlyph(deviceLayout);
    }

    private void CycleTextScale()
    {
      if (textScaleSteps == null || textScaleSteps.Length == 0) return;
      var available = textScaleSteps.Where(scale => scale > 0 && !float.IsInfinity(scale)).OrderBy(scale => scale).ToArray();
      if (available.Length == 0) return;
      float next = available.FirstOrDefault(scale => scale > textScale);
      SetTextScale(next > 0 ? next : available[0]);
    }

    private void OnInputActionChange(object value, InputActionChange change)
    {
      if (change != InputActionChange.ActionPerformed || !(value is InputAction action)) return;
      var layout = action.activeControl?.device is Gamepad gamepad ? gamepad.layout : null;
      if (layout != deviceLayout) RefreshGlyph(layout);
    }

    private void RefreshGlyph(string layout)
    {
      deviceLayout = layout;
      Sprite sprite = gamepadIcons != null && layout != null ? gamepadIcons.GetIcon(layout, "buttonEast") : null;
      backGlyph.sprite = sprite;
      backGlyph.gameObject.SetActive(sprite != null);
      var label = backButton.GetComponentInChildren<TextMeshProUGUI>();
      label.margin = sprite == null ? new Vector4(6, 4, 6, 4) : new Vector4(29, 4, 6, 4);
    }

    private void Title(string value) => ApplyText(pageTitle, KnowledgeMarkdown.Escape(value), KnowledgeTextStyle.Heading);

    private void AddButton(string key, string label, Action action)
    {
      var button = KnowledgeBrowserControls.Button(content, key, action);
      StyleButton(button, label);
    }

    internal void StyleButton(Button button, string value)
    {
      var label = button.GetComponentInChildren<TextMeshProUGUI>();
      ApplyText(label, KnowledgeMarkdown.Escape(value), KnowledgeTextStyle.Body);
      label.margin = new Vector4(6, 4, 6, 4);
      button.GetComponent<LayoutElement>().minHeight = 40 * textScale;
      Color normal = Swatch("surface", new Color32(41, 57, 75, 255));
      var colors = button.colors;
      colors.normalColor = normal;
      colors.selectedColor = Swatch("focus", new Color32(22, 101, 121, 255));
      colors.highlightedColor = colors.selectedColor;
      colors.pressedColor = Swatch("pressed", new Color32(17, 77, 93, 255));
      colors.disabledColor = Swatch("surface", new Color32(33, 41, 53, 255));
      button.colors = colors;
    }

    private Color Swatch(string key, Color fallback)
    {
      var swatches = theme?.Current?.SwatchRegistry;
      var swatch = swatches?.Swatches != null ? swatches.GetSwatch("knowledge-" + key) : null;
      return swatch != null ? (Color)swatch : fallback;
    }

    internal void ApplyText(TMP_Text label, string text, KnowledgeTextStyle style)
    {
      label.text = text;
      label.raycastTarget = false;
      label.color = style == KnowledgeTextStyle.Secondary
        ? Swatch("secondary-text", new Color32(181, 211, 234, 255))
        : Swatch("text", new Color32(242, 246, 250, 255));
      var registry = theme?.Current?.TypesetStyleRegistry;
      var typeset = registry?.Typesets != null
        ? registry.GetTypeset(style == KnowledgeTextStyle.Heading ? headingTypeset : bodyTypeset)
        : null;
      float baseSize = style == KnowledgeTextStyle.Heading ? 29 : style == KnowledgeTextStyle.Secondary ? 17 : 20;
      label.fontSize = (typeset != null && typeset.FontSize > 0 ? typeset.FontSize : baseSize) * textScale;
      label.fontStyle = typeset != null ? typeset.FontStyle :
        style == KnowledgeTextStyle.Heading ? FontStyles.Bold : FontStyles.Normal;
      if (typeset != null && typeset.Font != null)
      {
        label.font = typeset.Font;
        label.lineSpacing = typeset.LineSpacing;
        label.characterSpacing = typeset.CharacterSpacing;
        label.wordSpacing = typeset.WordSpacing;
        label.paragraphSpacing = typeset.ParagraphSpacing;
      }
    }

    private void ScrollBy(float viewportFraction)
    {
      float height = scroll.viewport.rect.height;
      float overflow = content.rect.height - height;
      if (overflow > 0)
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + viewportFraction * height / overflow);
    }

    private void ScrollTo(RectTransform target)
    {
      float available = content.rect.height - scroll.viewport.rect.height;
      if (available <= 0) return;
      var top = target.TransformPoint(new Vector3(0, target.rect.yMax, 0));
      float localY = content.InverseTransformPoint(top).y;
      scroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(-localY / available);
    }

    private void ConfigureFocus(string oldFocus)
    {
      bodyControls.Clear();
      content.GetComponentsInChildren(false, bodyControls);
      bodyControls.RemoveAll(control => !control.IsInteractable());
      var activeTop = topControls.Where(control => control.IsInteractable()).ToList();
      var breadcrumbs = breadcrumbRoot.GetComponentsInChildren<Selectable>(false);
      var sequence = activeTop.Concat(breadcrumbs)
        .Concat(search.gameObject.activeSelf ? new Selectable[] { search } : Array.Empty<Selectable>())
        .Concat(bodyControls).Concat(scrollControls).ToArray();
      for (int index = 0; index < sequence.Length; index++)
      {
        var control = sequence[index];
        var links = new Navigation { mode = Navigation.Mode.Explicit };
        if (index < activeTop.Count)
        {
          var row = control.transform.parent;
          if (index > 0 && sequence[index - 1].transform.parent == row)
            links.selectOnLeft = sequence[index - 1];
          if (index + 1 < activeTop.Count && sequence[index + 1].transform.parent == row)
            links.selectOnRight = sequence[index + 1];
          if (row == compactToolbar)
            links.selectOnUp = activeTop[0];
          links.selectOnDown = compactToolbar.gameObject.activeSelf && row == toolbar
            ? indexButton : sequence[activeTop.Count];
        }
        else
        {
          links.selectOnUp = index == activeTop.Count
            ? (compactToolbar.gameObject.activeSelf ? indexButton : activeTop[0])
            : sequence[index - 1];
          links.selectOnDown = index + 1 < sequence.Length ? sequence[index + 1] : null;
          var row = FindBodyRow(control.transform);
          if (row != null)
          {
            if (index > 0 && FindBodyRow(sequence[index - 1].transform) == row)
              links.selectOnLeft = sequence[index - 1];
            if (index + 1 < sequence.Length && FindBodyRow(sequence[index + 1].transform) == row)
              links.selectOnRight = sequence[index + 1];
          }
        }
        control.navigation = links;
        var relay = control.GetComponent<KnowledgeBrowserFocus>() ??
          control.gameObject.AddComponent<KnowledgeBrowserFocus>();
        relay.Back = () => GoBackAsync().Forget(Debug.LogException);
        relay.Selected = bodyControls.Contains(control) ? () => RevealIfOutOfView((RectTransform)control.transform) : null;
      }

      if (EventSystem.current == null) return;
      var prior = oldFocus == null ? null : sequence.FirstOrDefault(control => FocusName(control.transform) == oldFocus);
      var main = bodyControls.FirstOrDefault(control =>
        !control.name.StartsWith("breadcrumb:", StringComparison.Ordinal) && control.name != "all-entries");
      var initial = prior ?? main ?? bodyControls.FirstOrDefault() ??
        (search.gameObject.activeSelf ? (Selectable)search : activeTop[0]);
      restoringFocus = true;
      try { EventSystem.current.SetSelectedGameObject(initial.gameObject); }
      finally { restoringFocus = false; }
    }

    private Transform FindBodyRow(Transform control)
    {
      if (control.IsChildOf(breadcrumbRoot)) return breadcrumbRoot;
      if (!control.IsChildOf(content)) return null;
      for (var parent = control.parent; parent != null && parent != content; parent = parent.parent)
        if (parent.TryGetComponent<HorizontalLayoutGroup>(out _)) return parent;
      return null;
    }

    private void RevealIfOutOfView(RectTransform target)
    {
      if (restoringFocus) return;
      var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, target);
      if (bounds.min.y < scroll.viewport.rect.yMin || bounds.max.y > scroll.viewport.rect.yMax)
        ScrollTo(target);
    }
  }
}
