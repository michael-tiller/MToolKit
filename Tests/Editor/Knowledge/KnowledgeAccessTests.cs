using System;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public class KnowledgeAccessTests
    {
        private static readonly KnowledgeId Material = new KnowledgeId("materials.test-metal");
        private static readonly KnowledgeId Locked = new KnowledgeId("manufacturing.private-recipe");
        private static readonly KnowledgeId Hidden = new KnowledgeId("manufacturing.hidden-recipe");
        private static readonly KnowledgeId Known = new KnowledgeId("manufacturing.public-recipe");

        [Test]
        public void ExternalRestrictionsHideComposedContentDespiteRestoredDiscovery()
        {
            var access = new KnowledgeAccess();
            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            var catalog = CreateCatalog(access);
            var state = new KnowledgeState();
            state.Discover(Locked);
            state.Discover(Hidden);

            Assert.That(catalog.Find(Locked).Availability, Is.EqualTo(KnowledgeAvailability.Undiscovered));
            Assert.That(catalog.Find(Locked, state).Entry, Is.Null);
            Assert.That(catalog.Find(Hidden, state).Availability, Is.EqualTo(KnowledgeAvailability.Missing));
            Assert.That(catalog.FindForBrowse(Hidden, state).Entry, Is.Null);
            Assert.That(catalog.ByCategory("manufacturing/private-category", state), Is.Empty);
            Assert.That(catalog.ByTag("private-tag", state), Is.Empty);
            Assert.That(catalog.Find(Material, state).Entry.Sections, Is.Empty);

            var placeholder = catalog.FindForBrowse(Locked, state);
            Assert.That(placeholder.Availability, Is.EqualTo(KnowledgeAvailability.Undiscovered));
            Assert.That(placeholder.Entry.Id, Is.Not.EqualTo(Locked));
            Assert.That(placeholder.Entry.Id.Value, Does.Not.Contain("private-recipe"));
            Assert.That(placeholder.Entry.Title, Is.EqualTo("Undiscovered recipe"));
            Assert.That(placeholder.Entry.Category, Is.EqualTo("manufacturing"));
            Assert.That(placeholder.Entry.Summary, Is.EqualTo("Research metallurgy"));
            Assert.That(placeholder.Entry.Sections, Is.Empty);
            Assert.That(placeholder.Entry.Tags, Is.Empty);
            Assert.That(catalog.Find(placeholder.Entry.Id, state).Entry, Is.Null);

            access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(catalog.Find(placeholder.Entry.Id, state).Entry.Title, Is.EqualTo("Private supplement title"));
            Assert.That(catalog.Find(Material, state).Entry.Sections.Count, Is.EqualTo(1));
            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(catalog.FindForBrowse(placeholder.Entry.Id, state).Entry.Id, Is.EqualTo(placeholder.Entry.Id));
            Assert.That(catalog.Find(placeholder.Entry.Id, state).Entry, Is.Null);
        }

        [Test]
        public void RelationshipsRevealAnonymousCountsFromKnownEntriesOnly()
        {
            var access = new KnowledgeAccess();
            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            var catalog = CreateCatalog(access);

            Assert.That(catalog.GetOutgoing(Material).Single().Target, Is.EqualTo(Known));
            Assert.That(catalog.GetIncoming(Known).Single().Source, Is.EqualTo(Material));
            Assert.That(catalog.GetIncoming(Material), Is.Empty);
            Assert.That(catalog.GetIncoming(Locked), Is.Empty);
            Assert.That(catalog.GetOutgoing(Locked), Is.Empty);
            Assert.That(catalog.GetUndiscoveredRelationships(Locked), Is.Empty);
            Assert.That(catalog.GetUndiscoveredRelationships(Hidden), Is.Empty);

            var counts = catalog.GetUndiscoveredRelationships(Material);
            Assert.That(counts.Select(group => (group.Incoming, group.Type, group.Count)), Is.EquivalentTo(
                new[] { (false, "ingredient-of", 1), (true, "produces", 1) }));

            var collection = new KnowledgeCollection(new KnowledgeId("collections.recipes"), "Recipes",
                new[] { Locked, Hidden, Known }, showUndiscoveredCount: true);
            var progress = collection.GetProgress(catalog);
            Assert.That(progress.Undiscovered, Is.EqualTo(1));
            Assert.That(progress.Available.Single().Id, Is.EqualTo(Known));

            access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(catalog.GetUndiscoveredRelationships(Material), Is.Empty);
            Assert.That(catalog.GetIncoming(Material).Single().Source, Is.EqualTo(Locked));
            Assert.That(catalog.GetOutgoing(Locked).Single().Target, Is.EqualTo(Material));
        }

        [Test]
        public void SearchAndCategoriesUseOnlyPublishedContentAndRefreshOnRestrictionChanges()
        {
            var access = new KnowledgeAccess();
            var catalog = CreateCatalog(access);
            KnowledgeSearchIndex search = null;
            int reentrantTotal = -1;
            access.Changed += _ => reentrantTotal = search.Search("private-token").Total;
            using (search = new KnowledgeSearchIndex(catalog, new KnowledgeState()))
            {
                Assert.That(search.Search("private-token").Total, Is.EqualTo(1));

                access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
                Assert.That(reentrantTotal, Is.Zero);
                Assert.That(search.Search("Private supplement title").Total, Is.Zero);
                Assert.That(search.Search("private-token").Total, Is.Zero);
                Assert.That(search.Search("hidden-token").Total, Is.Zero);
                Assert.That(search.Search("", tag: "private-tag").Total, Is.Zero);
                Assert.That(search.GetCategories(), Does.Not.Contain("manufacturing/private-category"));

                var hints = search.Search("Research metallurgy");
                Assert.That(hints.Total, Is.EqualTo(1));
                Assert.That(hints.Undiscovered, Is.EqualTo(1));
                Assert.That(hints.Entries.Single().Title, Is.EqualTo("Undiscovered recipe"));
                Assert.That(catalog.ListForBrowse().Select(entry => entry.Title), Does.Contain("Undiscovered recipe"));

                access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden) });
                Assert.That(search.Search("private-token").Entries.Single().Id, Is.EqualTo(Locked));
                Assert.That(search.Search("Research metallurgy").Undiscovered, Is.Zero);
                Assert.That(search.GetCategories(), Does.Contain("manufacturing/private-category"));
            }
        }

        [Test]
        public void AccessPublishesOnlyTheChangedInternalIds()
        {
            var access = new KnowledgeAccess();
            int calls = 0;
            KnowledgeId[] last = Array.Empty<KnowledgeId>();
            access.Changed += changed => { calls++; last = changed.ToArray(); };

            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(last, Is.EqualTo(new[] { Hidden, Locked }));
            access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden), Placeholder() });
            Assert.That(calls, Is.EqualTo(1));

            access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(last, Is.EqualTo(new[] { Locked }));
        }

        [Test]
        public void OrdinaryRestrictionChangesReindexOnlyAffectedEntries()
        {
            var access = new KnowledgeAccess();
            var catalog = CreateCatalog(access);
            int indexed = 0;
            using var search = new KnowledgeSearchIndex(catalog, new KnowledgeState(), category =>
            {
                indexed++;
                return category;
            });
            Assert.That(indexed, Is.EqualTo(4));

            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(indexed, Is.EqualTo(5));
            Assert.That(search.Search("").Total, Is.EqualTo(3));
            Assert.That(indexed, Is.EqualTo(5));

            access.Replace(new[] { KnowledgeRestriction.Hidden(Hidden) });
            Assert.That(indexed, Is.EqualTo(6));
            Assert.That(search.Search("private-token").Total, Is.EqualTo(1));
        }

        private static KnowledgeRestriction Placeholder() =>
            KnowledgeRestriction.Placeholder(Locked, "Undiscovered recipe", "manufacturing", "Research metallurgy");

        [Test]
        public void AllEntriesPagesFollowTitleOrder()
        {
            var access = new KnowledgeAccess();
            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });
            using var search = new KnowledgeSearchIndex(CreateCatalog(access), new KnowledgeState());
            Assert.That(search.Search("", limit: 1).Entries.Single().Title, Is.EqualTo("Known recipe"));
            Assert.That(search.Search("", offset: 1, limit: 1).Entries.Single().Title, Is.EqualTo("Test metal"));
            Assert.That(search.Search("", offset: 2, limit: 1).Entries.Single().Title, Is.EqualTo("Undiscovered recipe"));
        }

        [Test]
        public void AlternatePlacementsAreDistinctAndDisappearOnRestriction()
        {
            var access = new KnowledgeAccess();
            var catalog = CreateCatalog(access);
            using var search = new KnowledgeSearchIndex(catalog, new KnowledgeState(),
                path => path == "applications/fuel" ? "Combustion feedstock" : path,
                entry => entry.Id == Material ? new[] { "materials/metal", "applications/fuel", "materials/metal" } :
                    entry.Id == Locked ? new[] { "protected/manufacturing" } : null);

            Assert.That(search.GetBrowsePaths(Material), Is.EqualTo(new[] { "materials/metal", "applications/fuel" }));
            Assert.That(search.ListDirect("materials").Total, Is.Zero);
            Assert.That(search.Search("", "materials").Entries.Single().Id, Is.EqualTo(Material));
            Assert.That(search.ListDirect("materials/metal").Entries.Single().Id, Is.EqualTo(Material));
            Assert.That(search.Search("Combustion feedstock").Entries.Single().Id, Is.EqualTo(Material));
            Assert.That(search.GetBrowsePaths(Locked), Does.Contain("protected/manufacturing"));

            access.Replace(new[] { Placeholder(), KnowledgeRestriction.Hidden(Hidden) });

            Assert.That(search.GetBrowsePaths(Locked), Is.EqualTo(new[] { "manufacturing" }));
            Assert.That(search.GetBrowsePaths(Hidden), Is.Empty);
            Assert.That(search.GetCategories(), Does.Not.Contain("protected/manufacturing"));
            Assert.That(search.Search("protected").Total, Is.Zero);
            Assert.That(search.ListDirect("manufacturing").Undiscovered, Is.EqualTo(1));
        }

        private static KnowledgeRegistry CreateCatalog(KnowledgeAccess access)
        {
            var target = new KnowledgeReference(Locked, "private-details");
            return KnowledgeRegistry.Build(new[] { new TestProvider("progression", new[]
            {
                new KnowledgeContribution(new KnowledgeEntry(Material, "document", "Test metal", "materials",
                    sections: new[] { new KnowledgeSection("related", "reference", reference: target) }),
                    KnowledgeContributionKind.Generated),
                new KnowledgeContribution(new KnowledgeEntry(Locked, "document", "Private recipe title",
                    "manufacturing/private-category", tags: new[] { "private-tag" },
                    sections: new[] { new KnowledgeSection("private-details", "markdown", "private-token") }),
                    KnowledgeContributionKind.Generated),
                new KnowledgeContribution(new KnowledgeEntry(Locked, "document", "Private supplement title",
                    "manufacturing/private-category", summary: "private summary",
                    sections: new[] { new KnowledgeSection("supplement", "markdown", "private supplement") }),
                    KnowledgeContributionKind.Supplement),
                Entry(Hidden, "Hidden recipe title", "hidden-token"),
                Entry(Known, "Known recipe", "known-token")
            }, new[]
            {
                new KnowledgeRelationship(Material, "ingredient-of", Locked),
                new KnowledgeRelationship(Material, "ingredient-of", Hidden),
                new KnowledgeRelationship(Material, "ingredient-of", Known),
                new KnowledgeRelationship(Locked, "produces", Material),
                new KnowledgeRelationship(Hidden, "produces", Material)
            }) }, access);
        }

        private static KnowledgeContribution Entry(KnowledgeId id, string title, string text) =>
            new KnowledgeContribution(new KnowledgeEntry(id, "document", title, "manufacturing",
                sections: new[] { new KnowledgeSection("body", "markdown", text) }), KnowledgeContributionKind.Generated);
    }
}
