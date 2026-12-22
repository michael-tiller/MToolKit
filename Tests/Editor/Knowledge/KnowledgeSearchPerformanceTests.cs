using System;
using System.Diagnostics;
using System.Globalization;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeSearchPerformanceTests
    {
        [TestCase(100)]
        [TestCase(1_000)]
        [TestCase(10_000)]
        public void SearchAndDiscoveryBaseline(int size)
        {
            var contributions = new KnowledgeContribution[size];
            for (int i = 0; i < size; i++)
            {
                var id = new KnowledgeId("catalog.item-" + i.ToString("D5", CultureInfo.InvariantCulture));
                var family = i % 5 == 0 ? "Copper" : "Iron";
                var visibility = i % 10 == 0 ? KnowledgeVisibility.Hidden : KnowledgeVisibility.Public;
                var entry = new KnowledgeEntry(id, "encyclopedia", $"{family} sample {i}",
                    "materials/metals", visibility, new[] { "standard" },
                    new[] { new KnowledgeSection("body", "markdown",
                        "A sample with consistent workshop provenance and an inventory reference.") });
                contributions[i] = new KnowledgeContribution(entry, KnowledgeContributionKind.Generated);
            }

            var state = new KnowledgeState();
            var timer = Stopwatch.StartNew();
            var catalog = KnowledgeRegistry.Build(new[] { new TestProvider("benchmark", contributions) });
            double registration = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            using (var index = new KnowledgeSearchIndex(catalog, state))
            {
                double indexing = timer.Elapsed.TotalMilliseconds;
                var hiddenId = contributions[0].Entry.Id;
                var publicId = contributions[1].Entry.Id;
                const int iterations = 40;
                const int pageSize = 24;
                int initialTotal = index.Search("copper", "materials", limit: pageSize).Total;
                Assert.That(initialTotal, Is.EqualTo(size / 10));
                Assert.That(index.Search("copper", limit: pageSize).Entries.Count, Is.LessThanOrEqualTo(pageSize));
                catalog.Find(publicId, state);
#if !UNITY_EDITOR
                long before = GC.GetAllocatedBytesForCurrentThread();
#endif
                timer.Restart();
                for (int i = 0; i < iterations; i++)
                    index.Search("copper", "materials", limit: pageSize);
                double search = timer.Elapsed.TotalMilliseconds / iterations;
#if !UNITY_EDITOR
                long bytesPerSearch = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
#else
                long bytesPerSearch = -1;
#endif
                timer.Restart();
                for (int i = 0; i < iterations; i++)
                    catalog.Find(publicId, state);
                double open = timer.Elapsed.TotalMilliseconds / iterations;
                timer.Restart();
                state.Discover(hiddenId);
                double discovery = timer.Elapsed.TotalMilliseconds;
                Assert.That(index.Search("copper", limit: pageSize).Total, Is.EqualTo(initialTotal + 1));
                TestContext.WriteLine(FormattableString.Invariant(
                    $"{size} entries | registration {registration:F3} ms | index {indexing:F3} ms | search {search:F3} ms | {bytesPerSearch} B/search | lookup {open:F4} ms | discovery {discovery:F3} ms | page cap {pageSize}"));
            }
        }
    }
}
