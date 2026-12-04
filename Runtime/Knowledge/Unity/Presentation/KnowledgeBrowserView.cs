using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

    [SerializeField] private GamepadIconsData gamepadIcons = null;
    [SerializeField] private string bodyTypeset = "body";
    [SerializeField] private string headingTypeset = "heading";
    [SerializeField] private string[] categoryOrder = Array.Empty<string>();
    [SerializeField, Range(.8f, 2f)] private float textScale = 1;

    private readonly KnowledgeBrowserHistory history = new();
    private readonly List<Selectable> topControls = new();
    private readonly List<Selectable> bodyControls = new();
    private readonly List<Selectable> scrollControls = new();
    private readonly List<UnityEngine.Object> loadedMedia = new();
    private readonly HashSet<string> categoryPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RectTransform> sectionAnchors = new(StringComparer.Ordinal);

    private KnowledgeRuntime runtime;
    private IRuntimeAssetService assets;
    private IThemeService theme;
    private KnowledgeCollection[] collections;
    private KnowledgeRendererRegistry renderers;
    private KnowledgeSearchIndex searchIndex;
    private IDisposable themeSubscription;
    private CancellationTokenSource renderCancellation;
    private Image panel;
    private ScrollRect scroll;
    private RectTransform content;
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
    private string query = string.Empty;
    private int relationshipPage;
    private bool refreshQueued;
    private bool attached;
    private bool restoringFocus;

    [Inject]
    internal void Construct(KnowledgeRuntime knowledge,
      IEnumerable<KnowledgeCollection> availableCollections, IEnumerable<IKnowledgeSectionRenderer> extensions,
      IObjectResolver resolver)
    {
      runtime = knowledge;
      resolver.TryResolve(out assets);
      collections = availableCollections.OrderBy(collection => collection.Id).ToArray();
      renderers = new KnowledgeRendererRegistry(extensions);
      resolver.TryResolve(out theme);
    }

    /// <summary>Apply the host's available text scale. The default toolbar also offers size steps.</summary>
    public void SetTextScale(float scale)
    {
      textScale = Mathf.Clamp(scale, .8f, 2f);
      if (attached) Refresh();
    }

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
      runtime.State.Changed += OnStateChanged;
      if (theme != null) themeSubscription = theme.OnThemeUpdated.Subscribe(_ => QueueRefresh());
      if (gamepadIcons != null) InputSystem.onActionChange += OnInputActionChange;
      Render(history.Scroll, null, anchorSection: true);
    }

    internal void Open(KnowledgeRoute route)
    {
      if (!history.Open(route, scroll.verticalNormalizedPosition)) return;
      relationshipPage = 0;
      Render(history.Scroll, null, anchorSection: true);
    }

    public override void Hide()
    {
      Detach();
      base.Hide();
    }

    private void OnDestroy() => Detach();

    private void Detach()
    {
      if (!attached) return;
      attached = false;
      runtime.CatalogChanged -= OnCatalogChanged;
      runtime.State.Changed -= OnStateChanged;
      themeSubscription?.Dispose();
      InputSystem.onActionChange -= OnInputActionChange;
      searchIndex?.Dispose();
      ResetMedia();
      RestoreFocusAsync(origin).Forget();
    }

    private void OnCatalogChanged()
    {
      UpdateCatalog();
      QueueRefresh();
    }

    private void OnStateChanged(KnowledgeChange change)
    {
      if (change.Kind == KnowledgeChangeKind.Restored) RefreshCategories();
      else if (change.Kind == KnowledgeChangeKind.Discovered && runtime.IsReady)
      {
        var entry = runtime.Catalog.Find(change.EntryId, runtime.State).Entry;
        if (entry != null) AddCategoryPath(entry.Category);
      }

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
      var current = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
      Render(scroll.verticalNormalizedPosition, current != null ? current.name : null);
    }

    private void UpdateCatalog()
    {
      searchIndex?.Dispose();
      searchIndex = runtime.IsReady
        ? new KnowledgeSearchIndex(runtime.Catalog, runtime.State, categoryLabel: CategoryName)
        : null;
      RefreshCategories();
    }

    private void RefreshCategories()
    {
      categoryPaths.Clear();
      if (!runtime.IsReady) return;
      foreach (var entry in runtime.Catalog.List(runtime.State)) AddCategoryPath(entry.Category);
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
      if (history.TryBack(scroll.verticalNormalizedPosition))
      {
        relationshipPage = 0;
        Render(history.Scroll, null);
        return;
      }

      if (!attached) return;
      await pop();
    }

    private void GoForward()
    {
      if (!history.TryForward(scroll.verticalNormalizedPosition)) return;
      relationshipPage = 0;
      Render(history.Scroll, null);
    }

    private static async UniTask RestoreFocusAsync(GameObject selected)
    {
      await UniTask.Yield();
      if (selected != null && selected.activeInHierarchy && EventSystem.current != null)
        EventSystem.current.SetSelectedGameObject(selected);
    }

    private void Render(float scrollPosition, string focus, bool anchorSection = false)
    {
      ResetMedia();
      renderCancellation = new CancellationTokenSource();
      for (int i = content.childCount - 1; i >= 0; i--)
      {
        GameObject child = content.GetChild(i).gameObject;
        child.SetActive(false);
        Destroy(child);
      }

      bodyControls.Clear();
      sectionAnchors.Clear();
      var route = history.Route;
      search.gameObject.SetActive(route.Page == KnowledgePage.Index || route.Page == KnowledgePage.Category);
      search.SetTextWithoutNotify(query);
      RefreshChrome();
      var context = new KnowledgeRenderContext(this);
      if (!runtime.IsReady)
      {
        Title(Localize("knowledge.title", "Knowledge"));
        context.Text(Localize("knowledge.waiting", "Knowledge is loading."));
      }
      else
      {
        switch (route.Page)
        {
          case KnowledgePage.Entry:
            RenderEntry(route, context);
            break;
          case KnowledgePage.Collection:
            RenderCollection(route.Id, context);
            break;
          case KnowledgePage.Category:
          case KnowledgePage.Index:
            RenderIndex(route.Target, context);
            break;
        }
      }

      UnityEngine.Canvas.ForceUpdateCanvases();
      LayoutRebuilder.ForceRebuildLayoutImmediate(content);
      scroll.verticalNormalizedPosition = scrollPosition;
      if (anchorSection && route.Target != null && sectionAnchors.TryGetValue(route.Target, out var anchor))
        ScrollTo(anchor);

      ConfigureFocus(focus);
    }

    private void RenderIndex(string category, KnowledgeRenderContext context)
    {
      if (category != null && !categoryPaths.Contains(category))
      {
        ShowUnavailable(context);
        return;
      }

      Title(category == null ? Localize("knowledge.title", "Knowledge") : CategoryName(category));
      var children = string.IsNullOrWhiteSpace(query) ? ChildCategories(category) : Array.Empty<string>();
      var visibleCollections = category == null && string.IsNullOrWhiteSpace(query)
        ? collections.Where(collection => collection.GetProgress(runtime.Catalog, runtime.State).Total > 0).ToArray()
        : Array.Empty<KnowledgeCollection>();
      int leadingRows = children.Length + visibleCollections.Length;
      int offset = Math.Max(0, history.ResultPage) * ResultsPerPage;
      var results = searchIndex.Search(query, category, Math.Max(0, offset - leadingRows), ResultsPerPage);
      int count = leadingRows + results.Total;
      int clampedOffset = GetResultOffset(history.ResultPage, count);
      if (offset != clampedOffset)
      {
        offset = clampedOffset;
        history.ResultPage = offset / ResultsPerPage;
        results = searchIndex.Search(query, category, Math.Max(0, offset - leadingRows), ResultsPerPage);
      }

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

      foreach (var entry in results.Entries.Take(remaining)) AddEntryLink(entry);
      if (count == 0) context.Text(Localize("knowledge.no-results", "No matching entries."));
      AddPager(count, offset, page =>
      {
        history.ResultPage = page;
        Render(1, null);
      }, "results");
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

    private void RenderEntry(KnowledgeRoute route, KnowledgeRenderContext context)
    {
      var lookup = runtime.Catalog.Find(route.Id, runtime.State);
      var entry = lookup.Entry;
      if (entry == null)
      {
        if (lookup.Availability == KnowledgeAvailability.Undiscovered)
        {
          Title(Localize("knowledge.undiscovered-title", "Undiscovered"));
          context.Text(Localize("knowledge.undiscovered-entry", "Discover this entry to read it."));
        }
        else
        {
          ShowUnavailable(context);
        }
        return;
      }

      Title(entry.Title);
      context.Text(CategoryName(entry.Category), KnowledgeTextStyle.Secondary);
      if (!string.IsNullOrWhiteSpace(entry.Summary)) context.Text(entry.Summary);

      if (route.Target != null && !entry.Sections.Any(section => section.Id == route.Target))
        context.Text(Localize("knowledge.section-unavailable", "This section is unavailable."));
      foreach (var section in entry.Sections)
      {
        var anchor = KnowledgeBrowserControls.Create<RectTransform>(content, "section:" + section.Id);
        anchor.gameObject.AddComponent<LayoutElement>().minHeight = 1;
        sectionAnchors.Add(section.Id, anchor);
        if (renderers.TryGet(section.Kind, out var renderer)) renderer.Render(section, context);
        else if (!string.IsNullOrWhiteSpace(section.Content)) context.Text(section.Content);
      }

      if (!runtime.State.IsRead(entry.Id))
        AddButton("read:" + entry.Id, Localize("knowledge.mark-read", "Mark as read"),
          () => runtime.State.MarkRead(entry.Id));
      RenderRelationships(entry.Id, context);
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
      if (related.Length == 0) return;
      context.Text(Localize("knowledge.related", "Related entries"), KnowledgeTextStyle.Heading);
      int offset = GetResultOffset(relationshipPage, related.Length);
      foreach (var group in related.Skip(offset).Take(ResultsPerPage).GroupBy(edge => (edge.Incoming, edge.Type)))
      {
        string direction = group.Key.Incoming ? "incoming" : "outgoing";
        string defaultLabel = $"{Localize("knowledge." + direction, group.Key.Incoming ? "Incoming" : "Outgoing")} · {group.Key.Type.Replace('-', ' ')}";
        context.Text(Localize($"knowledge.relationship.{direction}.{group.Key.Type}", defaultLabel), KnowledgeTextStyle.Secondary);
        foreach (var edge in group) context.Link(new KnowledgeReference(edge.Other));
      }

      AddPager(related.Length, offset, page =>
      {
        relationshipPage = page;
        Refresh();
      }, "relationships");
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
      return Localize("knowledge.category." + category, label);
    }

    private string CollectionName(KnowledgeCollection collection) =>
      Localize("knowledge.collection." + collection.Id, collection.Title);

    private void ShowUnavailable(KnowledgeRenderContext context)
    {
      Title(Localize("knowledge.unavailable", "Knowledge unavailable"));
      context.Text(Localize("knowledge.unavailable-description", "This content is unavailable."));
    }

    private void AddEntryLink(KnowledgeEntry entry)
    {
      string indicator = runtime.State.IsRead(entry.Id) ? string.Empty :
        $"  ·  {Localize("knowledge.unread", "Unread")}";
      AddButton("entry:" + entry.Id, entry.Title + indicator, () => Open(KnowledgeRoute.Entry(entry.Id)));
    }

    internal void AddReference(KnowledgeReference reference)
    {
      var entry = runtime.Catalog.Find(reference.EntryId, runtime.State).Entry;
      if (entry == null || reference.SectionId != null && !entry.Sections.Any(section => section.Id == reference.SectionId))
        return;
      AddButton($"reference:{entry.Id}:{reference.SectionId}", entry.Title + "  ›",
        () => Open(KnowledgeRoute.Entry(reference.EntryId, reference.SectionId)));
    }

    internal string Localize(string key, string fallback) => runtime.Localize(key, fallback);

    internal void AddText(string styledText, KnowledgeTextStyle style) =>
      ApplyText(KnowledgeBrowserControls.Create<TextMeshProUGUI>(content, "Text"), styledText, style);

    internal void AddImage(string key, string alternativeText)
    {
      string unavailable = Localize("knowledge.image-unavailable", "Image unavailable");
      if (assets == null || string.IsNullOrWhiteSpace(key))
      {
        AddText(KnowledgeMarkdown.Escape(MediaUnavailable(alternativeText, unavailable)), KnowledgeTextStyle.Secondary);
        return;
      }

      var image = KnowledgeBrowserControls.Create<Image>(content, "Image");
      image.raycastTarget = false;
      image.preserveAspect = true;
      var layout = image.gameObject.AddComponent<LayoutElement>();
      layout.preferredHeight = 180 * textScale;
      var status = KnowledgeBrowserControls.Create<TextMeshProUGUI>(content, "Image description");
      ApplyText(status, KnowledgeMarkdown.Escape(alternativeText), KnowledgeTextStyle.Secondary);
      LoadImageAsync(key, MediaUnavailable(alternativeText, unavailable), image, layout, status,
        renderCancellation.Token).Forget(Debug.LogException);
    }

    private async UniTask LoadImageAsync(string key, string unavailable, Image image, LayoutElement layout,
      TextMeshProUGUI status, CancellationToken token)
    {
      Sprite sprite = null;
      try
      {
        sprite = await assets.LoadAsync<Sprite>(key, token);
      }
      catch (OperationCanceledException) when (token.IsCancellationRequested) { }
      catch (Exception error)
      {
        if (!token.IsCancellationRequested) Debug.LogWarning($"Knowledge image '{key}' could not load. {error.Message}");
      }

      if (token.IsCancellationRequested || image == null)
      {
        if (sprite != null) assets.Release(sprite);
        return;
      }

      if (sprite != null)
      {
        loadedMedia.Add(sprite);
        image.sprite = sprite;
      }
      else
      {
        layout.preferredHeight = 0;
        status.text = KnowledgeMarkdown.Escape(unavailable);
      }
    }

    private static string MediaUnavailable(string alternativeText, string unavailable) =>
      string.IsNullOrWhiteSpace(alternativeText) ? unavailable : alternativeText + " · " + unavailable;

    private void ResetMedia()
    {
      renderCancellation?.Cancel();
      renderCancellation?.Dispose();
      renderCancellation = null;
      foreach (var asset in loadedMedia) assets.Release(asset);
      loadedMedia.Clear();
    }

    private void BuildLayout()
    {
      var root = (RectTransform)transform;
      KnowledgeBrowserControls.Stretch(root);
      panel = KnowledgeBrowserControls.Create<Image>(root, "Knowledge Panel");
      KnowledgeBrowserControls.Stretch(panel.rectTransform);
      var column = KnowledgeBrowserControls.Column(panel.rectTransform, "Knowledge Browser", 14, 9);
      KnowledgeBrowserControls.Stretch(column);

      var toolbar = KnowledgeBrowserControls.Row(column, "Navigation");
      backButton = KnowledgeBrowserControls.Button(toolbar, "back", () => GoBackAsync().Forget(Debug.LogException));
      forwardButton = KnowledgeBrowserControls.Button(toolbar, "forward", GoForward);
      indexButton = KnowledgeBrowserControls.Button(toolbar, "index", () => Open(KnowledgeRoute.Index));
      scaleButton = KnowledgeBrowserControls.Button(toolbar, "text-size", () =>
        SetTextScale(textScale >= 2 ? 1 : Mathf.Min(2, textScale + .25f)));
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
      search = KnowledgeBrowserControls.SearchField(column, value =>
      {
        query = value;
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
      content = KnowledgeBrowserControls.Column(viewport.rectTransform, "Content", 10, 9);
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
      ApplyText(search.textComponent, query, KnowledgeTextStyle.Body);
      ApplyText((TextMeshProUGUI)search.placeholder,
        KnowledgeMarkdown.Escape(Localize("knowledge.search", "Search knowledge")), KnowledgeTextStyle.Secondary);
      search.GetComponent<LayoutElement>().minHeight = 44 * textScale;
      RefreshGlyph(deviceLayout);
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
      bodyControls.Add(button);
    }

    private void StyleButton(Button button, string value)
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

    private void ApplyText(TMP_Text label, string text, KnowledgeTextStyle style)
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
      float localY = content.InverseTransformPoint(target.position).y;
      scroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(-localY / available);
    }

    private void ConfigureFocus(string oldFocus)
    {
      var activeTop = topControls.Where(control => control.IsInteractable()).ToList();
      var sequence = activeTop.Concat(search.gameObject.activeSelf ? new Selectable[] { search } : Array.Empty<Selectable>())
        .Concat(bodyControls).Concat(scrollControls).ToArray();
      for (int index = 0; index < sequence.Length; index++)
      {
        var control = sequence[index];
        var links = new Navigation { mode = Navigation.Mode.Explicit };
        if (index < activeTop.Count)
        {
          links.selectOnLeft = index > 0 ? sequence[index - 1] : null;
          links.selectOnRight = index + 1 < activeTop.Count ? sequence[index + 1] : null;
          links.selectOnDown = sequence[activeTop.Count];
        }
        else
        {
          links.selectOnUp = index == activeTop.Count ? activeTop[0] : sequence[index - 1];
          links.selectOnDown = index + 1 < sequence.Length ? sequence[index + 1] : null;
        }
        control.navigation = links;
        var relay = control.GetComponent<KnowledgeBrowserFocus>() ??
          control.gameObject.AddComponent<KnowledgeBrowserFocus>();
        relay.Back = () => GoBackAsync().Forget(Debug.LogException);
        relay.Selected = bodyControls.Contains(control) ? () => RevealIfOutOfView((RectTransform)control.transform) : null;
      }

      if (EventSystem.current == null) return;
      var prior = sequence.FirstOrDefault(control => control.name == oldFocus);
      var initial = prior ?? (bodyControls.Count > 0 ? bodyControls[0] :
        search.gameObject.activeSelf ? (Selectable)search : activeTop[0]);
      restoringFocus = true;
      try { EventSystem.current.SetSelectedGameObject(initial.gameObject); }
      finally { restoringFocus = false; }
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
