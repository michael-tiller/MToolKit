using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tooling.Tests
{
    public sealed class KnowledgeConformanceTests
    {
        [TestCase("lore.journal", true)]
        [TestCase("materials.ore", true)]
        [TestCase("special.river-ore", true)]
        [TestCase("Lore.journal", false)]
        [TestCase("lore..journal", false)]
        [TestCase("lore/notes", false)]
        [TestCase("lore.ore-", false)]
        public void PortableIdentifierExamples(string value, bool valid)
        {
            if (valid)
                Assert.That(new KnowledgeId(value).Value, Is.EqualTo(value));
            else
                Assert.Throws<ArgumentException>(() => new KnowledgeId(value));
        }

        [Test]
        public void CatalogAndProgressFollowPortableConformanceCases()
        {
            var root = FixtureRoot();
            var source = KnowledgeFiles.CompileDirectory(Path.Combine(root, "sources"));
            var fixture = Path.Combine(root, "package.v1.json");
            Assert.That(KnowledgeFiles.IsCurrent(source, fixture), Is.True);
            var package = KnowledgeFiles.ReadPackage(fixture);
            var inventory = KnowledgeFiles.ReadInventory(Path.Combine(root, "inventory.json"));
            Assert.That(KnowledgeEntityInventory.Read(inventory.Write()).Write(), Is.EqualTo(inventory.Write()));
            var analysis = KnowledgeAuthoring.Inspect(package, inventory);
            Assert.That(analysis.IsValid, Is.True);
            Assert.That(analysis.MediaKeys, Has.Count.EqualTo(6));
            Assert.That(analysis.ResolverKeys, Is.EqualTo(new[] { "museum.stats" }));
            Assert.That(analysis.Diagnostics.Select(item => item.Code),
                Is.EqualTo(new[] { "missing-translation", "missing-translation" }));

            var provider = new OreProvider(inventory);
            var catalog = KnowledgeRegistry.Build(new[] { package.Select("fr-CA", "en"), provider });
            var ore = new KnowledgeId("materials.ore");
            var journal = new KnowledgeId("lore.journal");
            var state = new KnowledgeState();
            var collection = new KnowledgeCollection(new KnowledgeId("museum.surveys"), "Surveys",
                new[] { journal }, showUndiscoveredCount: true);

            Assert.That(catalog.Find(ore).Entry.Title, Is.EqualTo("River ore"));
            Assert.That(catalog.Find(ore).Entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "properties" }));
            Assert.That(catalog.Find(journal, state).Availability, Is.EqualTo(KnowledgeAvailability.Undiscovered));
            Assert.That(catalog.GetIncoming(ore, state), Is.Empty);
            Assert.That(collection.GetProgress(catalog, state).Undiscovered, Is.EqualTo(1));

            state.Discover(journal);
            state.MarkRead(journal);
            Assert.That(catalog.Find(journal, state).Entry.Title, Is.EqualTo("Journal de la géomètre"));
            Assert.That(catalog.GetIncoming(ore, state).Single(), Is.EqualTo(inventory.Relationships.Single()));
            Assert.That(catalog.GetOutgoing(journal, state).Single(), Is.EqualTo(inventory.Relationships.Single()));
            Assert.That(collection.GetProgress(catalog, state).Discovered, Is.EqualTo(1));
            Assert.That(catalog.Find(journal, state).Entry.Sections.Any(section => section.Id == "notes"), Is.False);
            state.Reveal(journal, "notes");

            var sections = catalog.Find(journal, state).Entry.Sections;
            Assert.That(sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "atlas", "recording", "demonstration", "stats", "notes", "origin" }));
            Assert.That(sections.Single(section => section.Id == "recording").Resource, Is.EqualTo("museum/journal-fr"));
            Assert.That(sections.Single(section => section.Id == "recording").Content, Is.Not.Empty);
            Assert.That(KnowledgeSectionPayload.ParseParameters(sections.Single(section => section.Id == "stats").Content)["sample"],
                Is.EqualTo("ore"));
            Assert.That(package.Select("es", "en").GetEntries().Single(item => item.Entry.Id == journal).Entry.Locale,
                Is.EqualTo("en"));
        }

        private static string FixtureRoot()
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(KnowledgePackage).Assembly);
            return Path.Combine(package.resolvedPath, "Documentation~", "Knowledge", "Conformance");
#else
            return Path.Combine(AppContext.BaseDirectory, "Conformance");
#endif
        }

        private sealed class OreProvider : IKnowledgeProvider
        {
            private readonly KnowledgeEntityInventory inventory;
            public OreProvider(KnowledgeEntityInventory inventory) => this.inventory = inventory;
            public string Name => "ore-test-provider";

            public IEnumerable<KnowledgeContribution> GetEntries()
            {
                yield return new KnowledgeContribution(new KnowledgeEntry(new KnowledgeId("materials.ore"),
                    "encyclopedia", "Ore", "materials", sections: new[] {
                        new KnowledgeSection("properties", "properties", "Density | 5 | g/cm3")
                    }), KnowledgeContributionKind.Generated);
            }

            public IEnumerable<KnowledgeRelationship> GetRelationships() => inventory.Relationships;
        }
    }
}
