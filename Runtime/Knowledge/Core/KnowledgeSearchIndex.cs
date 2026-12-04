using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public readonly struct KnowledgeSearchResult
    {
        internal KnowledgeSearchResult(IReadOnlyList<KnowledgeEntry> entries, int total, int undiscovered)
        {
            Entries = entries;
            Total = total;
            Undiscovered = undiscovered;
        }

        public IReadOnlyList<KnowledgeEntry> Entries { get; }
        public int Total { get; }
        public int Undiscovered { get; }
    }

    /// <summary>Indexes one catalog and discovery scope on their owning execution context.</summary>
    public sealed class KnowledgeSearchIndex : IDisposable
    {
        private readonly KnowledgeRegistry catalog;
        private readonly KnowledgeState state;
        private readonly Func<string, string> categoryLabel;
        private readonly Dictionary<KnowledgeId, IndexedEntry> entries = new Dictionary<KnowledgeId, IndexedEntry>();
        private ulong accessRevision;
        private bool disposed;

        public KnowledgeSearchIndex(KnowledgeRegistry catalog, KnowledgeState state,
            Func<string, string> categoryLabel = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.state = state;
            this.categoryLabel = categoryLabel;
            Rebuild();
            if (state != null)
                state.Changed += OnChanged;
            if (catalog.Access != null)
                catalog.Access.Changed += OnAccessChanged;
        }

        public IReadOnlyList<string> GetCategories()
        {
            SynchronizeAccess();
            return Array.AsReadOnly(entries.Values.Select(item => item.Category).Distinct(StringComparer.Ordinal)
                .OrderBy(category => category, StringComparer.Ordinal).ToArray());
        }

        public KnowledgeSearchResult Search(string text, string category = null, int offset = 0, int limit = 50,
            string tag = null)
        {
            if (offset < 0)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (limit <= 0)
                throw new ArgumentOutOfRangeException(nameof(limit));

            SynchronizeAccess();
            var terms = Normalize(text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = new List<(KnowledgeId Id, int Score)>();
            int undiscovered = 0;
            foreach (var item in entries.Values)
            {
                if (!item.IsInCategory(category) || (tag != null && !item.Tags.Contains(tag, StringComparer.Ordinal)))
                    continue;

                int score = item.Score(terms);
                if (score >= 0)
                {
                    matches.Add((item.Id, score));
                    if (item.Undiscovered)
                        undiscovered++;
                }
            }

            matches.Sort((left, right) =>
            {
                int relevance = right.Score.CompareTo(left.Score);
                return relevance == 0 ? left.Id.CompareTo(right.Id) : relevance;
            });
            var page = matches.Skip(offset).Take(limit)
                .Select(match => catalog.FindForBrowse(match.Id, state).Entry).ToArray();
            return new KnowledgeSearchResult(Array.AsReadOnly(page), matches.Count, undiscovered);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            if (state != null)
                state.Changed -= OnChanged;
            if (catalog.Access != null)
                catalog.Access.Changed -= OnAccessChanged;
            entries.Clear();
        }

        private void OnChanged(KnowledgeChange change)
        {
            if (disposed)
                return;
            switch (change.Kind)
            {
                case KnowledgeChangeKind.Restored:
                    Rebuild();
                    break;
                case KnowledgeChangeKind.Discovered:
                case KnowledgeChangeKind.Revealed:
                    Reindex(catalog.ResolveId(change.EntryId));
                    break;
            }
        }

        private void OnAccessChanged(IReadOnlyList<KnowledgeId> changed)
        {
            var revision = catalog.Access.Revision;
            if (disposed || accessRevision == revision)
                return;
            if (accessRevision + 1 != revision)
            {
                Rebuild();
                return;
            }
            foreach (var id in changed)
                Reindex(id);
            accessRevision = revision;
        }

        private void SynchronizeAccess()
        {
            // An earlier subscriber can query during publication of a restriction change.
            if (!disposed && catalog.Access != null && accessRevision != catalog.Access.Revision)
                Rebuild();
        }

        private void Rebuild()
        {
            entries.Clear();
            foreach (var (id, lookup) in catalog.Browse(state))
                Index(id, lookup);
            accessRevision = catalog.Access?.Revision ?? 0;
        }

        private void Reindex(KnowledgeId id)
        {
            var lookup = catalog.FindForBrowse(id, state);
            if (lookup.Entry == null)
                entries.Remove(id);
            else
                Index(id, lookup);
        }

        private void Index(KnowledgeId id, KnowledgeLookup lookup) =>
            entries[id] = new IndexedEntry(id, lookup, categoryLabel?.Invoke(lookup.Entry.Category));

        private static string Normalize(string text) => (text ?? string.Empty).ToUpperInvariant();

        private sealed class IndexedEntry
        {
            private readonly string title;
            private readonly string metadata;
            private readonly string body;

            public IndexedEntry(KnowledgeId id, KnowledgeLookup lookup, string label)
            {
                var entry = lookup.Entry;
                Id = id;
                Category = entry.Category;
                Undiscovered = lookup.Availability == KnowledgeAvailability.Undiscovered;
                Tags = entry.Tags;
                title = Normalize(entry.Title);
                metadata = Normalize(string.Join(" ", entry.Summary, entry.Category, label,
                    string.Join(" ", entry.Tags)));
                body = Normalize(string.Join("\n", entry.Sections.Where(section => section.Kind == "markdown")
                    .Select(section => section.Content)));
            }

            public KnowledgeId Id { get; }
            public string Category { get; }
            public bool Undiscovered { get; }
            public IReadOnlyList<string> Tags { get; }

            public bool IsInCategory(string selected) => selected == null || Category == selected
                || (Category.Length > selected.Length && Category[selected.Length] == '/'
                    && Category.StartsWith(selected, StringComparison.Ordinal));

            public int Score(string[] terms)
            {
                int score = 0;
                foreach (var term in terms)
                {
                    if (title == term)
                        score += 8;
                    else if (title.StartsWith(term, StringComparison.Ordinal))
                        score += 6;
                    else if (title.Contains(term, StringComparison.Ordinal))
                        score += 4;
                    else if (metadata.Contains(term, StringComparison.Ordinal))
                        score += 2;
                    else if (body.Contains(term, StringComparison.Ordinal))
                        score++;
                    else
                        return -1;
                }

                return score;
            }
        }
    }
}
