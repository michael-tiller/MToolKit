using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MessagePipe;
using MToolKit.Runtime.Localization;
using R3;

namespace MToolKit.Knowledge.Unity
{
    /// <summary>Supplies locale-specific category, collection, relationship and property labels.</summary>
    public interface IKnowledgeLabelProvider
    {
        bool TryGetLabel(string locale, string key, out string value);
    }

    /// <summary>Owns catalog lifecycle and state for one injected Unity scope.</summary>
    public sealed class KnowledgeRuntime : IDisposable
    {
        private readonly IKnowledgeProvider[] providers;
        private readonly IKnowledgePackageSource[] sources;
        private readonly IKnowledgeLabelProvider[] labels;
        private readonly string fallbackLocale;
        private readonly IPublisher<KnowledgeCatalogChangedMessage> catalogMessages;
        private readonly IPublisher<KnowledgeProgressChangedMessage> progressMessages;
        private readonly SemaphoreSlim refreshGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly IDisposable localeSubscription;
        private KnowledgePackage[] packages;
        private string requestedLocale;
        private bool disposed;

        public KnowledgeRuntime(
            IEnumerable<IKnowledgeProvider> providers,
            IEnumerable<IKnowledgePackageSource> sources,
            ILocalizationService localization = null,
            IEnumerable<IKnowledgeLabelProvider> labels = null,
            string fallbackLocale = "en-US",
            IPublisher<KnowledgeCatalogChangedMessage> catalogMessages = null,
            IPublisher<KnowledgeProgressChangedMessage> progressMessages = null)
        {
            this.providers = providers?.ToArray() ?? throw new ArgumentNullException(nameof(providers));
            this.sources = sources?.ToArray() ?? throw new ArgumentNullException(nameof(sources));
            this.labels = labels?.ToArray() ?? Array.Empty<IKnowledgeLabelProvider>();
            this.fallbackLocale = fallbackLocale;
            this.catalogMessages = catalogMessages;
            this.progressMessages = progressMessages;
            string initialLocale = localization?.GetCurrentLocaleCode();
            requestedLocale = string.IsNullOrWhiteSpace(initialLocale) ? fallbackLocale : initialLocale;
            State.Changed += PublishProgress;
            localeSubscription = localization?.Language.Subscribe(OnLocaleChanged);
        }

        public KnowledgeRegistry Catalog { get; private set; }
        public KnowledgeState State { get; } = new KnowledgeState();
        public KnowledgeAccess Access { get; } = new KnowledgeAccess();
        public string Locale { get; private set; }
        public bool IsReady => Catalog != null && !disposed;

        public event Action CatalogChanged;
        public event Action Disposed;

        /// <summary>Load compiled sources once and publish a catalog when every source validates.</summary>
        public UniTask InitializeAsync(CancellationToken cancellationToken = default) =>
            RefreshAsync(KnowledgeCatalogChange.Initialized, cancellationToken);

        /// <summary>Reproject authoritative gameplay providers using compiled authored content already in memory.</summary>
        public UniTask InvalidateAsync(CancellationToken cancellationToken = default) =>
            RefreshAsync(KnowledgeCatalogChange.ProviderInvalidated, cancellationToken);

        public string Localize(string key, string fallback)
        {
            foreach (var locale in LabelLocales())
            {
                foreach (var provider in labels)
                {
                    if (provider.TryGetLabel(locale, key, out var value) && !string.IsNullOrWhiteSpace(value))
                        return value;
                }
            }
            return fallback;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            State.Changed -= PublishProgress;
            localeSubscription?.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
            Catalog = null;
            packages = null;
            CatalogChanged = null;
            var listeners = Disposed;
            Disposed = null;
            listeners?.Invoke();
        }

        private async UniTask RefreshAsync(KnowledgeCatalogChange change, CancellationToken cancellationToken)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(KnowledgeRuntime));

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            await refreshGate.WaitAsync(linked.Token);
            try
            {
                if (change == KnowledgeCatalogChange.Initialized && IsReady
                    || change == KnowledgeCatalogChange.LocaleChanged
                        && StringComparer.OrdinalIgnoreCase.Equals(Locale, requestedLocale))
                    return;

                var activePackages = packages ?? await LoadPackagesAsync(linked.Token);
                string locale = requestedLocale;
                var selected = activePackages.Select((package, index) =>
                    package.Select(locale, fallbackLocale, "knowledge-package-" + index));
                var registry = KnowledgeRegistry.Build(providers.Concat(selected), Access);
                linked.Token.ThrowIfCancellationRequested();

                var effectiveChange = IsReady ? change : KnowledgeCatalogChange.Initialized;
                packages = activePackages;
                Catalog = registry;
                Locale = locale;
                catalogMessages?.Publish(new KnowledgeCatalogChangedMessage(effectiveChange));
                CatalogChanged?.Invoke();
            }
            finally
            {
                refreshGate.Release();
            }
        }

        private async UniTask<KnowledgePackage[]> LoadPackagesAsync(CancellationToken cancellationToken)
        {
            var loaded = new KnowledgePackage[sources.Length];
            for (int index = 0; index < sources.Length; index++)
            {
                string source = await sources[index].LoadAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(source))
                    throw new InvalidOperationException($"Knowledge package source {index + 1} returned empty content.");
                loaded[index] = KnowledgePackage.Read(source);
            }
            return loaded;
        }

        private IEnumerable<string> LabelLocales() =>
            LocaleChain(Locale ?? requestedLocale).Concat(LocaleChain(fallbackLocale))
                .Append(null).Distinct(StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> LocaleChain(string locale)
        {
            while (!string.IsNullOrEmpty(locale))
            {
                yield return locale;
                int separator = locale.LastIndexOf('-');
                locale = separator > 0 ? locale.Substring(0, separator) : null;
            }
        }

        private void OnLocaleChanged(string locale)
        {
            requestedLocale = string.IsNullOrWhiteSpace(locale) ? fallbackLocale : locale;
            if (IsReady)
                RefreshAsync(KnowledgeCatalogChange.LocaleChanged, default).Forget();
        }

        private void PublishProgress(KnowledgeChange change) =>
            progressMessages?.Publish(new KnowledgeProgressChangedMessage(change));
    }
}
