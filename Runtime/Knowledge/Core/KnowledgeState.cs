using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public enum KnowledgeChangeKind
    {
        Discovered,
        Revealed,
        Read,
        Restored
    }

    public readonly struct KnowledgeChange
    {
        internal KnowledgeChange(KnowledgeChangeKind kind, KnowledgeId entryId = default, string sectionId = null)
        {
            Kind = kind;
            EntryId = entryId;
            SectionId = sectionId;
        }

        public KnowledgeChangeKind Kind { get; }
        public KnowledgeId EntryId { get; }
        public string SectionId { get; }
    }

    public sealed class KnowledgeProgress
    {
        public string[] Discovered { get; set; } = Array.Empty<string>();
        public string[] Read { get; set; } = Array.Empty<string>();
        public KnowledgeRevelation[] Revealed { get; set; } = Array.Empty<KnowledgeRevelation>();
    }

    public sealed class KnowledgeRevelation
    {
        public string EntryId { get; set; }
        public string SectionId { get; set; }
    }

    /// <summary>Discovery and reading state for one caller-owned scope.</summary>
    public sealed class KnowledgeState
    {
        private HashSet<KnowledgeId> discovered = new HashSet<KnowledgeId>();
        private HashSet<KnowledgeId> read = new HashSet<KnowledgeId>();
        private HashSet<(KnowledgeId Entry, string Section)> revealed = new HashSet<(KnowledgeId, string)>();

        public event Action<KnowledgeId> Discovered;
        public event Action<KnowledgeChange> Changed;

        public bool IsDiscovered(KnowledgeId id) => discovered.Contains(id);
        public bool IsRead(KnowledgeId id) => read.Contains(id);
        public bool IsRevealed(KnowledgeId id, string sectionId) => revealed.Contains((id, sectionId));

        public bool Discover(KnowledgeId id)
        {
            id.RequireValue(nameof(id));
            if (!discovered.Add(id))
                return false;

            Changed?.Invoke(new KnowledgeChange(KnowledgeChangeKind.Discovered, id));
            Discovered?.Invoke(id);
            return true;
        }

        public bool Reveal(KnowledgeId id, string sectionId)
        {
            id.RequireValue(nameof(id));
            KnowledgeSyntax.RequireToken(sectionId, nameof(sectionId));
            if (!revealed.Add((id, sectionId)))
                return false;

            Changed?.Invoke(new KnowledgeChange(KnowledgeChangeKind.Revealed, id, sectionId));
            return true;
        }

        public bool MarkRead(KnowledgeId id)
        {
            id.RequireValue(nameof(id));
            if (!read.Add(id))
                return false;

            Changed?.Invoke(new KnowledgeChange(KnowledgeChangeKind.Read, id));
            return true;
        }

        public KnowledgeProgress Capture() => new KnowledgeProgress
        {
            Discovered = SortedValues(discovered),
            Read = SortedValues(read),
            Revealed = revealed.OrderBy(item => item.Entry).ThenBy(item => item.Section, StringComparer.Ordinal)
                .Select(item => new KnowledgeRevelation { EntryId = item.Entry.Value, SectionId = item.Section })
                .ToArray()
        };

        public void Restore(KnowledgeProgress progress)
        {
            if (progress == null)
                throw new ArgumentNullException(nameof(progress));

            var restoredDiscovered = ReadIds(progress.Discovered);
            var restoredRead = ReadIds(progress.Read);
            var restoredRevealed = new HashSet<(KnowledgeId, string)>();
            foreach (var section in progress.Revealed ?? Array.Empty<KnowledgeRevelation>())
            {
                if (section == null)
                    throw new ArgumentException("A revelation must specify an entry and section.", nameof(progress));
                KnowledgeSyntax.RequireToken(section.SectionId, nameof(section.SectionId));
                restoredRevealed.Add((new KnowledgeId(section.EntryId), section.SectionId));
            }

            if (discovered.SetEquals(restoredDiscovered) && read.SetEquals(restoredRead)
                && revealed.SetEquals(restoredRevealed))
                return;

            discovered = restoredDiscovered;
            read = restoredRead;
            revealed = restoredRevealed;
            Changed?.Invoke(new KnowledgeChange(KnowledgeChangeKind.Restored));
        }

        public void Reset() => Restore(new KnowledgeProgress());

        private static HashSet<KnowledgeId> ReadIds(string[] values) =>
            new HashSet<KnowledgeId>((values ?? Array.Empty<string>()).Select(value => new KnowledgeId(value)));

        private static string[] SortedValues(HashSet<KnowledgeId> ids) =>
            ids.OrderBy(id => id).Select(id => id.Value).ToArray();
    }
}
