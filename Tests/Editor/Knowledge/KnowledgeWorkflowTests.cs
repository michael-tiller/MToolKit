using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeWorkflowTests
    {
        [Test]
        public void ExampleCatalogComposesAuthorsAndGameplayAndQueriesRelationships()
        {
            var catalog = KnowledgeRegistry.Build(
                new IKnowledgeProvider[] { new ExampleDocumentProvider(), new ExampleKnowledgeProvider() });

            var iron = catalog.Find(ExampleKnowledgeProvider.Iron).Entry;
            Assert.That(iron.Title, Is.EqualTo("Working with Iron"));
            Assert.That(iron.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "properties" }));
            Assert.That(iron.Tags, Is.EqualTo(new[] { "craftable", "metal" }));
            Assert.That(iron.Sections[1].Resource, Is.EqualTo("example.material-properties"));
            Assert.That(catalog.ByCategory("materials/metals").Select(entry => entry.Id),
                Is.EqualTo(new[] { ExampleKnowledgeProvider.Iron }));
            Assert.That(catalog.ByTag("metal").Select(entry => entry.Id),
                Is.EqualTo(new[] { ExampleKnowledgeProvider.Iron }));

            Assert.That(catalog.GetOutgoing(ExampleKnowledgeProvider.Iron, type: "manufactures").Single().Target,
                Is.EqualTo(ExampleKnowledgeProvider.Shears));
            Assert.That(catalog.GetIncoming(ExampleKnowledgeProvider.Shears, type: "manufactures").Single().Source,
                Is.EqualTo(ExampleKnowledgeProvider.Iron));

            var tutorial = catalog.Find(new KnowledgeId("tutorials.using-shears")).Entry;
            Assert.That(tutorial.Type, Is.EqualTo("informational-tutorial"));
            Assert.That(tutorial.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "first-cut", "tool" }));
            Assert.That(tutorial.Sections[2].Reference.HasValue, Is.True);
        }

        [Test]
        public void CollectibleDiscoveryChangesOnlyTheOwningViewAndIsIdempotent()
        {
            var catalog = KnowledgeRegistry.Build(
                new IKnowledgeProvider[] { new ExampleDocumentProvider(), new ExampleKnowledgeProvider() });
            var note = new KnowledgeId("research.prism-notes");
            var observatory = new KnowledgeId("lore.observatory");
            var player = new KnowledgeState();
            var otherPlayer = new KnowledgeState();
            var discoveries = 0;
            player.Discovered += discoveredId =>
            {
                Assert.That(discoveredId, Is.EqualTo(note));
                Assert.That(catalog.Find(note, player).Availability, Is.EqualTo(KnowledgeAvailability.Available));
                discoveries++;
            };

            Assert.That(catalog.Find(note, player).Availability, Is.EqualTo(KnowledgeAvailability.Undiscovered));
            Assert.That(catalog.Find(note, player).Entry, Is.Null);
            Assert.That(catalog.ByCategory("research/observatory", player), Is.Empty);
            Assert.That(catalog.ByTag("research", player), Is.Empty);
            Assert.That(catalog.Find(observatory, player).Entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body" }));

            Assert.That(player.Discover(note), Is.True);
            Assert.That(player.Discover(note), Is.False);
            Assert.That(discoveries, Is.EqualTo(1));
            Assert.That(catalog.ByTag("research", player).Single().Id, Is.EqualTo(note));
            Assert.That(catalog.Find(observatory, player).Entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "research-note" }));
            Assert.That(catalog.Find(note, otherPlayer).Entry, Is.Null);
            Assert.That(catalog.Find(note).Entry, Is.Null);
        }
    }
}
