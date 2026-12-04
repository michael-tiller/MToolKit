using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MessagePipe;
using MToolKit.Runtime.AssetLoader.Interfaces;
using MToolKit.Runtime.Core.Abstractions;
using MToolKit.Runtime.Core.Interfaces;
using MToolKit.Runtime.Localization;
using MToolKit.Runtime.Persistence;
using MToolKit.Runtime.Persistence.Interfaces;
using MToolKit.Runtime.Persistence.Migration;
using UnityEngine;
using VContainer;

namespace MToolKit.Knowledge.Unity
{
    /// <summary>Opt-in runtime plugin. Install a presentation plugin in the consuming navigation scope.</summary>
    public sealed class KnowledgePlugin : AbstractRuntimePlugin, IDependencyDeclaration
    {
        [SerializeField] private TextAsset package;
        [SerializeField] private string packageAddress;
        [SerializeField] private string fallbackLocale = "en-US";
        [SerializeField] private KnowledgeSaveScope saveScope;
        [SerializeField] private string saveSlot;

        private KnowledgeRuntime runtime;
        private KnowledgeSaveController persistence;
        private SaveSystemCoordinator coordinator;
        private bool registered;

        public IEnumerable<Type> RequiredServices
        {
            get
            {
                yield return typeof(KnowledgeRuntime);
                if (!string.IsNullOrWhiteSpace(packageAddress))
                    yield return typeof(IAssetLoader);
                if (saveScope != KnowledgeSaveScope.None)
                {
                    yield return typeof(IES3Service);
                    yield return typeof(IProfileManager);
                    yield return typeof(SaveSystemCoordinator);
                }
            }
        }

        public IEnumerable<Type> OptionalServices => new[] { typeof(ILocalizationService), typeof(ITruncationReporter) };

        public void Configure(TextAsset localPackage, KnowledgeSaveScope scope = KnowledgeSaveScope.None,
            string slot = null, string fallback = "en-US", string address = null)
        {
            if (registered)
                throw new InvalidOperationException("Configure Knowledge before registration.");
            package = localPackage;
            packageAddress = address;
            saveScope = scope;
            saveSlot = slot;
            fallbackLocale = fallback;
        }

        public override void Register(IContainerBuilder builder)
        {
            registered = true;
            var messageOptions = new MessagePipeOptions();
            builder.RegisterMessageBroker<KnowledgeCatalogChangedMessage>(messageOptions);
            builder.RegisterMessageBroker<KnowledgeProgressChangedMessage>(messageOptions);
            builder.RegisterInstance(this).AsSelf();
            builder.Register(CreateRuntime, Lifetime.Singleton);
            if (saveScope != KnowledgeSaveScope.None)
                builder.Register(CreatePersistence, Lifetime.Singleton);
        }

        public override void PerformSetup(IObjectResolver resolver)
        {
            runtime ??= resolver.Resolve<KnowledgeRuntime>();
            if (saveScope == KnowledgeSaveScope.None || persistence != null)
                return;

            persistence = resolver.Resolve<KnowledgeSaveController>();
            coordinator = resolver.Resolve<SaveSystemCoordinator>();
            coordinator.RegisterLocalController(persistence);
        }

        public override async UniTask PerformRuntimeInitializationAsync(IObjectResolver resolver, CancellationToken ct = default)
        {
            if (isRuntimeInitialized)
                return;

            PerformSetup(resolver);
            var initializingRuntime = runtime;
            if (saveScope == KnowledgeSaveScope.Profile)
                await persistence.LoadAsync(ct);
            if (!ReferenceEquals(runtime, initializingRuntime))
                return;
            await initializingRuntime.InitializeAsync(ct);
            isRuntimeInitialized = initializingRuntime.IsReady;
        }

        public override void Shutdown()
        {
            if (persistence != null)
            {
                coordinator?.UnregisterLocalController(persistence);
                persistence.Dispose();
                persistence = null;
                coordinator = null;
            }

            runtime?.Dispose();
            runtime = null;
            isRuntimeInitialized = false;
            base.Shutdown();
        }

        private void OnDestroy() => Shutdown();

        private KnowledgeRuntime CreateRuntime(IObjectResolver resolver)
        {
            var configuredSources = resolver.Resolve<IEnumerable<IKnowledgePackageSource>>().ToList();
            if (package != null)
                configuredSources.Add(new TextAssetKnowledgePackageSource(package));
            if (!string.IsNullOrWhiteSpace(packageAddress))
                configuredSources.Add(new AddressableKnowledgePackageSource(resolver.Resolve<IAssetLoader>(), packageAddress));
            resolver.TryResolve<ILocalizationService>(out var localization);
            return new KnowledgeRuntime(
                resolver.Resolve<IEnumerable<IKnowledgeProvider>>(), configuredSources, localization,
                resolver.Resolve<IEnumerable<IKnowledgeLabelProvider>>(), fallbackLocale,
                resolver.Resolve<IPublisher<KnowledgeCatalogChangedMessage>>(),
                resolver.Resolve<IPublisher<KnowledgeProgressChangedMessage>>());
        }

        private KnowledgeSaveController CreatePersistence(IObjectResolver resolver)
        {
            resolver.TryResolve<ITruncationReporter>(out var reporter);
            return new KnowledgeSaveController(resolver.Resolve<KnowledgeRuntime>().State, resolver.Resolve<IES3Service>(),
                new KnowledgeSaveMigrator(log, reporter), saveScope, saveSlot, resolver.Resolve<IProfileManager>());
        }
    }
}
