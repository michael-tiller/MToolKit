using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.AssetLoader.Interfaces;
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
  public sealed class KnowledgeDynamicJourneyTests
  {
    private static readonly KnowledgeId Entry = new KnowledgeId("equipment.fixture");

    [UnityTest]
    public IEnumerator DynamicSelectionsRefreshInPlaceAndLateAssetsReleaseAfterClosing() => UniTask.ToCoroutine(async () =>
    {
      var root = new GameObject("Knowledge Dynamic Test");
      var priorEvents = EventSystem.current;
      var texture = new Texture2D(2, 2);
      var assets = new DelayedAssets();
      var resolver = new FixtureResolver();
      using var runtime = new KnowledgeRuntime(new[] { new FixtureProvider() }, Array.Empty<IKnowledgePackageSource>());
      IObjectResolver container = null;
      try
      {
        EventSystem.current = root.AddComponent<EventSystem>();
        var overlay = new GameObject("Overlay", typeof(RectTransform), typeof(Canvas));
        overlay.transform.SetParent(root.transform, false);
        overlay.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var template = new GameObject("Knowledge", typeof(RectTransform));
        template.transform.SetParent(root.transform, false);
        template.SetActive(false);
        var templateView = template.AddComponent<KnowledgeBrowserView>();

        var builder = new ContainerBuilder();
        builder.RegisterInstance(runtime);
        builder.RegisterInstance<IKnowledgeDynamicResolver>(resolver);
        builder.RegisterInstance<IRuntimeAssetService>(assets);
        builder.RegisterInstance(new Dictionary<ECanvasType, Transform>
          { { ECanvasType.Overlay, overlay.transform } });
        builder.Register<INavigationService, NavigationService>(Lifetime.Singleton);
        builder.Register<IKnowledgeNavigationService>(context =>
          new KnowledgeNavigationService(context.Resolve<INavigationService>(), templateView), Lifetime.Singleton);
        container = builder.Build();
        var stack = container.Resolve<INavigationService>();
        var navigation = container.Resolve<IKnowledgeNavigationService>();

        await runtime.InitializeAsync();
        var originalCatalog = runtime.Catalog;
        await navigation.OpenEntryAsync(Entry);
        Assert.That(stack.TryPeek(ECanvasType.Overlay, out var top), Is.True);
        var browser = (KnowledgeBrowserView)top;
        Assert.That(Labels(browser), Does.Contain("Value 20"));
        Assert.That(Labels(browser).Any(text => text.Contains("No resolver is registered")), Is.True);
        Assert.That(Labels(browser), Does.Not.Contain("Secret value"));

        var stopwatch = Stopwatch.StartNew();
        Button(browser, "dynamic-fixture:select").onClick.Invoke();
        stopwatch.Stop();
        var selectionTime = stopwatch.Elapsed.TotalMilliseconds;
        Assert.That(Labels(browser), Does.Contain("Value 40"));
        Assert.That(runtime.Catalog, Is.SameAs(originalCatalog));

        resolver.UpdateBaseValue(44);
        await UniTask.Yield();
        Assert.That(Labels(browser), Does.Contain("Value 44"));
        Assert.That(resolver.DisposedCount, Is.EqualTo(1));
        Assert.That(runtime.Catalog, Is.SameAs(originalCatalog));
        TestContext.WriteLine(FormattableString.Invariant(
          $"Dynamic resolver draw {resolver.LastRenderMilliseconds:F3} ms. Selection and layout {selectionTime:F3} ms."));

        Button(browser, "dynamic-fixture:load").onClick.Invoke();
        Assert.That(assets.LoadCount, Is.EqualTo(1));
        runtime.Dispose();
        assets.Complete(texture);
        await UniTask.Yield();
        await UniTask.Yield();
        Assert.That(assets.ReleaseCount, Is.EqualTo(1), "A late completion still returns its acquisition to the host.");
        Assert.That(resolver.DisposedCount, Is.EqualTo(2));
        Assert.That(stack.TryPeek(ECanvasType.Overlay, out _), Is.False);
      }
      finally
      {
        container?.Dispose();
        if (priorEvents != null) EventSystem.current = priorEvents;
        root.SetActive(false);
        Object.Destroy(root);
        Object.Destroy(texture);
      }
    });

    private static Button Button(KnowledgeBrowserView browser, string name) =>
      browser.GetComponentsInChildren<Button>().Single(button => button.name == name);

    private static IEnumerable<string> Labels(KnowledgeBrowserView browser) =>
      browser.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text);

    private sealed class FixtureProvider : IKnowledgeProvider
    {
      public string Name => "dynamic-fixture";

      public IEnumerable<KnowledgeContribution> GetEntries()
      {
        var sections = new[]
        {
          new KnowledgeSection("stats", "dynamic", "test=literal", "fixture.stats"),
          new KnowledgeSection("invalid", "dynamic", resource: "fixture.missing")
        };
        yield return new KnowledgeContribution(new KnowledgeEntry(Entry, "encyclopedia", "Fixture", "equipment/tools",
          sections: sections), KnowledgeContributionKind.Generated);
        yield return new KnowledgeContribution(new KnowledgeEntry(new KnowledgeId("fixture.secret"), "document",
          "Secret value", "equipment/tools", visibility: KnowledgeVisibility.Hidden), KnowledgeContributionKind.Generated);
      }

      public IEnumerable<KnowledgeRelationship> GetRelationships() => Array.Empty<KnowledgeRelationship>();
    }

    private sealed class FixtureResolver : IKnowledgeDynamicResolver
    {
      private int value = 20;
      public string Key => "fixture.stats";
      public int DisposedCount { get; private set; }
      public double LastRenderMilliseconds { get; private set; }
      public event Action Invalidated;

      public void UpdateBaseValue(int next)
      {
        value = next;
        Invalidated?.Invoke();
      }

      public UniTask RenderAsync(KnowledgeDynamicRequest request, KnowledgeRenderContext context)
      {
        var timer = Stopwatch.StartNew();
        Assert.That(request.Parameters["test"], Is.EqualTo("literal"));
        Assert.That(context.TryGetEntry(new KnowledgeId("fixture.secret"), out _), Is.False);
        context.OnDispose(() => DisposedCount++);
        var result = context.Region("Value");
        context.Button("dynamic-fixture:select", "Double", () =>
        {
          Draw(value * 2);
          context.RefreshLayout();
        });
        context.Button("dynamic-fixture:load", "Load", () => LoadAsync(context).Forget());
        Draw(value);
        LastRenderMilliseconds = timer.Elapsed.TotalMilliseconds;
        return UniTask.CompletedTask;

        void Draw(int amount) => result.Replace().Text($"Value {amount}");

        static async UniTask LoadAsync(KnowledgeRenderContext render)
        {
          try { await render.LoadAssetAsync<Texture2D>("fixture/late"); }
          catch (OperationCanceledException) when (render.Token.IsCancellationRequested) { }
        }
      }
    }

    private sealed class DelayedAssets : IRuntimeAssetService
    {
      private readonly UniTaskCompletionSource<Object> completion = new UniTaskCompletionSource<Object>();
      public int LoadCount { get; private set; }
      public int ReleaseCount { get; private set; }

      public async UniTask<T> LoadAsync<T>(string key, CancellationToken token = default) where T : Object
      {
        LoadCount++;
        return await completion.Task as T;
      }

      public void Complete(Object asset) => completion.TrySetResult(asset);
      public void Release(Object asset) => ReleaseCount++;
    }
  }
}
