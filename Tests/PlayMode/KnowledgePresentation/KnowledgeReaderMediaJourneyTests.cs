using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Knowledge.Unity;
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
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Presentation.Tests
{
  public sealed class KnowledgeReaderMediaJourneyTests
  {
    private static readonly KnowledgeId Book = new("lore.journal");
    private static readonly KnowledgeId Recording = new("lore.recording");

    [UnityTest]
    public IEnumerator SequenceCanSkipReplayCompleteAndReviewTheSameEntry() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture();
        await fixture.Runtime.InitializeAsync();
        await fixture.Routes.OpenReaderAsync(Book, KnowledgeReadingMode.InformationSequence);
        Assert.That(fixture.HasText("First worksheet."), Is.True);
        Assert.That(fixture.HasText("Second worksheet."), Is.False);

        fixture.Click("reader:skip");
        await UniTask.NextFrame();
        Assert.That(fixture.HasOpenBrowser, Is.False);
        Assert.That(fixture.Runtime.State.IsRead(Book), Is.False);

        await fixture.Routes.OpenReaderAsync(Book, KnowledgeReadingMode.InformationSequence);
        fixture.Click("reader:next");
        Assert.That(fixture.HasText("Second worksheet."), Is.True);
        fixture.Click("reader:skip");
        await UniTask.NextFrame();
        Assert.That(fixture.HasOpenBrowser, Is.False);

        await fixture.Routes.OpenReaderAsync(Book, KnowledgeReadingMode.InformationSequence);
        fixture.Click("reader:next");
        fixture.Click("reader:previous");
        Assert.That(fixture.HasText("First worksheet."), Is.True);
        fixture.Click("reader:next");
        fixture.Click("reader:done");
        await UniTask.NextFrame();
        Assert.That(fixture.HasOpenBrowser, Is.False);

        await fixture.Routes.OpenReaderAsync(Book, KnowledgeReadingMode.InformationPopup);
        Assert.That(fixture.HasText("First worksheet."), Is.True);
        Assert.That(fixture.HasText("Second worksheet."), Is.True);
        fixture.Click("reader:skip");
        await UniTask.NextFrame();

        await fixture.Routes.OpenReaderAsync(Book, KnowledgeReadingMode.Paginated, "second");
        Assert.That(fixture.HasText("First worksheet."), Is.False);
        Assert.That(fixture.HasText("Second worksheet."), Is.True);
        Assert.That(fixture.HasText("Locked worksheet."), Is.False);
        fixture.Click("back");
        await UniTask.NextFrame();

        await fixture.Routes.OpenEntryAsync(Book);
        Assert.That(fixture.HasText("First worksheet."), Is.True);
        Assert.That(fixture.HasText("Second worksheet."), Is.True);
        Assert.That(fixture.Runtime.State.IsRead(Book), Is.False);
        Assert.That(fixture.Runtime.State.IsDiscovered(Book), Is.False);
      });

    [UnityTest]
    public IEnumerator TranscriptIsVisibleDuringLoadAndLateClipIsReleasedOnDismissal() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture(useMediaOverride: true);
        await fixture.Runtime.InitializeAsync();
        await fixture.Routes.OpenEntryAsync(Recording);
        Assert.That(fixture.HasText("The foundry keeper left a recording."), Is.True);
        Assert.That(fixture.Loader.PendingCount, Is.EqualTo(1));

        fixture.Click("back");
        await UniTask.NextFrame();
        fixture.Loader.Complete();
        await UniTask.NextFrame();
        Assert.That(fixture.Loader.ReleaseCount, Is.EqualTo(1));
        Assert.That(fixture.HasOpenBrowser, Is.False);
      });

    [UnityTest]
    public IEnumerator OpeningAndClosingAudioStopsPlaybackAndReleasesEachLoad() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture();
        await fixture.Runtime.InitializeAsync();
        for (int index = 1; index <= 2; index++)
        {
          await fixture.Routes.OpenEntryAsync(Recording);
          fixture.Loader.Complete();
          await UniTask.NextFrame();
          var source = fixture.Browser.GetComponentInChildren<AudioSource>();
          Assert.That(source, Is.Not.Null);
          Assert.That(source.clip, Is.SameAs(fixture.Loader.Clip));
          fixture.Click("audio:play:log");
          fixture.Click("audio:play:log");
          fixture.Click("audio:play:log");
          fixture.Click("back");
          await UniTask.NextFrame();
          Assert.That(source == null, Is.True);
          Assert.That(fixture.Loader.ReleaseCount, Is.EqualTo(index));
          Assert.That(fixture.Runtime.State.IsRead(Recording), Is.False);
        }
      });

    [UnityTest]
    public IEnumerator MissingRecordingPreservesTranscriptAndDisablesPlayback() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture();
        await fixture.Runtime.InitializeAsync();
        await fixture.Routes.OpenEntryAsync(Recording);
        fixture.Loader.CompleteMissing();
        await UniTask.NextFrame();

        Assert.That(fixture.HasText("The foundry keeper left a recording."), Is.True);
        Assert.That(fixture.HasText("Audio unavailable."), Is.True);
        Assert.That(fixture.HasButton("audio:play:log"), Is.False);
      });

    [UnityTest]
    public IEnumerator DisposingTheRuntimeStopsPlayingAudioAndReleasesTheClip() =>
      UniTask.ToCoroutine(async () =>
      {
        using var fixture = new Fixture();
        await fixture.Runtime.InitializeAsync();
        await fixture.Routes.OpenEntryAsync(Recording);
        fixture.Loader.Complete();
        await UniTask.NextFrame();
        var source = fixture.Browser.GetComponentInChildren<AudioSource>();
        fixture.Click("audio:play:log");

        fixture.Runtime.Dispose();
        await UniTask.NextFrame();
        Assert.That(source == null, Is.True);
        Assert.That(fixture.Loader.ReleaseCount, Is.EqualTo(1));
      });

    private sealed class Fixture : IDisposable
    {
      private readonly GameObject root = new("Knowledge reader tests");
      private readonly EventSystem previousEvents = EventSystem.current;
      private readonly IObjectResolver scope;
      private readonly INavigationService navigation;

      public Fixture(bool useMediaOverride = false)
      {
        EventSystem.current = root.AddComponent<EventSystem>();
        var overlay = new GameObject("Reader overlay", typeof(RectTransform), typeof(Canvas));
        overlay.transform.SetParent(root.transform, false);
        overlay.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var template = new GameObject("Reader template", typeof(RectTransform));
        template.transform.SetParent(root.transform, false);
        template.SetActive(false);
        var browser = template.AddComponent<KnowledgeBrowserView>();

        Runtime = new KnowledgeRuntime(new[] { new Provider() }, Array.Empty<IKnowledgePackageSource>());
        Loader = new DeferredLoader();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(Runtime);
        if (useMediaOverride) builder.RegisterInstance(new KnowledgePresentationAssets(Loader));
        else builder.RegisterInstance<IRuntimeAssetService>(Loader);
        builder.RegisterInstance(new Dictionary<ECanvasType, Transform> { [ECanvasType.Overlay] = overlay.transform });
        builder.Register<INavigationService, NavigationService>(Lifetime.Singleton);
        builder.Register(resolver => new KnowledgeNavigationService(resolver.Resolve<INavigationService>(), browser),
          Lifetime.Singleton);
        scope = builder.Build();
        navigation = scope.Resolve<INavigationService>();
        Routes = scope.Resolve<KnowledgeNavigationService>();
      }

      public KnowledgeRuntime Runtime { get; }
      public DeferredLoader Loader { get; }
      public KnowledgeNavigationService Routes { get; }
      public bool HasOpenBrowser => navigation.TryPeek(ECanvasType.Overlay, out _);
      public KnowledgeBrowserView Browser => navigation.TryPeek(ECanvasType.Overlay, out var top)
        ? (KnowledgeBrowserView)top
        : throw new InvalidOperationException("The Knowledge browser is closed.");

      public bool HasText(string value) =>
        Browser.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == value);
      public bool HasButton(string id) => GetButton(id) != null;
      public void Click(string id)
      {
        var button = GetButton(id);
        Assert.That(button, Is.Not.Null, id);
        button.onClick.Invoke();
      }

      public void Dispose()
      {
        root.SetActive(false);
        Object.Destroy(root);
        if (previousEvents != null && previousEvents.isActiveAndEnabled)
          EventSystem.current = previousEvents;
        scope.Dispose();
        Runtime.Dispose();
        Object.Destroy(Loader.Clip);
      }

      private Button GetButton(string id) =>
        Browser.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == id);
    }

    private sealed class DeferredLoader : IRuntimeAssetService
    {
      private readonly Queue<UniTaskCompletionSource<Object>> pending = new();

      public AudioClip Clip { get; } = AudioClip.Create("Test audio", 16000, 1, 8000, false);
      public int PendingCount => pending.Count;
      public int ReleaseCount { get; private set; }

      public async UniTask<T> LoadAsync<T>(string key, CancellationToken token = default) where T : Object
      {
        var next = new UniTaskCompletionSource<Object>();
        pending.Enqueue(next);
        return (T)await next.Task;
      }

      public void Complete() => pending.Dequeue().TrySetResult(Clip);
      public void CompleteMissing() => pending.Dequeue().TrySetResult(null);
      public void Release(Object asset) => ReleaseCount++;
    }

    private sealed class Provider : IKnowledgeProvider
    {
      public string Name => "Readers";

      public IEnumerable<KnowledgeContribution> GetEntries()
      {
        yield return new KnowledgeContribution(new KnowledgeEntry(Book, "document", "Journal", "lore", sections: new[]
        {
          new KnowledgeSection("first", "markdown", "First worksheet."),
          new KnowledgeSection("second", "markdown", "Second worksheet."),
          new KnowledgeSection("locked", "markdown", "Locked worksheet.", requiresDiscovery: true)
        }), KnowledgeContributionKind.Generated);

        yield return new KnowledgeContribution(new KnowledgeEntry(Recording, "document", "Recording", "lore", sections: new[]
        {
          new KnowledgeSection("log", "audio", "The foundry keeper left a recording.", "Workshop/test-audio")
        }), KnowledgeContributionKind.Generated);
      }

      public IEnumerable<KnowledgeRelationship> GetRelationships() => Array.Empty<KnowledgeRelationship>();
    }
  }
}
