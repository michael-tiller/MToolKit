using System;
using System.IO;
using NUnit.Framework;
using MToolKit.Runtime.Persistence.ES3Integration;
using MToolKit.Runtime.Persistence.Migration;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Tests
{
    public sealed class KnowledgePersistenceTests
    {
        private static readonly KnowledgeId Entry = new KnowledgeId("research.notebook");

        [Test]
        public void Es3RoundTripAndScopedResetPreserveIndependentProgress()
        {
            WithProfiles((store, profiles) =>
            {
                var migrator = new KnowledgeSaveMigrator(Serilog.Log.Logger);
                var profile = new KnowledgeState();
                using var profileController = new KnowledgeSaveController(profile, store, migrator,
                    KnowledgeSaveScope.Profile, profiles: profiles);
                var save = new KnowledgeState();
                using var saveController = new KnowledgeSaveController(save, store, migrator,
                    KnowledgeSaveScope.Save, "campaign-one", profiles);
                profile.Discover(Entry);
                save.Discover(Entry);
                save.Reveal(Entry, "observations");
                save.MarkRead(Entry);
                store.BeginSaveBatch();
                try
                {
                    profileController.SaveAsync().GetAwaiter().GetResult();
                    saveController.SaveAsync().GetAwaiter().GetResult();
                }
                finally
                {
                    store.EndSaveBatch();
                }

                profile.Reset();
                save.Reset();
                profileController.LoadAsync().GetAwaiter().GetResult();
                saveController.LoadAsync().GetAwaiter().GetResult();
                Assert.That(profile.Capture().Discovered, Is.EqualTo(new[] { Entry.Value }));
                Assert.That(profile.Capture().Read, Is.Empty);
                Assert.That(save.Capture().Read, Is.EqualTo(new[] { Entry.Value }));
                Assert.That(save.Capture().Revealed[0].SectionId, Is.EqualTo("observations"));

                saveController.SetSaveSlot("campaign-two");
                saveController.LoadAsync().GetAwaiter().GetResult();
                Assert.That(save.IsDiscovered(Entry), Is.False);
                Assert.That(profile.IsDiscovered(Entry), Is.True);
                saveController.SetSaveSlot("campaign-one");
                saveController.LoadAsync().GetAwaiter().GetResult();
                Assert.That(save.IsDiscovered(Entry), Is.True);
            });
        }

        [Test]
        public void ProfileSwitchClearsAndRestoresOnlyOwnedProgress()
        {
            WithProfiles((store, profiles) =>
            {
                var state = new KnowledgeState();
                using var controller = new KnowledgeSaveController(state, store,
                    new KnowledgeSaveMigrator(Serilog.Log.Logger), KnowledgeSaveScope.Profile, profiles: profiles);
                state.Discover(Entry);
                controller.SaveAsync().GetAwaiter().GetResult();

                Assert.That(profiles.LoadProfileAsync("research-b").GetAwaiter().GetResult(), Is.True);
                Assert.That(state.IsDiscovered(Entry), Is.False);
                Assert.That(profiles.LoadProfileAsync("research-a").GetAwaiter().GetResult(), Is.True);
                Assert.That(state.IsDiscovered(Entry), Is.True);
                profiles.CloseCurrentProfile();
                Assert.That(state.IsDiscovered(Entry), Is.False);
            });
        }

        [Test]
        public void MigrationPreservesOldDiscoveryAndInitializesNewState()
        {
            var migrator = new KnowledgeSaveMigrator(Serilog.Log.Logger);
            var data = new KnowledgeSaveData
            {
                SaveVersion = 1,
                SaveSchemaHash = "e59484b509bc",
                Discovered = new[] { Entry.Value }
            };
            var outcome = migrator.MigrateForLoad(data, data.SaveVersion, data.SaveSchemaHash);
            Assert.That(outcome, Is.EqualTo(MigrationOutcome.Migrated));
            Assert.That(data.SaveVersion, Is.EqualTo(migrator.CurrentSchemaVersion));
            Assert.That(data.Discovered, Is.EqualTo(new[] { Entry.Value }));
            Assert.That(data.Read, Is.Empty);
            Assert.That(data.Revealed, Is.Empty);
        }

        private static void WithProfiles(Action<ProfileAwareES3Service, ProfileManager> test)
        {
            var directory = Path.Combine(Path.GetTempPath(), "mtk-knowledge-" + Guid.NewGuid().ToString("N"));
            var config = ScriptableObject.CreateInstance<ES3SaveConfig>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SaveFixtureConfig(directory)), config);
            try
            {
                using var baseStore = new ES3SaveService(config.GetSaveFilePath(), config);
                using var profiles = new ProfileManager(baseStore, config);
                using var store = new ProfileAwareES3Service(config, profiles);
                Assert.That(profiles.CreateProfile("research-a"), Is.True);
                Assert.That(profiles.CreateProfile("research-b"), Is.True);
                Assert.That(profiles.LoadProfileAsync("research-a").GetAwaiter().GetResult(), Is.True);
                test(store, profiles);
            }
            finally
            {
                Object.DestroyImmediate(config);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Serializable]
        private sealed class SaveFixtureConfig
        {
            public string saveDirectory;

            public SaveFixtureConfig(string directory) => saveDirectory = directory;
        }
    }
}
