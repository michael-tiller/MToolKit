using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Services;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Presentation.Tests
{
  public sealed class KnowledgeBrowserJourneyTests
  {
    [UnityTest]
    public IEnumerator AnOpenPlaceholderAndItsRelatedEntryRefreshAcrossUnlockAndRollback() => UniTask.ToCoroutine(async () =>
    {
      var visuals = new VisualProbe();
      using var fixture = new Fixture(visuals: visuals);
      var recipe = new KnowledgeId("recipes.forge");
      var restriction = KnowledgeRestriction.Placeholder(recipe, "Undiscovered recipe", "manufacturing", "Research required.");
      fixture.Runtime.Access.Replace(new[] { restriction });
      await fixture.Runtime.InitializeAsync();
      await fixture.Navigation.OpenEntryAsync(CatalogProvider.Shears);
      var browser = fixture.Browser;
      Assert.That(visuals.Panel, Is.Not.Null);
      Assert.That(visuals.Panel.GetComponent<Image>(), Is.Not.Null);
      Assert.That(visuals.Panel.parent, Is.SameAs(browser.transform));
      Assert.That(HasText(browser, "Incoming · produces · 1 undiscovered"), Is.True);
      Assert.That(HasText(browser, "Forge shears"), Is.False);
      Assert.That(visuals.RelationshipTargets.Contains(recipe), Is.False);
      Assert.That(browser.GetComponentsInChildren<Button>().Any(button => button.name == "reference:recipes.forge:method"), Is.False);

      await fixture.Navigation.OpenEntryAsync(recipe, "method");
      Assert.That(HasText(browser, "Undiscovered recipe"), Is.True);
      Assert.That(HasText(browser, "Research required."), Is.True);
      Assert.That(visuals.Headers.Contains(recipe), Is.False);
      Assert.That(visuals.PlaceholderContextIds, Is.Not.Empty);
      Assert.That(visuals.PlaceholderContextIds.All(id => id == default), Is.True);
      Assert.That(HasText(browser, "Heat the metal before shaping."), Is.False);
      Assert.That(browser.GetComponentsInChildren<Button>().Any(button => button.name == "read:recipes.forge"), Is.False);

      fixture.Runtime.Access.Replace(Array.Empty<KnowledgeRestriction>());
      await UniTask.NextFrame();
      Assert.That(HasText(browser, "Forge shears"), Is.True);
      Assert.That(HasText(browser, "Heat the metal before shaping."), Is.True);
      Assert.That(visuals.Headers.Contains(recipe), Is.True);
      Cancel();
      Assert.That(Button(browser, "reference:recipes.forge:method"), Is.Not.Null);
      Assert.That(visuals.RelationshipTargets.Contains(recipe), Is.True);

      fixture.Runtime.State.Discover(recipe);
      fixture.Runtime.Access.Replace(new[] { restriction });
      await UniTask.NextFrame();
      Assert.That(HasText(browser, "Incoming · produces · 1 undiscovered"), Is.True);
      Assert.That(browser.GetComponentsInChildren<Button>().Any(button => button.name == "reference:recipes.forge:method"), Is.False);
      Cancel();
      await UniTask.NextFrame();
    });

    private sealed class VisualProbe : IKnowledgeEntryPresentation
    {
      public readonly List<KnowledgeId> Headers = new();
      public readonly List<KnowledgeId> PlaceholderContextIds = new();
      public readonly List<KnowledgeId> RelationshipTargets = new();
      public RectTransform Panel { get; private set; }

      public void PreparePanel(RectTransform panel) => Panel = panel;
      public void RenderHeader(KnowledgeEntry entry, KnowledgeRenderContext context) => Headers.Add(entry.Id);
      public void RenderUndiscovered(KnowledgeRenderContext context) => PlaceholderContextIds.Add(context.EntryId);
      public bool TryRenderSection(KnowledgeEntry entry, KnowledgeSection section, KnowledgeRenderContext context) => false;
      public bool TryRenderRelationships(string type, bool incoming, IReadOnlyList<KnowledgeEntry> targets,
        KnowledgeRenderContext context)
      {
        RelationshipTargets.AddRange(targets.Select(target => target.Id));
        return false;
      }
    }

    [UnityTest]
    public IEnumerator BrowserKeepsResultsBoundedAndReturnsFromNestedContext() => UniTask.ToCoroutine(async () =>
    {
      using var fixture = new Fixture();
      await fixture.Runtime.InitializeAsync();
      await fixture.Navigation.OpenIndexAsync();
      var browser = fixture.Browser;
      var toolbar = browser.GetComponentsInChildren<HorizontalLayoutGroup>()
        .Single(group => group.name == "Navigation");
      Assert.That(LayoutUtility.GetFlexibleHeight((RectTransform)toolbar.transform), Is.Zero);
      Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("category:materials"));

      Move(MoveDirection.Up);
      var search = browser.GetComponentInChildren<TMP_InputField>();
      Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(search.gameObject));
      search.text = "Synthetic tool";
      Assert.That(BoundedRows(browser), Is.EqualTo(KnowledgeBrowserView.ResultsPerPage));
      Click(browser, "results:next");
      Assert.That(BoundedRows(browser), Is.EqualTo(KnowledgeBrowserView.ResultsPerPage));
      Assert.That(Button(browser, "entry:materials.synthetic-00024"), Is.Not.Null);
      Cancel();
      await UniTask.NextFrame();
      Assert.That(fixture.Stack.TryPeek(ECanvasType.Overlay, out _), Is.False);

      EventSystem.current.SetSelectedGameObject(fixture.Origin);
      await fixture.ContextLink.OpenAsync();
      browser = fixture.Browser;
      Assert.That(HasText(browser, "Workshop shears"), Is.True);
      Assert.That(HasText(browser, "The test image · Image unavailable"), Is.True);

      Click(browser, "reference:recipes.forge:method");
      Assert.That(HasText(browser, "Forge shears"), Is.True);
      await fixture.Navigation.OpenEntryAsync(new KnowledgeId("missing.entry"));
      Assert.That(HasText(browser, "Knowledge unavailable"), Is.True);

      Cancel();
      Assert.That(HasText(browser, "Forge shears"), Is.True);
      Cancel();
      Assert.That(HasText(browser, "Workshop shears"), Is.True);
      Assert.That(Button(browser, "forward").interactable, Is.True);
      Click(browser, "forward");
      Assert.That(HasText(browser, "Forge shears"), Is.True);

      Cancel();
      Cancel();
      await UniTask.NextFrame();
      Assert.That(fixture.Stack.TryPeek(ECanvasType.Overlay, out _), Is.False);
      Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(fixture.Origin));
    });

    [UnityTest]
    public IEnumerator CategoryBreadcrumbsKeepTheSelectedPlacementAndSearchVisit() => UniTask.ToCoroutine(async () =>
    {
      using var fixture = new Fixture(28, placements: new AlternatePlacements());
      await fixture.Runtime.InitializeAsync();
      await fixture.Navigation.OpenIndexAsync();
      var browser = fixture.Browser;
      Assert.That(BoundedRows(browser), Is.Zero);
      Click(browser, "all-entries");
      Assert.That(BoundedRows(browser), Is.EqualTo(KnowledgeBrowserView.ResultsPerPage));
      Click(browser, "results:next");
      Assert.That(BoundedRows(browser), Is.EqualTo(6));
      Cancel();

      Click(browser, "category:workshop");
      Assert.That(BoundedRows(browser), Is.Zero);
      Click(browser, "category:workshop/tools");
      Assert.That(BoundedRows(browser), Is.EqualTo(1));
      var search = browser.GetComponentInChildren<TMP_InputField>();
      search.text = "shears";
      Button(browser, "entry:equipment.shears").Select();
      Click(browser, "entry:equipment.shears");
      Assert.That(Button(browser, "breadcrumb:workshop/tools"), Is.Not.Null);
      Assert.That(browser.GetComponentsInChildren<Button>()
        .Any(button => button.name == "breadcrumb:materials/equipment"), Is.False);
      Click(browser, "reference:recipes.forge:method");
      Cancel();
      Assert.That(Button(browser, "breadcrumb:workshop/tools"), Is.Not.Null);
      Cancel();
      Assert.That(search.text, Is.EqualTo("shears"));
      Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("entry:equipment.shears"));
      Click(browser, "forward");
      Click(browser, "breadcrumb:workshop");
      Assert.That(Button(browser, "category:workshop/tools"), Is.Not.Null);
      Assert.That(BoundedRows(browser), Is.Zero);
    });

    private sealed class AlternatePlacements : IKnowledgeBrowsePlacementProvider
    {
      public IReadOnlyList<string> GetPaths(KnowledgeEntry entry) => entry.Id == CatalogProvider.Shears
        ? new[] { "materials/equipment", "workshop/tools" } : null;
    }

    [UnityTest]
    public IEnumerator ResultGameObjectsStayBoundedAtEachCatalogSize() => UniTask.ToCoroutine(async () =>
    {
      int maximumObjects = 0;
      foreach (int size in new[] { 100, 1000, 10_000 })
      {
        using var fixture = new Fixture(size);
        await fixture.Runtime.InitializeAsync();
        await fixture.Navigation.OpenIndexAsync();
        var browser = fixture.Browser;
        browser.GetComponentInChildren<TMP_InputField>().text = "Synthetic tool";
        await UniTask.NextFrame();
        int activeObjects = browser.GetComponentsInChildren<RectTransform>().Length;
        Assert.That(BoundedRows(browser), Is.EqualTo(KnowledgeBrowserView.ResultsPerPage));
        if (maximumObjects == 0) maximumObjects = activeObjects;
        Assert.That(activeObjects, Is.EqualTo(maximumObjects));
        var opening = System.Diagnostics.Stopwatch.StartNew();
        await fixture.Navigation.OpenEntryAsync(new KnowledgeId("materials.synthetic-00000"));
        Canvas.ForceUpdateCanvases();
        opening.Stop();
        Assert.That(HasText(browser, "Synthetic tool 00000"), Is.True);
        TestContext.WriteLine($"{size:N0} matching entries: {KnowledgeBrowserView.ResultsPerPage} result rows, " +
          $"{activeObjects} active UI objects, {opening.Elapsed.TotalMilliseconds:F3} ms to open the entry.");
        Cancel();
        Cancel();
        await UniTask.NextFrame();
      }
    });

    [UnityTest]
    public IEnumerator TouchscreenOpensContextThroughTheActiveUiModule() => UniTask.ToCoroutine(async () =>
    {
      var previousSettings = InputSystem.settings;
      var settings = Object.Instantiate(previousSettings);
      settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
      settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
      InputSystem.settings = settings;
      var touchscreen = InputSystem.AddDevice<Touchscreen>();
      try
      {
        using var fixture = new Fixture(100, nativeInput: true);
        await fixture.Runtime.InitializeAsync();
        await UniTask.NextFrame();
        await UniTask.NextFrame();
        Canvas.ForceUpdateCanvases();
        var rect = (RectTransform)fixture.Origin.transform;
        var center = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        var events = EventSystem.current;
        Assert.That(events.currentInputModule, Is.TypeOf<InputSystemUIInputModule>());
        var hits = new List<RaycastResult>();
        events.RaycastAll(new PointerEventData(events) { position = center }, hits);
        Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(fixture.Origin));

        InputSystem.QueueStateEvent(touchscreen, new TouchState
        {
          touchId = 1, position = center, phase = UnityEngine.InputSystem.TouchPhase.Began
        });
        await UniTask.NextFrame();
        await UniTask.NextFrame();
        Assert.That(touchscreen.primaryTouch.press.isPressed, Is.True, "The touch press must reach the Input System.");
        InputSystem.QueueStateEvent(touchscreen, new TouchState
        {
          touchId = 1, position = center, phase = UnityEngine.InputSystem.TouchPhase.Ended
        });
        for (int frame = 0; frame < 6; frame++)
          await UniTask.NextFrame();

        Assert.That(HasText(fixture.Browser, "Workshop shears"), Is.True);
        await fixture.Stack.PopAsync(ECanvasType.Overlay);
      }
      finally
      {
        InputSystem.RemoveDevice(touchscreen);
        InputSystem.settings = previousSettings;
        Object.Destroy(settings);
      }
    });

    [UnityTest]
    public IEnumerator FocusedKeyboardInputSearchesTheActiveBrowser() => UniTask.ToCoroutine(async () =>
    {
      using var fixture = new Fixture(100, nativeInput: true);
      await fixture.Runtime.InitializeAsync();
      await fixture.Navigation.OpenIndexAsync();
      var browser = fixture.Browser;
      var input = browser.GetComponentInChildren<TMP_InputField>();
      input.Select();
      input.ActivateInputField();
      await UniTask.NextFrame();
      Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(input.gameObject));
      foreach (char character in "00003")
        input.ProcessEvent(new Event { type = EventType.KeyDown, character = character });

      Assert.That(input.text, Is.EqualTo("00003"));
      Assert.That(BoundedRows(browser), Is.EqualTo(1));
      Assert.That(Button(browser, "entry:materials.synthetic-00003"), Is.Not.Null);
      await fixture.Stack.PopAsync(ECanvasType.Overlay);
    });

    [UnityTest]
    public IEnumerator MixedEntryNavigationKeepsOnlyTheActiveLayout() => UniTask.ToCoroutine(async () =>
    {
      using var fixture = new Fixture(10_000, richContent: true);
      var timing = System.Diagnostics.Stopwatch.StartNew();
      await fixture.Runtime.InitializeAsync();
      double catalogMs = timing.Elapsed.TotalMilliseconds;
      timing.Restart();
      await fixture.Navigation.OpenIndexAsync();
      Canvas.ForceUpdateCanvases();
      double openingMs = timing.Elapsed.TotalMilliseconds;
      var browser = fixture.Browser;
      int cleanObjects = 0;
      int richObjects = 0;
      double layoutMilliseconds = 0;
      long memoryBefore = GC.GetTotalMemory(true);
      for (int iteration = 0; iteration < 6; iteration++)
      {
        timing.Restart();
        await fixture.Navigation.OpenEntryAsync(CatalogProvider.Shears);
        Canvas.ForceUpdateCanvases();
        layoutMilliseconds += timing.Elapsed.TotalMilliseconds;
        await UniTask.NextFrame();
        richObjects = browser.GetComponentsInChildren<RectTransform>().Length;
        int related = browser.GetComponentsInChildren<Button>().Count(button =>
          button.name.StartsWith("reference:materials.synthetic-", StringComparison.Ordinal));
        Assert.That(related, Is.EqualTo(KnowledgeBrowserView.ResultsPerPage));
        Assert.That(browser.GetComponentInChildren<ScrollRect>().content.rect.height, Is.GreaterThan(1_000));

        await fixture.Navigation.OpenEntryAsync(new KnowledgeId("materials.synthetic-00000"));
        await UniTask.NextFrame();
        int objects = browser.GetComponentsInChildren<RectTransform>().Length;
        if (iteration == 0) cleanObjects = objects;
        Assert.That(objects, Is.EqualTo(cleanObjects));
      }
      long bytes = GC.GetTotalMemory(true) - memoryBefore;
      TestContext.WriteLine(FormattableString.Invariant(
        $"{Application.platform}, catalog {catalogMs:F2} ms, index and first view {openingMs:F2} ms. ")
        + FormattableString.Invariant($"Mean long entry route plus layout {layoutMilliseconds / 6:F2} ms, ")
        + FormattableString.Invariant($"{richObjects} active rich UI objects, {cleanObjects} after navigation, ")
        + FormattableString.Invariant($"managed heap delta {bytes} B."));
      await fixture.Stack.PopAsync(ECanvasType.Overlay);
    });

    [UnityTest]
    public IEnumerator TableUsesColumnsAtWideWidthsAndStackedRowsWithLargeText() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture(2_000, richContent: true);
        await fixture.Runtime.InitializeAsync();
        await fixture.Navigation.OpenEntryAsync(CatalogProvider.Shears);
        var browser = fixture.Browser;
        var layout = (RectTransform)browser.transform;
        layout.anchorMin = new Vector2(0, 0);
        layout.anchorMax = new Vector2(0, 1);
        layout.sizeDelta = new Vector2(900, 0);
        await UniTask.NextFrame();
        await UniTask.NextFrame();

        bool HasLayout(string name) => browser.GetComponentsInChildren<RectTransform>()
          .Any(child => child.name == name && child.IsChildOf(browser.transform));

        Assert.That(HasLayout("Column headings"), Is.True, "A wide table uses headers and columns.");
        Assert.That(HasLayout("Table row"), Is.True);
        Assert.That(Button(browser, "back").transform.parent, Is.EqualTo(Button(browser, "index").transform.parent));

        layout.sizeDelta = new Vector2(550, 0);
        browser.SetTextScale(3);
        await UniTask.NextFrame();
        Assert.That(HasLayout("Column headings"), Is.False, "Compact rows repeat their labels.");
        Assert.That(HasLayout("Table record"), Is.True);
        var back = Button(browser, "back");
        var index = Button(browser, "index");
        Assert.That(back.transform.parent, Is.Not.EqualTo(index.transform.parent));
        Assert.That(back.navigation.selectOnDown, Is.SameAs(index));
        await fixture.Stack.PopAsync(ECanvasType.Overlay);
      });

    private static int BoundedRows(KnowledgeBrowserView view) => view.GetComponentsInChildren<Button>()
      .Count(button => button.name.StartsWith("entry:", StringComparison.Ordinal));

    private static bool HasText(KnowledgeBrowserView view, string text) => view.GetComponentsInChildren<TextMeshProUGUI>()
      .Any(label => label.text == text);

    private static Button Button(KnowledgeBrowserView view, string key) =>
      view.GetComponentsInChildren<Button>().Single(button => button.name == key);

    private static void Click(KnowledgeBrowserView view, string key) => Button(view, key).onClick.Invoke();

    private static void Cancel()
    {
      var events = EventSystem.current;
      ExecuteEvents.Execute(events.currentSelectedGameObject, new BaseEventData(events), ExecuteEvents.cancelHandler);
    }

    private static void Move(MoveDirection direction)
    {
      var events = EventSystem.current;
      ExecuteEvents.Execute(events.currentSelectedGameObject, new AxisEventData(events) { moveDir = direction },
        ExecuteEvents.moveHandler);
    }

    private sealed class Fixture : IDisposable
    {
      private readonly GameObject root;
      private readonly IObjectResolver scope;
      private readonly EventSystem priorEvents;

      public Fixture(int size = 10_000, bool nativeInput = false, bool richContent = false,
        IKnowledgeEntryPresentation visuals = null, IKnowledgeBrowsePlacementProvider placements = null)
      {
        priorEvents = EventSystem.current;
        root = new GameObject("Knowledge PlayMode Fixture");
        var events = root.AddComponent<EventSystem>();
        if (nativeInput)
          root.AddComponent<InputSystemUIInputModule>();
        EventSystem.current = events;
        var canvas = NewUi("Context", root.transform);
        canvas.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.AddComponent<GraphicRaycaster>();
        Origin = NewUi("Inspector link", canvas.transform);
        ((RectTransform)Origin.transform).sizeDelta = new Vector2(240, 100);
        Origin.AddComponent<Image>();
        Origin.AddComponent<Button>();
        ContextLink = Origin.AddComponent<KnowledgeLink>();

        var overlay = NewUi("Overlay", root.transform);
        var overlayCanvas = overlay.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        overlayCanvas.sortingOrder = 1;
        overlay.AddComponent<GraphicRaycaster>();

        var template = NewUi("Knowledge", root.transform);
        template.SetActive(false);
        var browser = template.AddComponent<KnowledgeBrowserView>();

        Runtime = new KnowledgeRuntime(new[] { new CatalogProvider(size, richContent) }, Array.Empty<IKnowledgePackageSource>());
        var builder = new ContainerBuilder();
        builder.RegisterInstance(Runtime);
        if (visuals != null) builder.RegisterInstance(visuals).As<IKnowledgeEntryPresentation>();
        if (placements != null) builder.RegisterInstance(placements).As<IKnowledgeBrowsePlacementProvider>();
        builder.RegisterInstance(new Dictionary<ECanvasType, Transform> { [ECanvasType.Overlay] = overlay.transform });
        builder.Register<INavigationService, NavigationService>(Lifetime.Singleton);
        builder.Register<IKnowledgeNavigationService>(resolver =>
          new KnowledgeNavigationService(resolver.Resolve<INavigationService>(), browser), Lifetime.Singleton);
        scope = builder.Build();
        Stack = scope.Resolve<INavigationService>();
        Navigation = scope.Resolve<IKnowledgeNavigationService>();
        scope.InjectGameObject(Origin);
        ContextLink.Bind(CatalogProvider.Shears, "details");
      }

      public KnowledgeRuntime Runtime { get; }
      public INavigationService Stack { get; }
      public IKnowledgeNavigationService Navigation { get; }
      public KnowledgeLink ContextLink { get; }
      public GameObject Origin { get; }

      public KnowledgeBrowserView Browser
      {
        get
        {
          Assert.That(Stack.TryPeek(ECanvasType.Overlay, out var top), Is.True);
          return (KnowledgeBrowserView)top;
        }
      }

      public void Dispose()
      {
        scope.Dispose();
        Runtime.Dispose();
        root.SetActive(false);
        if (priorEvents != null) EventSystem.current = priorEvents;
        Object.Destroy(root);
      }

      private static GameObject NewUi(string name, Transform parent)
      {
        var child = new GameObject(name, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return child;
      }
    }

    private sealed class CatalogProvider : IKnowledgeProvider
    {
      private readonly int size;
      private readonly bool richContent;
      public static readonly KnowledgeId Shears = new("equipment.shears");
      private static readonly KnowledgeId Forge = new("recipes.forge");
      public string Name => "browser.catalog";

      public CatalogProvider(int size, bool richContent)
      {
        this.size = size;
        this.richContent = richContent;
      }

      public IEnumerable<KnowledgeContribution> GetEntries()
      {
        for (int index = 0; index < size; index++)
        {
          string item = index.ToString("D5", CultureInfo.InvariantCulture);
          yield return Generated(new KnowledgeId("materials.synthetic-" + item), "Synthetic tool " + item,
            "materials/metals");
        }

        var sections = new List<KnowledgeSection>
        {
          new KnowledgeSection("details", "markdown", "A mixed entry."),
          new KnowledgeSection("diagram", "media", "The test image", "test/missing"),
          new KnowledgeSection("recipe", "reference", reference: new KnowledgeReference(Forge, "method"))
        };
        if (richContent)
        {
          string paragraphs = string.Join("\n\n", Enumerable.Repeat("The workshop's measured catalogue retains its"
            + " explanatory history beside live data. The long record exercises wrapping and reading flow.", 100));
          sections.Add(new KnowledgeSection("long-entry", "markdown", paragraphs));
          sections.Add(new KnowledgeSection("facts", "properties", "sample | Mixed section"));
          sections.Add(new KnowledgeSection("matrix", "table", "Material | Grade\nBronze | Standard"));
          sections.Add(new KnowledgeSection("recording", "audio", "Recording transcript.", "test/missing-audio"));
          sections.Add(new KnowledgeSection("footage", "video", "Recording description.", "test/missing-video"));
        }
        yield return Generated(Shears, "Workshop shears", "materials/equipment", sections.ToArray());
        yield return Generated(Forge, "Forge shears", "materials/recipes",
          new KnowledgeSection("method", "markdown", "Heat the metal before shaping."));
      }

      public IEnumerable<KnowledgeRelationship> GetRelationships()
      {
        yield return new KnowledgeRelationship(Forge, "produces", Shears);
        if (richContent)
          for (int index = 0; index < 2_000; index++)
            yield return new KnowledgeRelationship(Shears, "compatible-with",
              new KnowledgeId("materials.synthetic-" + index.ToString("D5", CultureInfo.InvariantCulture)));
      }

      private static KnowledgeContribution Generated(KnowledgeId id, string title, string category,
        params KnowledgeSection[] sections) => new(new KnowledgeEntry(id, "encyclopedia", title, category,
          sections: sections), KnowledgeContributionKind.Generated);
    }
  }
}
