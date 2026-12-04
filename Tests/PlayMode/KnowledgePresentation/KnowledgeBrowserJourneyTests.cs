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

      public Fixture(int size = 10_000)
      {
        priorEvents = EventSystem.current;
        root = new GameObject("Knowledge PlayMode Fixture");
        var events = root.AddComponent<EventSystem>();
        EventSystem.current = events;
        var canvas = NewUi("Context", root.transform);
        canvas.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        Origin = NewUi("Inspector link", canvas.transform);
        Origin.AddComponent<Image>();
        Origin.AddComponent<Button>();
        ContextLink = Origin.AddComponent<KnowledgeLink>();

        var overlay = NewUi("Overlay", root.transform);
        var overlayCanvas = overlay.AddComponent<Canvas>();
        overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        overlayCanvas.sortingOrder = 1;

        var template = NewUi("Knowledge", root.transform);
        template.SetActive(false);
        var browser = template.AddComponent<KnowledgeBrowserView>();

        Runtime = new KnowledgeRuntime(new[] { new CatalogProvider(size) }, Array.Empty<IKnowledgePackageSource>());
        var builder = new ContainerBuilder();
        builder.RegisterInstance(Runtime);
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
      public static readonly KnowledgeId Shears = new("equipment.shears");
      private static readonly KnowledgeId Forge = new("recipes.forge");
      public string Name => "browser.catalog";

      public CatalogProvider(int size) => this.size = size;

      public IEnumerable<KnowledgeContribution> GetEntries()
      {
        for (int index = 0; index < size; index++)
        {
          string item = index.ToString("D5", CultureInfo.InvariantCulture);
          yield return Generated(new KnowledgeId("materials.synthetic-" + item), "Synthetic tool " + item,
            "materials/metals");
        }

        yield return Generated(Shears, "Workshop shears", "materials/equipment",
          new KnowledgeSection("details", "markdown", "A mixed entry."),
          new KnowledgeSection("diagram", "media", "The test image", "test/missing"),
          new KnowledgeSection("recipe", "reference", reference: new KnowledgeReference(Forge, "method")));
        yield return Generated(Forge, "Forge shears", "materials/recipes",
          new KnowledgeSection("method", "markdown", "Heat the metal before shaping."));
      }

      public IEnumerable<KnowledgeRelationship> GetRelationships()
      {
        yield return new KnowledgeRelationship(Forge, "produces", Shears);
      }

      private static KnowledgeContribution Generated(KnowledgeId id, string title, string category,
        params KnowledgeSection[] sections) => new(new KnowledgeEntry(id, "encyclopedia", title, category,
          sections: sections), KnowledgeContributionKind.Generated);
    }
  }
}
