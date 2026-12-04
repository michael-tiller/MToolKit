using System;
using System.Collections.Generic;

namespace MToolKit.Knowledge
{
    public enum KnowledgeContributionKind
    {
        Authored,
        Generated,
        Supplement
    }

    public sealed class KnowledgeContribution
    {
        public KnowledgeContribution(KnowledgeEntry entry, KnowledgeContributionKind kind, string source = null)
        {
            if (!Enum.IsDefined(typeof(KnowledgeContributionKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Entry = entry ?? throw new ArgumentNullException(nameof(entry));
            Kind = kind;
            Source = source;
        }

        public KnowledgeEntry Entry { get; }
        public KnowledgeContributionKind Kind { get; }
        public string Source { get; }
    }

    public readonly struct KnowledgeRelationship : IEquatable<KnowledgeRelationship>
    {
        public KnowledgeRelationship(KnowledgeId source, string type, KnowledgeId target)
        {
            source.RequireValue(nameof(source));
            target.RequireValue(nameof(target));
            KnowledgeSyntax.RequireToken(type, nameof(type));
            Source = source;
            Type = type;
            Target = target;
        }

        public KnowledgeId Source { get; }
        public string Type { get; }
        public KnowledgeId Target { get; }

        public bool Equals(KnowledgeRelationship other) =>
            Source == other.Source && Target == other.Target && StringComparer.Ordinal.Equals(Type, other.Type);

        public override bool Equals(object obj) => obj is KnowledgeRelationship other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Source, Type, Target);
        public override string ToString() => $"{Source} [{Type}] {Target}";
    }

    public interface IKnowledgeProvider
    {
        string Name { get; }
        IEnumerable<KnowledgeContribution> GetEntries();
        IEnumerable<KnowledgeRelationship> GetRelationships();
    }
}
