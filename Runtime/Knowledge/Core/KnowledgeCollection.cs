using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public sealed class KnowledgeCollection
    {
        private readonly KnowledgeId[] members;
        private readonly bool showUndiscoveredCount;

        public KnowledgeCollection(KnowledgeId id, string title, IEnumerable<KnowledgeId> members,
            bool showUndiscoveredCount = false)
        {
            id.RequireValue(nameof(id));
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("A collection title is required.", nameof(title));
            if (members == null)
                throw new ArgumentNullException(nameof(members));

            Id = id;
            Title = title;
            this.members = members.Distinct().OrderBy(member => member).ToArray();
            foreach (var member in this.members)
                member.RequireValue(nameof(members));
            this.showUndiscoveredCount = showUndiscoveredCount;
        }

        public KnowledgeId Id { get; }
        public string Title { get; }

        public KnowledgeCollectionProgress GetProgress(KnowledgeRegistry catalog, KnowledgeState state = null)
        {
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));

            var available = new List<KnowledgeEntry>();
            int discovered = 0;
            int undisclosed = 0;
            foreach (var member in members)
            {
                var lookup = catalog.Find(member, state);
                if (lookup.Availability == KnowledgeAvailability.Available)
                {
                    available.Add(lookup.Entry);
                    if (state?.IsDiscovered(member) == true)
                        discovered++;
                }
                else if (showUndiscoveredCount && catalog.CanCountUndiscovered(member, state))
                {
                    undisclosed++;
                }
            }

            return new KnowledgeCollectionProgress(available.AsReadOnly(), discovered, undisclosed);
        }
    }

    public readonly struct KnowledgeCollectionProgress
    {
        internal KnowledgeCollectionProgress(IReadOnlyList<KnowledgeEntry> available, int discovered, int undiscovered)
        {
            Available = available;
            Discovered = discovered;
            Undiscovered = undiscovered;
        }

        public IReadOnlyList<KnowledgeEntry> Available { get; }
        public int Discovered { get; }
        public int Undiscovered { get; }
        public int Total => Available.Count + Undiscovered;
    }
}
