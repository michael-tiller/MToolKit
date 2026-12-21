using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MessagePipe;
using MToolKit.Runtime.Localization;
using NUnit.Framework;
using R3;
using UnityEngine;
using VContainer;
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Tests
{
    public sealed class KnowledgeRuntimeTests
    {
        [Test]
        public void PluginRegistersHeadlessRuntimeAndBridgesCatalogAndProgress()
        {
            var host = new GameObject("Knowledge plugin test");
            var plugin = host.AddComponent<KnowledgePlugin>();
            try
            {
                var builder = new ContainerBuilder();
                builder.RegisterMessagePipe();
                builder.RegisterInstance<IKnowledgeProvider>(new MaterialProvider());
                plugin.Register(builder);
                using var scope = builder.Build();
                var runtime = scope.Resolve<KnowledgeRuntime>();
                var observed = new List<KnowledgeCatalogChangedMessage>();
                using var catalogEvents = scope.Resolve<ISubscriber<KnowledgeCatalogChangedMessage>>()
                    .Subscribe(observed.Add);
                var changes = new List<KnowledgeProgressChangedMessage>();
                using var progressEvents = scope.Resolve<ISubscriber<KnowledgeProgressChangedMessage>>()
                    .Subscribe(changes.Add);

                plugin.PerformSetup(scope);
                plugin.PerformRuntimeInitializationAsync(scope).GetAwaiter().GetResult();
                Assert.That(runtime.IsReady, Is.True);
                Assert.That(runtime.Catalog.Find(MaterialProvider.Id).Entry.Title, Is.EqualTo("Iron"));

                runtime.State.Discover(MaterialProvider.Id);
                runtime.State.Discover(MaterialProvider.Id);
                Assert.That(observed.Count, Is.EqualTo(1));
                Assert.That(changes.Count, Is.EqualTo(1));

                plugin.Shutdown();
                Assert.That(runtime.IsReady, Is.False);
                runtime.State.MarkRead(MaterialProvider.Id);
                Assert.That(changes.Count, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void RefreshesProviderDataWithTheSameProgressAndKeepsLastGoodCatalogOnFailure()
        {
            var provider = new MaterialProvider();
            using var runtime = new KnowledgeRuntime(new[] { provider }, Array.Empty<IKnowledgePackageSource>());
            runtime.InitializeAsync().GetAwaiter().GetResult();
            runtime.State.MarkRead(MaterialProvider.Id);

            provider.Density = "7.9";
            runtime.InvalidateAsync().GetAwaiter().GetResult();

            var article = runtime.Catalog.Find(MaterialProvider.Id).Entry;
            Assert.That(article.Sections[0].Content, Is.EqualTo("Density|7.9"));
            Assert.That(runtime.State.Capture().Read, Is.EqualTo(new[] { MaterialProvider.Id.Value }));

            provider.Density = null;
            Assert.Throws<InvalidOperationException>(() => runtime.InvalidateAsync().GetAwaiter().GetResult());
            Assert.That(runtime.IsReady, Is.True);
            Assert.That(runtime.Catalog.Find(MaterialProvider.Id).Entry, Is.SameAs(article));
        }

        [Test]
        public void MissingPackageFailsWithoutPublishingReadiness()
        {
            using var runtime = new KnowledgeRuntime(Array.Empty<IKnowledgeProvider>(), new[] { new EmptyPackage() });
            Assert.Throws<InvalidOperationException>(() => runtime.InitializeAsync().GetAwaiter().GetResult());
            Assert.That(runtime.IsReady, Is.False);
            Assert.That(runtime.Catalog, Is.Null);
        }

        [Test]
        public void LocaleChangeUsesAuthoredVariantsAndLabelsWithoutResettingProgress()
        {
            const string id = "research.lens";
            string Document(string locale, string title) =>
                $"---\nschema: 1\nid: {id}\ntype: document\ntitle: {title}\ncategory: research\nvisibility: hidden\nlocale: {locale}\n---\n";
            var json = KnowledgePackage.Compile(new Dictionary<string, string>
            {
                ["notes/en.md"] = Document("en", "Lens"),
                ["notes/fr.md"] = Document("fr", "Lentille")
            }).Write();
            var asset = new TextAsset(json);
            using var localization = new TestLocalization();
            try
            {
                using var runtime = new KnowledgeRuntime(Array.Empty<IKnowledgeProvider>(),
                    new[] { new TextAssetKnowledgePackageSource(asset) }, localization,
                    new[] { new TestLabels() });
                var note = new KnowledgeId(id);
                runtime.InitializeAsync().GetAwaiter().GetResult();
                runtime.State.Discover(note);
                runtime.State.MarkRead(note);
                Assert.That(runtime.Catalog.Find(note, runtime.State).Entry.Title, Is.EqualTo("Lens"));

                localization.SetNewLocale("fr-CA");
                Assert.That(runtime.Locale, Is.EqualTo("fr-CA"));
                Assert.That(runtime.Catalog.Find(note, runtime.State).Entry.Title, Is.EqualTo("Lentille"));
                Assert.That(runtime.Localize("category.research", "Research"), Is.EqualTo("Recherche"));
                Assert.That(runtime.State.IsDiscovered(note), Is.True);
                Assert.That(runtime.State.IsRead(note), Is.True);

                localization.SetNewLocale("de");
                Assert.That(runtime.Catalog.Find(note, runtime.State).Entry.Title, Is.EqualTo("Lens"));
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        private sealed class EmptyPackage : IKnowledgePackageSource
        {
            public UniTask<string> LoadAsync(CancellationToken cancellationToken) => UniTask.FromResult<string>(null);
        }

        private sealed class TestLabels : IKnowledgeLabelProvider
        {
            public bool TryGetLabel(string locale, string key, out string value)
            {
                value = locale == "fr" && key == "category.research" ? "Recherche" : null;
                return value != null;
            }
        }

        private sealed class TestLocalization : ILocalizationService, IDisposable
        {
            private readonly ReactiveProperty<string> language = new ReactiveProperty<string>("en");
            public bool IsInitialized => true;
            public Observable<string> Language => language;
            public string GetCurrentLocaleCode() => language.Value;
            public void InitializeLocalization() { }
            public List<string> GetAvailableLocaleCodes() => new List<string> { "en", "fr-CA", "de" };

            public bool SetNewLocale(string languageCode)
            {
                language.Value = languageCode;
                return true;
            }

            public void Dispose() => language.Dispose();
        }

        private sealed class MaterialProvider : IKnowledgeProvider
        {
            public static readonly KnowledgeId Id = new KnowledgeId("materials.iron");
            public string Name => "test-materials";
            public string Density { get; set; } = "7.8";

            public IEnumerable<KnowledgeContribution> GetEntries()
            {
                if (Density == null)
                    throw new InvalidOperationException("Synthetic provider failed.");
                yield return new KnowledgeContribution(new KnowledgeEntry(Id, "encyclopedia", "Iron", "materials",
                    sections: new[] { new KnowledgeSection("stats", "properties", "Density|" + Density) }),
                    KnowledgeContributionKind.Generated);
            }

            public IEnumerable<KnowledgeRelationship> GetRelationships() => Array.Empty<KnowledgeRelationship>();
        }
    }
}
