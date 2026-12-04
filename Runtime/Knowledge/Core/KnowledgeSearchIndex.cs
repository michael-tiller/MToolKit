using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public readonly struct KnowledgeSearchResult
    {
        internal KnowledgeSearchResult(IReadOnlyList<KnowledgeEntry> entries, int total)
        {
            Entries = entries;
            Total = total;
        }

        public IReadOnlyList<KnowledgeEntry> Entries { get; }
        public int Total { get; }
    }

    /// <summary>Indexes one catalog and discovery scope on their owning execution context.</summary>
    public sealed class KnowledgeSearchIndex : IDisposable
    {
        private readonly KnowledgeRegistry catalog;
        private readonly KnowledgeState state;
        private readonly Func<string, string> categoryLabel;
        private readonly Dictionary<KnowledgeId, IndexedEntry> entries = new Dictionary<KnowledgeId, IndexedEntry>();

        public KnowledgeSearchIndex(KnowledgeRegistry catalog, KnowledgeState state,
            Func<string, string> categoryLabel = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.state = state;
            this.categoryLabel = categoryLabel;
            Rebuild();
            if (state != null)
                state.Changed += OnChanged;
        }

        public KnowledgeSearchResult Search(string text, string category = null, int offset = 0, int limit = 50,
            string tag = null)
        {
            if (offset < 0)
                throw new ArgumentOutOfRangeException(nameof(offset));
            if (limit <= 0)
                throw new ArgumentOutOfRangeException(nameof(limit));

            var terms = Normalize(text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = new List<(KnowledgeId Id, int Score)>();
            foreach (var item in entries.Values)
            {
                if (!item.IsInCategory(category) || (tag != null && !item.Tags.Contains(tag, StringComparer.Ordinal)))
                    continue;

                int score = item.Score(terms);
                if (score >= 0)
                    matches.Add((item.Id, score));
            }

            matches.Sort((left, right) =>
            {
                int relevance = right.Score.CompareTo(left.Score);
                return relevance == 0 ? left.Id.CompareTo(right.Id) : relevance;
            });
            var page = matches.Skip(offset).Take(limit).Select(match => catalog.Find(match.Id, state).Entry).ToArray();
            return new KnowledgeSearchResult(Array.AsReadOnly(page), matches.Count);
        }

        public void Dispose()
        {
            if (state != null)
                state.Changed -= OnChanged;
            entries.Clear();
        }

        private void OnChanged(KnowledgeChange change)
        {
            switch (change.Kind)
            {
                case KnowledgeChangeKind.Restored:
                    Rebuild();
                    break;
                case KnowledgeChangeKind.Discovered:
                case KnowledgeChangeKind.Revealed:
                    var entry = catalog.Find(change.EntryId, state).Entry;
                    if (entry != null)
                        Index(entry);
                    break;
            }
        }

        private void Rebuild()
        {
            entries.Clear();
            foreach (var entry in catalog.List(state))
                Index(entry);
        }

        private void Index(KnowledgeEntry entry) =>
            entries[entry.Id] = new IndexedEntry(entry, categoryLabel?.Invoke(entry.Category));

        private static string Normalize(string text) => (text ?? string.Empty).ToUpperInvariant();

        private sealed class IndexedEntry
        {
            private readonly string category;
            private readonly string title;
            private readonly string metadata;
            private readonly string body;

            public IndexedEntry(KnowledgeEntry entry, string label)
            {
                Id = entry.Id;
                category = entry.Category;
                Tags = entry.Tags;
                title = Normalize(entry.Title);
                metadata = Normalize(string.Join(" ", entry.Summary, entry.Category, label,
                    string.Join(" ", entry.Tags)));
                body = Normalize(string.Join("\n", entry.Sections.Where(section => section.Kind == "markdown")
                    .Select(section => section.Content)));
            }

            public KnowledgeId Id { get; }
            public IReadOnlyList<string> Tags { get; }

            public bool IsInCategory(string selected) => selected == null || category == selected
                || (category.Length > selected.Length && category[selected.Length] == '/'
                    && category.StartsWith(selected, StringComparison.Ordinal));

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
