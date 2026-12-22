using System.Diagnostics;
using System.Globalization;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class LargeCatalogTests
    {
        [Test]
        public void RegistersAndQueriesTenThousandEntries()
        {
            const int entryCount = 10_000;
            const int categoryCount = 20;
            const int queryCount = 20_000;

            var ids = new KnowledgeId[entryCount];
            var entries = new KnowledgeContribution[entryCount];
            var edges = new KnowledgeRelationship[entryCount * 2];
            for (var index = 0; index < entryCount; index++)
            {
                var suffix = index.ToString(CultureInfo.InvariantCulture);
                var group = (index % categoryCount).ToString(CultureInfo.InvariantCulture);
                ids[index] = new KnowledgeId("synthetic.item-" + suffix);
                entries[index] = new KnowledgeContribution(
                    new KnowledgeEntry(ids[index], "encyclopedia", "Item " + suffix, "synthetic/group-" + group,
                        tags: new[] { "group-" + group }),
                    KnowledgeContributionKind.Generated);
            }

            for (var index = 0; index < entryCount; index++)
            {
                edges[index * 2] = new KnowledgeRelationship(ids[index], "connects", ids[(index + 1) % entryCount]);
                edges[index * 2 + 1] = new KnowledgeRelationship(ids[index], "connects", ids[(index + 23) % entryCount]);
            }

            var providers = new[] { new TestProvider("synthetic", entries, edges) };
            var stopwatch = Stopwatch.StartNew();
            var catalog = KnowledgeRegistry.Build(providers);
            stopwatch.Stop();
            var registration = stopwatch.Elapsed.TotalMilliseconds;

            var hits = 0;
            stopwatch.Restart();
            for (var query = 0; query < queryCount; query++)
            {
                var id = ids[(query * 97) % entryCount];
                if (catalog.Find(id).Availability == KnowledgeAvailability.Available)
                    hits++;
                hits += catalog.GetOutgoing(id, type: "connects").Count;
                hits += catalog.GetIncoming(id, type: "connects").Count;
            }

            for (var index = 0; index < categoryCount; index++)
            {
                var group = index.ToString(CultureInfo.InvariantCulture);
                hits += catalog.ByCategory("synthetic/group-" + group).Count;
                hits += catalog.ByTag("group-" + group).Count;
            }

            stopwatch.Stop();
            var querying = stopwatch.Elapsed.TotalMilliseconds;
            Assert.That(hits, Is.EqualTo((queryCount * 5) + (entryCount * 2)));
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0:N0} entries, {1:N0} edges, {2:N0} queries. Registration {3:F2} ms. Querying {4:F2} ms.",
                entryCount, edges.Length, (queryCount * 3) + (categoryCount * 2), registration, querying));
        }
    }
}
