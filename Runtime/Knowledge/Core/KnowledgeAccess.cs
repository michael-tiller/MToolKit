using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MToolKit.Knowledge
{
    /// <summary>Limits publication independently from player-managed knowledge progress.</summary>
    public sealed class KnowledgeRestriction
    {
        private KnowledgeRestriction(KnowledgeId id, KnowledgeEntry preview)
        {
            id.RequireValue(nameof(id));
            Id = id;
            Preview = preview;
        }

        public KnowledgeId Id { get; }
        internal KnowledgeEntry Preview { get; }

        public static KnowledgeRestriction Hidden(KnowledgeId id) => new KnowledgeRestriction(id, null);

        public static KnowledgeRestriction Placeholder(KnowledgeId id, string title, string category, string hint)
        {
            id.RequireValue(nameof(id));
            var preview = new KnowledgeEntry(Obscure(id), "document", title, category,
                KnowledgeVisibility.Placeholder, summary: hint);
            return new KnowledgeRestriction(id, preview);
        }

        internal bool Matches(KnowledgeRestriction other)
        {
            if (Preview == null || other.Preview == null)
                return Preview == other.Preview;
            return Preview.Title == other.Preview.Title
                && Preview.Category == other.Preview.Category
                && Preview.Summary == other.Preview.Summary;
        }

        private static KnowledgeId Obscure(KnowledgeId id)
        {
            using var hash = SHA256.Create();
            var bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(id.Value));
            var token = BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
            return new KnowledgeId("undiscovered." + token);
        }
    }

    /// <summary>Holds the current publication restrictions for one gameplay scope.</summary>
    public sealed class KnowledgeAccess
    {
        private Dictionary<KnowledgeId, KnowledgeRestriction> restrictions =
            new Dictionary<KnowledgeId, KnowledgeRestriction>();
        private readonly Dictionary<KnowledgeId, KnowledgeId> aliases =
            new Dictionary<KnowledgeId, KnowledgeId>();

        public event Action<IReadOnlyList<KnowledgeId>> Changed;
        internal ulong Revision { get; private set; }

        public void Replace(IEnumerable<KnowledgeRestriction> restrictions)
        {
            if (restrictions == null)
                throw new ArgumentNullException(nameof(restrictions));

            var next = new Dictionary<KnowledgeId, KnowledgeRestriction>();
            foreach (var restriction in restrictions)
            {
                if (restriction == null)
                    throw new ArgumentException("A restriction is required.", nameof(restrictions));
                if (!next.TryAdd(restriction.Id, restriction))
                    throw new ArgumentException("Each identifier admits one restriction.", nameof(restrictions));
            }

            var changedIds = this.restrictions.Keys.Union(next.Keys)
                .Where(id => !this.restrictions.TryGetValue(id, out var before)
                    || !next.TryGetValue(id, out var after) || !before.Matches(after))
                .OrderBy(id => id).ToArray();
            if (changedIds.Length == 0)
                return;

            foreach (var restriction in next.Values)
                if (restriction.Preview != null)
                    aliases[restriction.Preview.Id] = restriction.Id;

            this.restrictions = next;
            Revision++;
            Changed?.Invoke(Array.AsReadOnly(changedIds));
        }

        internal bool TryGet(KnowledgeId id, out KnowledgeRestriction restriction) =>
            restrictions.TryGetValue(id, out restriction);

        internal KnowledgeId ResolveAlias(KnowledgeId id) =>
            aliases.TryGetValue(id, out var resolved) ? resolved : id;
    }
}
