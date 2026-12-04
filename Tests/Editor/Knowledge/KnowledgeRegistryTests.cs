using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeRegistryTests
    {
        [Test]
        public void CoreAssemblyReferencesOnlyTheBaseClassLibrary()
        {
            var references = typeof(KnowledgeRegistry).Assembly.GetReferencedAssemblies();
            Assert.That(references.Select(reference => reference.Name)
                .Where(name => name != "netstandard" && name != "mscorlib" && name != "System"
                    && !name.StartsWith("System.", StringComparison.Ordinal)), Is.Empty);
        }

        [Test]
        public void CategoryIncludesDescendantsAtSegmentBoundariesInStableIdOrder()
        {
            var iron = Entry("materials.iron", category: "materials/metals");
            var copper = Entry("materials.copper", category: "materials/metals/copper");
            var intermediate = Entry("materials.summary", category: "materials");
            var unrelated = Entry("workshop.catalogue", category: "materials-extra");
            var catalog = Build(iron, unrelated, intermediate, copper);

            Assert.That(catalog.ByCategory("materials").Select(entry => entry.Id),
                Is.EqualTo(new[] { copper.Entry.Id, iron.Entry.Id, intermediate.Entry.Id }));
            Assert.That(catalog.ByCategory("materials/metals").Select(entry => entry.Id),
                Is.EqualTo(new[] { copper.Entry.Id, iron.Entry.Id }));
            Assert.That(catalog.ByCategory("materials/met"), Is.Empty);
        }

        [Test]
        public void RejectsDuplicateAuthoredIdsAndReportsBothProviders()
        {
            var first = Entry("lore.archive", KnowledgeContributionKind.Authored, source: "library/archive.md");
            var second = Entry("lore.archive", KnowledgeContributionKind.Authored, source: "field/archive.md");

            var error = Assert.Throws<KnowledgeCatalogException>(() => KnowledgeRegistry.Build(new[]
            {
                new TestProvider("library", new[] { first }),
                new TestProvider("field", new[] { second })
            }));

            Assert.That(error.Message, Does.Contain(first.Entry.Id.Value));
            Assert.That(error.Message, Does.Contain("library"));
            Assert.That(error.Message, Does.Contain("field"));
        }

        [TestCase(KnowledgeContributionKind.Authored)]
        [TestCase(KnowledgeContributionKind.Generated)]
        public void RejectsAmbiguousReplacementOfAGeneratedEntry(KnowledgeContributionKind secondKind)
        {
            Assert.Throws<KnowledgeCatalogException>(() => Build(
                Entry("lore.archive", KnowledgeContributionKind.Generated),
                Entry("lore.archive", secondKind)));
        }

        [Test]
        public void SupplementRequiresAGeneratedEntry()
        {
            Assert.Throws<KnowledgeCatalogException>(() => Build(Entry("lore.archive", KnowledgeContributionKind.Supplement)));
            Assert.Throws<KnowledgeCatalogException>(() => Build(
                Entry("lore.archive", KnowledgeContributionKind.Authored),
                Entry("lore.archive", KnowledgeContributionKind.Supplement)));
        }

        [Test]
        public void CompositionRejectsDifferentOwnershipMetadataAndDuplicateSections()
        {
            var section = new KnowledgeSection("summary", "markdown", "Summary.");
            var generated = Entry("lore.archive", KnowledgeContributionKind.Generated, sections: new[] { section });

            Assert.Throws<KnowledgeCatalogException>(() => Build(generated, Entry("lore.archive",
                KnowledgeContributionKind.Supplement, KnowledgeVisibility.Hidden)));
            Assert.Throws<KnowledgeCatalogException>(() => Build(generated, Entry("lore.archive",
                KnowledgeContributionKind.Supplement, category: "lore/stories")));
            Assert.Throws<KnowledgeCatalogException>(() => Build(generated, Entry("lore.archive",
                KnowledgeContributionKind.Supplement, type: "book")));
            Assert.Throws<KnowledgeCatalogException>(() => Build(generated, Entry("lore.archive",
                KnowledgeContributionKind.Supplement, sections: new[] { section })));
        }

        [Test]
        public void CompositionIsIndependentOfProviderOrder()
        {
            var id = new KnowledgeId("lore.archive");
            var gameplay = new TestProvider("gameplay", new[]
            {
                Entry(id.Value, KnowledgeContributionKind.Generated, tags: new[] { "shared", "a" },
                    sections: new[] { new KnowledgeSection("generated", "dynamic", resource: "archive.stats") })
            });
            var authors = new TestProvider("authors", new[]
            {
                Entry(id.Value, KnowledgeContributionKind.Supplement, tags: new[] { "shared", "z" },
                    sections: new[] { new KnowledgeSection("author", "markdown", "The archive.") })
            });

            var forward = KnowledgeRegistry.Build(new[] { gameplay, authors }).Find(id).Entry;
            var reverse = KnowledgeRegistry.Build(new[] { authors, gameplay }).Find(id).Entry;

            Assert.That(forward.Sections.Select(section => section.Id), Is.EqualTo(new[] { "author", "generated" }));
            Assert.That(forward.Sections.Select(section => section.Id), Is.EqualTo(reverse.Sections.Select(section => section.Id)));
            Assert.That(forward.Tags, Is.EqualTo(new[] { "a", "shared", "z" }));
            Assert.That(forward.Tags, Is.EqualTo(reverse.Tags));
        }

        [Test]
        public void OneDeclarationPerEdgeSupportsManyToManyAndTypeFiltering()
        {
            var iron = Entry("materials.iron");
            var copper = Entry("materials.copper");
            var hammer = Entry("equipment.hammer");
            var tongs = Entry("equipment.tongs");
            var catalog = KnowledgeRegistry.Build(new[]
            {
                new TestProvider("workshop", new[] { iron, copper, hammer, tongs }, new[]
                {
                    Edge(iron, "manufactures", hammer),
                    Edge(iron, "manufactures", tongs),
                    Edge(copper, "manufactures", tongs),
                    Edge(copper, "illustrates", tongs)
                })
            });

            Assert.That(catalog.GetOutgoing(iron.Entry.Id).Select(edge => edge.Target),
                Is.EquivalentTo(new[] { hammer.Entry.Id, tongs.Entry.Id }));
            Assert.That(catalog.GetIncoming(tongs.Entry.Id, type: "manufactures").Select(edge => edge.Source),
                Is.EquivalentTo(new[] { copper.Entry.Id, iron.Entry.Id }));
            Assert.That(catalog.GetIncoming(tongs.Entry.Id, type: "illustrates").Single().Source, Is.EqualTo(copper.Entry.Id));
            Assert.That(catalog.GetOutgoing(tongs.Entry.Id), Is.Empty);
        }

        [Test]
        public void RejectsRepeatedEdgesAndMissingEndpoints()
        {
            var iron = Entry("materials.iron");
            var hammer = Entry("equipment.hammer");
            var edge = Edge(iron, "manufactures", hammer);

            Assert.Throws<KnowledgeCatalogException>(() => KnowledgeRegistry.Build(new[]
            {
                new TestProvider("gameplay", new[] { iron, hammer }, new[] { edge }),
                new TestProvider("other-system", Array.Empty<KnowledgeContribution>(), new[] { edge })
            }));
            Assert.Throws<KnowledgeCatalogException>(() => KnowledgeRegistry.Build(new[]
            {
                new TestProvider("gameplay", new[] { iron }, new[] { edge })
            }));
        }

        [Test]
        public void ReferenceRequiresAnExistingEntryAndAnchor()
        {
            var target = Entry("lore.archive");
            var note = Entry("lore.note", sections: new[]
            {
                new KnowledgeSection("archive", "reference",
                    reference: new KnowledgeReference(target.Entry.Id, "missing"))
            });

            Assert.Throws<KnowledgeCatalogException>(() => Build(note));
            Assert.Throws<KnowledgeCatalogException>(() => Build(note, target));
        }

        [Test]
        public void HidesUndiscoveredEndpointsAndReferencesAcrossEveryQuery()
        {
            var hidden = Entry("lore.experiment", visibility: KnowledgeVisibility.Hidden,
                category: "secrets/laboratory", tags: new[] { "secret" });
            var placeholder = Entry("lore.vault", visibility: KnowledgeVisibility.Placeholder,
                category: "secrets/laboratory", tags: new[] { "secret" });
            var note = Entry("lore.note", category: "library/shelves", tags: new[] { "note" }, sections: new[]
            {
                new KnowledgeSection("experiment", "reference", reference: new KnowledgeReference(hidden.Entry.Id)),
                new KnowledgeSection("vault", "reference", reference: new KnowledgeReference(placeholder.Entry.Id))
            });
            var player = new KnowledgeState();
            var catalog = KnowledgeRegistry.Build(new[]
            {
                new TestProvider("library", new[] { hidden, placeholder, note }, new[]
                {
                    Edge(note, "mentions", hidden),
                    Edge(placeholder, "mentions", note)
                })
            });

            Assert.That(catalog.Find(hidden.Entry.Id, player).Availability, Is.EqualTo(KnowledgeAvailability.Missing));
            Assert.That(catalog.Find(hidden.Entry.Id, player).Entry, Is.Null);
            Assert.That(catalog.Find(placeholder.Entry.Id, player).Availability, Is.EqualTo(KnowledgeAvailability.Undiscovered));
            Assert.That(catalog.Find(placeholder.Entry.Id, player).Entry, Is.Null);
            Assert.That(catalog.ByCategory("secrets/laboratory", player), Is.Empty);
            Assert.That(catalog.ByTag("secret", player), Is.Empty);
            Assert.That(catalog.Find(note.Entry.Id, player).Entry.Sections, Is.Empty);
            Assert.That(catalog.ByCategory("library/shelves", player).Single().Sections, Is.Empty);
            Assert.That(catalog.ByTag("note", player).Single().Sections, Is.Empty);
            Assert.That(catalog.GetOutgoing(note.Entry.Id, player), Is.Empty);
            Assert.That(catalog.GetIncoming(note.Entry.Id, player), Is.Empty);
            Assert.That(catalog.GetIncoming(hidden.Entry.Id, player), Is.Empty);
            Assert.That(catalog.GetOutgoing(placeholder.Entry.Id, player), Is.Empty);

            Assert.That(player.Discover(hidden.Entry.Id), Is.True);
            Assert.That(catalog.ByTag("secret", player).Single().Id, Is.EqualTo(hidden.Entry.Id));
            Assert.That(catalog.Find(note.Entry.Id, player).Entry.Sections.Single().Id, Is.EqualTo("experiment"));
            Assert.That(catalog.GetOutgoing(note.Entry.Id, player).Single().Target, Is.EqualTo(hidden.Entry.Id));
            Assert.That(catalog.GetIncoming(hidden.Entry.Id, player).Single().Source, Is.EqualTo(note.Entry.Id));
            Assert.That(catalog.GetIncoming(note.Entry.Id, player), Is.Empty);

            Assert.That(player.Discover(placeholder.Entry.Id), Is.True);
            Assert.That(catalog.ByTag("secret", player).Select(entry => entry.Id),
                Is.EquivalentTo(new[] { hidden.Entry.Id, placeholder.Entry.Id }));
            Assert.That(catalog.GetIncoming(note.Entry.Id, player).Single().Source, Is.EqualTo(placeholder.Entry.Id));
        }

        private static KnowledgeRegistry Build(params KnowledgeContribution[] entries)
        {
            return KnowledgeRegistry.Build(new[] { new TestProvider("test", entries) });
        }

        private static KnowledgeContribution Entry(string id, KnowledgeContributionKind kind = KnowledgeContributionKind.Generated,
            KnowledgeVisibility visibility = KnowledgeVisibility.Public, string type = "document", string category = "lore/archive",
            IEnumerable<string> tags = null, IEnumerable<KnowledgeSection> sections = null, string source = null)
        {
            return new KnowledgeContribution(
                new KnowledgeEntry(new KnowledgeId(id), type, id, category, visibility, tags, sections), kind, source);
        }

        private static KnowledgeRelationship Edge(KnowledgeContribution source, string type, KnowledgeContribution target)
        {
            return new KnowledgeRelationship(source.Entry.Id, type, target.Entry.Id);
        }
    }

    internal sealed class TestProvider : IKnowledgeProvider
    {
        private readonly KnowledgeContribution[] entries;
        private readonly KnowledgeRelationship[] edges;

        public TestProvider(string name, KnowledgeContribution[] entries, KnowledgeRelationship[] edges = null)
        {
            Name = name;
            this.entries = entries;
            this.edges = edges ?? Array.Empty<KnowledgeRelationship>();
        }

        public string Name { get; }
        public IEnumerable<KnowledgeContribution> GetEntries() => entries;
        public IEnumerable<KnowledgeRelationship> GetRelationships() => edges;
    }
}
