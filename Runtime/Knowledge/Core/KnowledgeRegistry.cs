using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public enum KnowledgeAvailability
    {
        Missing,
        Undiscovered,
        Available
    }

    public readonly struct KnowledgeLookup
    {
        internal KnowledgeLookup(KnowledgeAvailability availability, KnowledgeEntry entry = null)
        {
            Availability = availability;
            Entry = entry;
        }

        public KnowledgeAvailability Availability { get; }
        public KnowledgeEntry Entry { get; }
    }

    public sealed class KnowledgeCatalogException : Exception
    {
        public KnowledgeCatalogException(string message) : base(message)
        {
        }
    }

    public sealed class KnowledgeRegistry
    {
        private readonly Dictionary<KnowledgeId, KnowledgeEntry> entries;
        private readonly KnowledgeEntry[] sortedEntries;
        private readonly Dictionary<string, List<KnowledgeEntry>> categories =
            new Dictionary<string, List<KnowledgeEntry>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<KnowledgeEntry>> tags =
            new Dictionary<string, List<KnowledgeEntry>>(StringComparer.Ordinal);
        private readonly Dictionary<KnowledgeId, List<KnowledgeRelationship>> outgoing =
            new Dictionary<KnowledgeId, List<KnowledgeRelationship>>();
        private readonly Dictionary<KnowledgeId, List<KnowledgeRelationship>> incoming =
            new Dictionary<KnowledgeId, List<KnowledgeRelationship>>();

        private KnowledgeRegistry(
            Dictionary<KnowledgeId, KnowledgeEntry> entries,
            IEnumerable<KnowledgeRelationship> relationships)
        {
            this.entries = entries;
            sortedEntries = entries.Values.OrderBy(entry => entry.Id).ToArray();
            foreach (var entry in sortedEntries)
            {
                var category = entry.Category;
                while (true)
                {
                    Index(categories, category, entry);
                    var separator = category.LastIndexOf('/');
                    if (separator < 0)
                        break;
                    category = category.Substring(0, separator);
                }

                foreach (var tag in entry.Tags)
                    Index(tags, tag, entry);
            }

            foreach (var edge in relationships.OrderBy(edge => edge.Source).ThenBy(edge => edge.Target)
                .ThenBy(edge => edge.Type, StringComparer.Ordinal))
            {
                Index(outgoing, edge.Source, edge);
                Index(incoming, edge.Target, edge);
            }
        }

        public static KnowledgeRegistry Build(IEnumerable<IKnowledgeProvider> providers)
        {
            if (providers == null)
                throw new ArgumentNullException(nameof(providers));

            var namedProviders = providers.Select(provider => (
                Provider: provider,
                Name: provider?.Name)).ToArray();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var contributions = new Dictionary<KnowledgeId, List<(KnowledgeContribution Value, string Origin)>>();
            var edges = new Dictionary<KnowledgeRelationship, string>();
            foreach (var (provider, name) in namedProviders.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(name))
                    throw new KnowledgeCatalogException("Each knowledge provider requires a name.");
                if (!names.Add(name))
                    throw new KnowledgeCatalogException($"Duplicate knowledge provider name '{name}'.");

                var providerEntries = provider.GetEntries()
                    ?? throw new KnowledgeCatalogException($"Provider '{name}' returned no entry sequence.");
                foreach (var contribution in providerEntries)
                {
                    if (contribution == null)
                        throw new KnowledgeCatalogException($"Provider '{name}' returned a null contribution.");
                    var origin = contribution.Source == null ? name : $"{name} ({contribution.Source})";
                    Index(contributions, contribution.Entry.Id, (contribution, origin));
                }

                var providerEdges = provider.GetRelationships()
                    ?? throw new KnowledgeCatalogException($"Provider '{name}' returned no relationship sequence.");
                foreach (var edge in providerEdges)
                {
                    if (edge.Source.Value == null || edge.Target.Value == null || edge.Type == null)
                        throw new KnowledgeCatalogException($"Provider '{name}' returned a default relationship.");
                    if (edges.TryGetValue(edge, out var previous))
                        throw new KnowledgeCatalogException($"Duplicate relationship '{edge}' from '{previous}' and '{name}'.");
                    edges.Add(edge, name);
                }
            }

            var entries = new Dictionary<KnowledgeId, KnowledgeEntry>();
            foreach (var group in contributions.OrderBy(group => group.Key))
                entries.Add(group.Key, Compose(group.Key, group.Value));

            foreach (var pair in edges)
            {
                if (!entries.ContainsKey(pair.Key.Source) || !entries.ContainsKey(pair.Key.Target))
                    throw new KnowledgeCatalogException($"Relationship '{pair.Key}' from '{pair.Value}' has an unknown endpoint.");
            }

            ValidateReferences(entries, contributions);
            return new KnowledgeRegistry(entries, edges.Keys);
        }

        public KnowledgeLookup Find(KnowledgeId id, KnowledgeState state = null)
        {
            if (!entries.TryGetValue(id, out var entry))
                return default;
            if (IsVisible(entry, state))
                return new KnowledgeLookup(KnowledgeAvailability.Available, Project(entry, state));
            return entry.Visibility == KnowledgeVisibility.Placeholder
                ? new KnowledgeLookup(KnowledgeAvailability.Undiscovered)
                : default;
        }

        public IReadOnlyList<KnowledgeEntry> ByCategory(string category, KnowledgeState state = null) =>
            ListVisible(categories, category, state);

        public IReadOnlyList<KnowledgeEntry> ByTag(string tag, KnowledgeState state = null) =>
            ListVisible(tags, tag, state);

        public IReadOnlyList<KnowledgeEntry> List(KnowledgeState state = null) =>
            Array.AsReadOnly(sortedEntries.Where(entry => IsVisible(entry, state))
                .Select(entry => Project(entry, state)).ToArray());

        internal bool Contains(KnowledgeId id) => entries.ContainsKey(id);

        public IReadOnlyList<KnowledgeRelationship> GetOutgoing(
            KnowledgeId id, KnowledgeState state = null, string type = null) =>
            GetVisibleEdges(outgoing, id, state, type, edge => edge.Target);

        public IReadOnlyList<KnowledgeRelationship> GetIncoming(
            KnowledgeId id, KnowledgeState state = null, string type = null) =>
            GetVisibleEdges(incoming, id, state, type, edge => edge.Source);

        private static KnowledgeEntry Compose(
            KnowledgeId id, List<(KnowledgeContribution Value, string Origin)> contributions)
        {
            var owners = contributions.Where(item => item.Value.Kind != KnowledgeContributionKind.Supplement).ToArray();
            var supplements = contributions.Where(item => item.Value.Kind == KnowledgeContributionKind.Supplement).ToArray();
            if (owners.Length != 1 || supplements.Length > 1)
                throw Conflict(id, contributions, "expected one owner and at most one supplement");
            if (supplements.Length == 0)
                return owners[0].Value.Entry;
            if (owners[0].Value.Kind != KnowledgeContributionKind.Generated)
                throw Conflict(id, contributions, "only a generated owner can receive a supplement");

            var generated = owners[0].Value.Entry;
            var authored = supplements[0].Value.Entry;
            if (generated.Type != authored.Type || generated.Category != authored.Category
                || generated.Visibility != authored.Visibility)
            {
                throw Conflict(id, contributions, "supplement type, category and visibility must match the owner");
            }

            if (generated.Locale != null && authored.Locale != null
                && !StringComparer.OrdinalIgnoreCase.Equals(generated.Locale, authored.Locale))
            {
                throw Conflict(id, contributions, "supplement and owner specify different locales");
            }

            var sharedSection = authored.Sections.Select(section => section.Id)
                .Intersect(generated.Sections.Select(section => section.Id), StringComparer.Ordinal)
                .FirstOrDefault();
            if (sharedSection != null)
                throw Conflict(id, contributions, $"section '{sharedSection}' is declared by both contributions");

            return new KnowledgeEntry(id, generated.Type, authored.Title, generated.Category, generated.Visibility,
                authored.Tags.Union(generated.Tags, StringComparer.Ordinal),
                authored.Sections.Concat(generated.Sections), authored.Locale ?? generated.Locale,
                authored.Summary ?? generated.Summary);
        }

        private static KnowledgeCatalogException Conflict(
            KnowledgeId id, List<(KnowledgeContribution Value, string Origin)> contributions, string reason)
        {
            var sources = contributions.Select(item => $"{item.Value.Kind} from '{item.Origin}'");
            return new KnowledgeCatalogException($"Conflicting entry '{id}': {reason}. {string.Join("; ", sources)}.");
        }

        private static void ValidateReferences(
            Dictionary<KnowledgeId, KnowledgeEntry> entries,
            Dictionary<KnowledgeId, List<(KnowledgeContribution Value, string Origin)>> contributions)
        {
            foreach (var entry in entries.Values.Where(entry => entry.NeedsSectionProjection))
            {
                foreach (var section in entry.Sections.Where(section => section.Reference.HasValue))
                {
                    var reference = section.Reference.Value;
                    if (entries.TryGetValue(reference.EntryId, out var target)
                        && (reference.SectionId == null || target.Sections.Any(anchor =>
                            anchor.Id == reference.SectionId && !anchor.Reference.HasValue)))
                    {
                        continue;
                    }

                    var origin = contributions[entry.Id].Single(item => item.Value.Entry.Sections.Contains(section)).Origin;
                    var anchorSuffix = reference.SectionId == null ? string.Empty : $"#{reference.SectionId}";
                    throw new KnowledgeCatalogException(
                        $"Entry '{entry.Id}' section '{section.Id}' from '{origin}' has an invalid reference to " +
                        $"'{reference.EntryId}{anchorSuffix}'.");
                }
            }
        }

        private bool IsVisible(KnowledgeId id, KnowledgeState state) =>
            entries.TryGetValue(id, out var entry) && IsVisible(entry, state);

        private static bool IsVisible(KnowledgeEntry entry, KnowledgeState state) =>
            entry.Visibility == KnowledgeVisibility.Public || state?.IsDiscovered(entry.Id) == true;

        private KnowledgeEntry Project(KnowledgeEntry entry, KnowledgeState state)
        {
            if (!entry.NeedsSectionProjection)
                return entry;

            var visibleSections = entry.Sections.Where(section => IsSectionVisible(entry.Id, section, state)
                && (!section.Reference.HasValue || IsReferenceVisible(section.Reference.Value, state))).ToArray();
            if (visibleSections.Length == entry.Sections.Count)
                return entry;

            return new KnowledgeEntry(entry.Id, entry.Type, entry.Title, entry.Category, entry.Visibility,
                entry.Tags, visibleSections, entry.Locale, entry.Summary);
        }

        private bool IsReferenceVisible(KnowledgeReference reference, KnowledgeState state)
        {
            if (!entries.TryGetValue(reference.EntryId, out var entry) || !IsVisible(entry, state))
                return false;

            return reference.SectionId == null || entry.Sections.Any(section =>
                section.Id == reference.SectionId && IsSectionVisible(entry.Id, section, state));
        }

        private static bool IsSectionVisible(KnowledgeId entryId, KnowledgeSection section, KnowledgeState state) =>
            !section.RequiresDiscovery || state?.IsRevealed(entryId, section.Id) == true;

        private IReadOnlyList<KnowledgeEntry> ListVisible(
            Dictionary<string, List<KnowledgeEntry>> index, string key, KnowledgeState state)
        {
            if (key == null || !index.TryGetValue(key, out var matches))
                return Array.Empty<KnowledgeEntry>();
            return Array.AsReadOnly(matches.Where(entry => IsVisible(entry, state))
                .Select(entry => Project(entry, state)).ToArray());
        }

        private IReadOnlyList<KnowledgeRelationship> GetVisibleEdges(
            Dictionary<KnowledgeId, List<KnowledgeRelationship>> index, KnowledgeId id,
            KnowledgeState state, string type, Func<KnowledgeRelationship, KnowledgeId> otherEndpoint)
        {
            if (!IsVisible(id, state) || !index.TryGetValue(id, out var edges))
                return Array.Empty<KnowledgeRelationship>();
            return Array.AsReadOnly(edges.Where(edge =>
                (type == null || type == edge.Type) && IsVisible(otherEndpoint(edge), state)).ToArray());
        }

        private static void Index<TKey, TValue>(Dictionary<TKey, List<TValue>> index, TKey key, TValue value)
        {
            if (!index.TryGetValue(key, out var values))
            {
                values = new List<TValue>();
                index.Add(key, values);
            }

            values.Add(value);
        }
    }
}
