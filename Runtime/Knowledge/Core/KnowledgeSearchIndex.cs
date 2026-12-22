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
        private readonly Func<KnowledgeEntry, IReadOnlyList<string>> browsePaths;
        private readonly Dictionary<KnowledgeId, IndexedEntry> entries = new Dictionary<KnowledgeId, IndexedEntry>();
        private ulong accessRevision;
        private bool disposed;

        public KnowledgeSearchIndex(KnowledgeRegistry catalog, KnowledgeState state,
            Func<string, string> categoryLabel = null)
            : this(catalog, state, categoryLabel, null)
        {
        }

        /// <summary>Indexes optional browse placements independently of composition categories.
        /// The placement callback receives readable entries only.</summary>
        public KnowledgeSearchIndex(KnowledgeRegistry catalog, KnowledgeState state,
            Func<string, string> categoryLabel, Func<KnowledgeEntry, IReadOnlyList<string>> browsePaths)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.state = state;
            this.categoryLabel = categoryLabel;
            this.browsePaths = browsePaths;
            Rebuild();
            if (state != null)
                state.Changed += OnChanged;
            if (catalog.Access != null)
                catalog.Access.Changed += OnAccessChanged;
        }

        public IReadOnlyList<string> GetCategories()
        {
            SynchronizeAccess();
            return Array.AsReadOnly(entries.Values.SelectMany(item => item.Paths).Distinct(StringComparer.Ordinal)
                .OrderBy(category => category, StringComparer.Ordinal).ToArray());
        }

        public IReadOnlyList<string> GetBrowsePaths(KnowledgeId id)
        {
            SynchronizeAccess();
            return entries.TryGetValue(catalog.ResolveId(id), out var item) ? item.Paths : Array.Empty<string>();
        }

        public KnowledgeSearchResult Search(string text, string category = null, int offset = 0, int limit = 50,
            string tag = null) => Search(text, category, offset, limit, tag, false);

        public KnowledgeSearchResult ListDirect(string category, int offset = 0, int limit = 50) =>
            Search(string.Empty, category, offset, limit, null, true);

        private KnowledgeSearchResult Search(string text, string category, int offset, int limit, string tag,
            bool directCategory)
        {
            if (offset < 0)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (limit <= 0)
                throw new ArgumentOutOfRangeException(nameof(limit));

            SynchronizeAccess();
            var terms = Normalize(text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = new List<(KnowledgeId Id, int Score, string Title)>();
            int undiscovered = 0;
            foreach (var item in entries.Values)
            {
                if (!item.IsInCategory(category, directCategory) ||
                    (tag != null && !item.Tags.Contains(tag, StringComparer.Ordinal)))
                    continue;

                int score = item.Score(terms);
                if (score >= 0)
                {
                    matches.Add((item.Id, score, item.Title));
                    if (item.Undiscovered)
                        undiscovered++;
                }
            }

            matches.Sort((left, right) =>
            {
                int relevance = right.Score.CompareTo(left.Score);
                if (relevance != 0) return relevance;
                if (terms.Length == 0)
                {
                    int titleOrder = string.CompareOrdinal(left.Title, right.Title);
                    if (titleOrder != 0) return titleOrder;
                }
                return left.Id.CompareTo(right.Id);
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

        private void Index(KnowledgeId id, KnowledgeLookup lookup)
        {
            var entry = lookup.Entry;
            var paths = lookup.Availability == KnowledgeAvailability.Available ? browsePaths?.Invoke(entry) : null;
            var distinct = paths == null ? new[] { entry.Category } :
                paths.Where(KnowledgeSyntax.IsCategory).Distinct(StringComparer.Ordinal).ToArray();
            entries[id] = new IndexedEntry(id, lookup, distinct, categoryLabel);
        }

        private static string Normalize(string text) => (text ?? string.Empty).ToUpperInvariant();

        private sealed class IndexedEntry
        {
            private readonly string title;
            private readonly string metadata;
            private readonly string body;

            public IndexedEntry(KnowledgeId id, KnowledgeLookup lookup, string[] paths, Func<string, string> label)
            {
                var entry = lookup.Entry;
                Id = id;
                Paths = Array.AsReadOnly(paths);
                Undiscovered = lookup.Availability == KnowledgeAvailability.Undiscovered;
                Tags = entry.Tags;
                title = Normalize(entry.Title);
                metadata = Normalize(string.Join(" ", entry.Summary, entry.Category, string.Join(" ", paths),
                    label == null ? null : string.Join(" ", paths.Select(label)),
                    string.Join(" ", entry.Tags)));
                body = Normalize(string.Join("\n", entry.Sections.Where(section => section.Kind == "markdown")
                    .Select(section => section.Content)));
            }

            public KnowledgeId Id { get; }
            public string Title => title;
            public IReadOnlyList<string> Paths { get; }
            public bool Undiscovered { get; }
            public IReadOnlyList<string> Tags { get; }

            public bool IsInCategory(string selected, bool direct)
            {
                if (selected == null) return true;
                for (int i = 0; i < Paths.Count; i++)
                {
                    string path = Paths[i];
                    if (path == selected || !direct && path.Length > selected.Length &&
                        path[selected.Length] == '/' && path.StartsWith(selected, StringComparison.Ordinal))
                        return true;
                }
                return false;
            }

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
