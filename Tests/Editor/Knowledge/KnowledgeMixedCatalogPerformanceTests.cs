using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeMixedCatalogPerformanceTests
    {
        [TestCase(100)]
        [TestCase(1_000)]
        [TestCase(10_000)]
        public void MixedLocaleCatalogBaseline(int count)
        {
            var documents = new List<KeyValuePair<string, string>>(count * 2);
            var entries = new KnowledgeContribution[count];
            var relationships = new KnowledgeRelationship[count * 3];
            var identifiers = Enumerable.Range(0, count)
                .Select(index => new KnowledgeId("materials.fixture-" + index.ToString("D5", CultureInfo.InvariantCulture)))
                .ToArray();

            for (int i = 0; i < count; i++)
            {
                KnowledgeId entry = identifiers[i];
                var visibility = i % 10 == 0 ? KnowledgeVisibility.Placeholder : KnowledgeVisibility.Public;
                string visibilityValue = visibility == KnowledgeVisibility.Public ? "public" : "placeholder";
                bool longEntry = i % 10 == 0;
                documents.Add(Document(entry, "en", "Workshop alloy", visibilityValue, longEntry));
                documents.Add(Document(entry, "fr", "Alliage d’atelier", visibilityValue, longEntry));
                entries[i] = new KnowledgeContribution(new KnowledgeEntry(entry, "encyclopedia", "Material",
                    "materials/metals", visibility, new[] { "fixture" }, new[]
                    {
                        new KnowledgeSection("properties", "properties", "density | 7000 | kg/m³"),
                        new KnowledgeSection("comparison", "dynamic", "view=compact", "fixture.comparison")
                    }), KnowledgeContributionKind.Generated);
                relationships[i * 3] = new KnowledgeRelationship(entry, "formed-with", identifiers[(i + 1) % count]);
                relationships[i * 3 + 1] = new KnowledgeRelationship(entry, "related-to", identifiers[(i + 7) % count]);
                relationships[i * 3 + 2] = new KnowledgeRelationship(entry, "used-with", identifiers[(i + 83) % count]);
            }

            long memoryBefore = GC.GetTotalMemory(true);
            var timer = Stopwatch.StartNew();
            var json = KnowledgePackage.Compile(documents).Write();
            double compileMs = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            var compiled = KnowledgePackage.Read(json);
            double readMs = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            var catalog = KnowledgeRegistry.Build(new[]
            {
                compiled.Select("fr-CA", "en"),
                (IKnowledgeProvider)new TestProvider("gameplay-fixture", entries, relationships)
            });
            double registerMs = timer.Elapsed.TotalMilliseconds;
            var state = new KnowledgeState();
            timer.Restart();
            using (var index = new KnowledgeSearchIndex(catalog, state))
            {
                double indexMs = timer.Elapsed.TotalMilliseconds;
                Assert.That(index.Search("alliage").Total, Is.EqualTo(count - (count / 10)));
                const int iterations = 30;
                const int rows = 24;
#if !UNITY_EDITOR
                long allocationStart = GC.GetAllocatedBytesForCurrentThread();
#endif
                int visited = 0;
                timer.Restart();
                for (int i = 0; i < iterations; i++)
                    visited += index.Search("alliage", "materials", limit: rows).Entries.Count;
                double searchMs = timer.Elapsed.TotalMilliseconds / iterations;
#if !UNITY_EDITOR
                long searchBytes = (GC.GetAllocatedBytesForCurrentThread() - allocationStart) / iterations;
                string allocated = searchBytes.ToString(CultureInfo.InvariantCulture);
#else
                string allocated = "n/a";
#endif
                Assert.That(visited, Is.EqualTo(rows * iterations));
                long liveBytes = GC.GetTotalMemory(true) - memoryBefore;
                timer.Restart();
                for (int i = 0; i < identifiers.Length; i += 10)
                    state.Discover(identifiers[i]);
                double discoverMs = timer.Elapsed.TotalMilliseconds / (count / 10);
                Assert.That(index.Search("alliage").Total, Is.EqualTo(count));
                Assert.That(catalog.GetIncoming(identifiers[0], state).Count, Is.EqualTo(3));
                TestContext.WriteLine(
                    FormattableString.Invariant($"{count} mixed entries, {relationships.Length} edges, {json.Length} JSON chars. ")
                    + FormattableString.Invariant($"Compile {compileMs:F2} ms, read {readMs:F2} ms, register {registerMs:F2} ms, index {indexMs:F2} ms. ")
                    + FormattableString.Invariant($"Search {searchMs:F3} ms, {allocated} bytes/search, discovery {discoverMs:F3} ms, live heap delta {liveBytes} bytes."));
            }
        }

        private static KeyValuePair<string, string> Document(KnowledgeId id, string locale, string title,
            string visibility, bool longEntry)
        {
            const string paragraph = "The foundry catalogue records the workshop history of this sample. "
                + "Its descriptive notes can be translated independently of the properties served by gameplay.\n\n";
            string content = string.Concat(Enumerable.Repeat(paragraph, longEntry ? 18 : 2));
            string markdown = $"---\nschema: 1\nid: {id}\ntype: encyclopedia\ntitle: {title}\n"
                + $"locale: {locale}\nvisibility: {visibility}\ncategory: materials/metals\n"
                + "tags: fixture\ncompose: supplement\n---\n"
                + content
                + ":::knowledge image media archive/sample-image\nWorkshop photograph.\n"
                + ":::knowledge recording audio archive/sample-recording\nTranscript of the workshop record.\n"
                + ":::knowledge demonstration video archive/sample-demonstration\nDescription of the inspection demonstration.";
            return new KeyValuePair<string, string>($"{locale}/{id.Value}.md", markdown);
        }
    }
}
