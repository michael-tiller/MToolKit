using System;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeProgressTests
    {
        private static readonly KnowledgeId Note = new KnowledgeId("research.prism-notes");
        private static readonly KnowledgeId Library = new KnowledgeId("lore.library");
        private static readonly KnowledgeId Removed = new KnowledgeId("research.removed");

        [Test]
        public void SnapshotRoundTripsDiscoveryRevelationAndReadWithoutCrossScopeEffects()
        {
            var profile = new KnowledgeState();
            var slot = new KnowledgeState();
            var changed = 0;
            profile.Changed += change => changed++;

            Assert.That(profile.Discover(Note), Is.True);
            Assert.That(profile.Discover(Note), Is.False);
            Assert.That(profile.Reveal(Note, "sealed"), Is.True);
            Assert.That(profile.Reveal(Note, "sealed"), Is.False);
            Assert.That(profile.MarkRead(Note), Is.True);
            Assert.That(profile.MarkRead(Note), Is.False);
            Assert.That(changed, Is.EqualTo(3));

            profile.Discover(Removed);
            var snapshot = profile.Capture();
            slot.Restore(snapshot);
            Assert.That(slot.IsDiscovered(Removed), Is.True);
            Assert.That(slot.IsRevealed(Note, "sealed"), Is.True);
            Assert.That(slot.IsRead(Note), Is.True);

            slot.Reset();
            Assert.That(slot.IsDiscovered(Note), Is.False);
            Assert.That(profile.IsRevealed(Note, "sealed"), Is.True);
            Assert.That(profile.IsRead(Note), Is.True);
        }

        [Test]
        public void MalformedRestorePreservesThePreviousScope()
        {
            var state = new KnowledgeState();
            state.Discover(Note);

            Assert.Throws<ArgumentException>(() => state.Restore(new KnowledgeProgress
            {
                Discovered = new[] { Library.Value },
                Revealed = new[] { new KnowledgeRevelation { EntryId = Library.Value, SectionId = "not/an/id" } }
            }));
            Assert.That(state.IsDiscovered(Note), Is.True);
            Assert.That(state.IsDiscovered(Library), Is.False);
        }

        [Test]
        public void ReadingDoesNotRevealSectionsAndLinksRequireAVisibleAnchor()
        {
            var catalog = MakeCatalog();
            var state = new KnowledgeState();
            state.Discover(Note);
            state.MarkRead(Note);

            Assert.That(catalog.Find(Note, state).Entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body" }));
            Assert.That(catalog.Find(Library, state).Entry.Sections, Is.Empty);
            state.Reveal(Note, "sealed");
            Assert.That(catalog.Find(Note, state).Entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "sealed" }));
            Assert.That(catalog.Find(Library, state).Entry.Sections.Single().Id, Is.EqualTo("prism-link"));
        }

        [Test]
        public void LocalizedSearchTracksDiscoveryAndRevelationIncrementally()
        {
            var catalog = MakeCatalog();
            var state = new KnowledgeState();
            using (var index = new KnowledgeSearchIndex(catalog, state))
            {
                Assert.That(index.Search("prisme").Total, Is.Zero);
                state.Discover(Note);
                Assert.That(index.Search("PRISME", "research").Entries.Single().Id, Is.EqualTo(Note));
                Assert.That(index.Search("sarcophage").Total, Is.Zero);
                state.Reveal(Note, "sealed");
                Assert.That(index.Search("sarcophage").Entries.Single().Id, Is.EqualTo(Note));
                Assert.That(index.Search("lumière").Total, Is.EqualTo(1));
                state.Restore(new KnowledgeProgress());
                Assert.That(index.Search("prisme").Total, Is.Zero);
            }
        }

        [Test]
        public void CollectionsExposeOnlyOptedInAnonymousCountsAndIgnoreRemovedMembers()
        {
            var catalog = MakeCatalog();
            var state = new KnowledgeState();
            var privateRemainder = new KnowledgeCollection(new KnowledgeId("library.notes"), "Notes", new[] { Note, Removed });
            var publicRemainder = new KnowledgeCollection(new KnowledgeId("library.notes"), "Notes", new[] { Note, Removed }, true);

            Assert.That(privateRemainder.GetProgress(catalog, state).Total, Is.Zero);
            Assert.That(publicRemainder.GetProgress(catalog, state).Undiscovered, Is.EqualTo(1));
            state.Discover(Note);
            var restored = new KnowledgeState();
            restored.Restore(state.Capture());
            var progress = publicRemainder.GetProgress(catalog, restored);
            Assert.That(progress.Discovered, Is.EqualTo(1));
            Assert.That(progress.Total, Is.EqualTo(1));
            Assert.That(progress.Available.Single().Id, Is.EqualTo(Note));
        }

        [Test]
        public void PortableSourceSupportsLocalizedSummaryAndLockedSections()
        {
            const string document = "---\nschema: 1\nid: research.prism-notes\ntype: document\n"
                + "title: Le prisme\nsummary: Lumière et lentilles\ncategory: research\nvisibility: placeholder\n"
                + "locale: fr\n---\nVisible\n:::knowledge-locked sealed markdown\nSarcophage";
            var entry = KnowledgeDocumentParser.Parse("fr/prism.md", document).Entry;
            Assert.That(entry.Summary, Is.EqualTo("Lumière et lentilles"));
            Assert.That(entry.Sections[1].RequiresDiscovery, Is.True);
        }

        private static KnowledgeRegistry MakeCatalog()
        {
            var note = new KnowledgeEntry(Note, "document", "Le Prisme", "research/optics",
                KnowledgeVisibility.Placeholder, new[] { "recherche" }, new[]
                {
                    new KnowledgeSection("body", "markdown", "Lentilles"),
                    new KnowledgeSection("sealed", "markdown", "Sarcophage", requiresDiscovery: true)
                }, "fr", summary: "Une étude de la lumière");
            var library = new KnowledgeEntry(Library, "document", "Bibliothèque", "lore", sections: new[]
            {
                new KnowledgeSection("prism-link", "reference", reference: new KnowledgeReference(Note, "sealed"))
            });
            return KnowledgeRegistry.Build(new[]
            {
                new TestProvider("fixtures", new[]
                {
                    new KnowledgeContribution(note, KnowledgeContributionKind.Authored),
                    new KnowledgeContribution(library, KnowledgeContributionKind.Authored)
                })
            });
        }
    }
}
