using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Persistence.Enums;
using MToolKit.Runtime.Persistence.Interfaces;
using MToolKit.Runtime.Persistence.Migration;
using R3;
using UnityEngine;
using UnityEngine.Scripting;

namespace MToolKit.Knowledge.Unity
{
    public enum KnowledgeSaveScope
    {
        None,
        Profile,
        Save
    }

    [Serializable, Preserve]
    public sealed class KnowledgeSavedSection
    {
        public string EntryId;
        public string SectionId;
    }

    [Serializable, Preserve]
    public sealed class KnowledgeSaveData : ISchemaStampedSaveData
    {
        [field: SerializeField]
        public int SaveVersion { get; set; }
        [field: SerializeField]
        public string SaveSchemaHash { get; set; }
        public string[] Discovered;
        public string[] Read;
        public KnowledgeSavedSection[] Revealed;
    }

    public sealed class KnowledgeSaveMigrator : ForwardMigrator<KnowledgeSaveData>
    {
        public KnowledgeSaveMigrator(Serilog.ILogger logger, ITruncationReporter reporter = null)
            : base(logger, reporter ?? NullTruncationReporter.Instance)
        {
        }

        public override int CurrentSchemaVersion => 2;
        public override int MinimumSupportedVersion => 1;
        protected override Type[] SchemaRoots => new[] { typeof(KnowledgeSaveData) };
        protected override IEnumerable<string> NamespacePrefixes => new[] { typeof(KnowledgeRevelation).Namespace };
        protected override string DomainKey => "Knowledge";

        protected override void EnsureContainers(KnowledgeSaveData data)
        {
            data.Discovered ??= Array.Empty<string>();
            data.Read ??= Array.Empty<string>();
            data.Revealed ??= Array.Empty<KnowledgeSavedSection>();
        }

        protected override bool Normalize(KnowledgeSaveData data) => false;
    }

    /// <summary>Persists stable progress identifiers using the active MToolKit profile and save coordinator.</summary>
    public sealed class KnowledgeSaveController : ISaveDomainController, IDisposable
    {
        private readonly KnowledgeState state;
        private readonly IES3Service storage;
        private readonly IForwardMigrator<KnowledgeSaveData> migrator;
        private readonly KnowledgeSaveScope scope;
        private readonly IProfileManager profiles;
        private readonly IDisposable profileSubscription;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private string profile;
        private string slot;
        private int generation;
        private bool disposed;

        public KnowledgeSaveController(KnowledgeState state, IES3Service storage,
            IForwardMigrator<KnowledgeSaveData> migrator, KnowledgeSaveScope scope, string slot = null,
            IProfileManager profiles = null)
        {
            this.state = state ?? throw new ArgumentNullException(nameof(state));
            this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
            this.migrator = migrator ?? throw new ArgumentNullException(nameof(migrator));
            if (scope != KnowledgeSaveScope.Profile && scope != KnowledgeSaveScope.Save)
                throw new ArgumentOutOfRangeException(nameof(scope));
            this.scope = scope;
            this.profiles = profiles;
            this.slot = NormalizeSlot(slot);
            profile = profiles?.CurrentProfile.Value;
            profileSubscription = profiles?.CurrentProfile.Subscribe(OnProfileChanged);
        }

        public ESaveDomain Domain => scope == KnowledgeSaveScope.Profile ? ESaveDomain.Settings : ESaveDomain.Player;

        private bool HasOwner => profiles == null || !string.IsNullOrWhiteSpace(profile);
        private string SaveKey => scope == KnowledgeSaveScope.Profile
            ? "mtoolkit.knowledge.profile"
            : "mtoolkit.knowledge.save." + slot;

        /// <summary>Bind the save-specific owner and clear the previous owner's in-memory state.</summary>
        public void SetSaveSlot(string saveSlot)
        {
            if (scope != KnowledgeSaveScope.Save)
                throw new InvalidOperationException("A save slot can only be assigned to save-scoped progress.");
            string next = NormalizeSlot(saveSlot);
            if (StringComparer.Ordinal.Equals(slot, next))
                return;
            slot = next;
            ClearOwner();
        }

        // Profile-only progress must not tell a new game that a world save exists.
        public bool HasSaveData() => !disposed && HasOwner && scope == KnowledgeSaveScope.Save && storage.KeyExists(SaveKey);

        public async UniTask SaveAsync(CancellationToken ct = default)
        {
            if (!HasOwner)
                return;
            using var linked = CreateOperation(ct);
            linked.Token.ThrowIfCancellationRequested();
            var snapshot = state.Capture();
            var data = new KnowledgeSaveData
            {
                Discovered = snapshot.Discovered,
                Read = snapshot.Read,
                Revealed = snapshot.Revealed.Select(section => new KnowledgeSavedSection
                {
                    EntryId = section.EntryId,
                    SectionId = section.SectionId
                }).ToArray()
            };
            migrator.PrepareForSave(data);
            await storage.SaveAsync(SaveKey, data, linked.Token);
        }

        public async UniTask LoadAsync(CancellationToken ct = default)
        {
            if (!HasOwner)
                return;
            using var linked = CreateOperation(ct);
            int current = generation;
            // Batched ES3 writes use the framework's object envelope.
            var content = await storage.LoadAsync<object>(SaveKey, null, linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            if (current != generation)
                return;
            if (content == null)
            {
                state.Reset();
                return;
            }

            if (!(content is KnowledgeSaveData data))
                throw new InvalidOperationException("Knowledge progress was saved with an unexpected data type.");

            var outcome = migrator.MigrateForLoad(data, data.SaveVersion, data.SaveSchemaHash);
            if (outcome == MigrationOutcome.RefusedFatal)
                throw new InvalidOperationException("Knowledge progress could not be restored because its save schema was refused.");

            state.Restore(new KnowledgeProgress
            {
                Discovered = data.Discovered,
                Read = data.Read,
                Revealed = data.Revealed.Select(section => section == null ? null : new KnowledgeRevelation
                {
                    EntryId = section.EntryId,
                    SectionId = section.SectionId
                }).ToArray()
            });
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            profileSubscription?.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
        }

        private CancellationTokenSource CreateOperation(CancellationToken token)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(KnowledgeSaveController));
            return CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        }

        private void OnProfileChanged(string next)
        {
            if (StringComparer.Ordinal.Equals(profile, next))
                return;
            profile = next;
            ClearOwner();
            if (scope == KnowledgeSaveScope.Profile && HasOwner)
                LoadAsync().Forget();
        }

        private void ClearOwner()
        {
            generation++;
            state.Reset();
        }

        private static string NormalizeSlot(string value) => string.IsNullOrEmpty(value)
            ? "default"
            : new KnowledgeId(value).Value;
    }
}
