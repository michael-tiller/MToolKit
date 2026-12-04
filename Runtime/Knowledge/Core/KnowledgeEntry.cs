using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    public enum KnowledgeVisibility
    {
        Public,
        Hidden,
        Placeholder
    }

    public sealed class KnowledgeEntry
    {
        public KnowledgeEntry(
            KnowledgeId id,
            string type,
            string title,
            string category,
            KnowledgeVisibility visibility = KnowledgeVisibility.Public,
            IEnumerable<string> tags = null,
            IEnumerable<KnowledgeSection> sections = null,
            string locale = null,
            string summary = null)
        {
            id.RequireValue(nameof(id));
            KnowledgeSyntax.RequireToken(type, nameof(type));
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("An entry title is required.", nameof(title));
            if (!KnowledgeSyntax.IsCategory(category))
                throw new ArgumentException("Expected a slash-separated knowledge category.", nameof(category));
            if (!Enum.IsDefined(typeof(KnowledgeVisibility), visibility))
                throw new ArgumentOutOfRangeException(nameof(visibility));
            if (locale != null && !KnowledgeSyntax.IsLocale(locale))
                throw new ArgumentException("Expected a locale key such as en-US.", nameof(locale));

            var tagArray = tags?.ToArray() ?? Array.Empty<string>();
            if (tagArray.Any(tag => !KnowledgeSyntax.IsToken(tag)))
                throw new ArgumentException("Tags must be lowercase knowledge tokens.", nameof(tags));
            if (tagArray.Distinct(StringComparer.Ordinal).Count() != tagArray.Length)
                throw new ArgumentException("Tags must be unique.", nameof(tags));
            Array.Sort(tagArray, StringComparer.Ordinal);

            var sectionArray = sections?.ToArray() ?? Array.Empty<KnowledgeSection>();
            if (sectionArray.Any(section => section == null))
                throw new ArgumentException("Sections must be non-null.", nameof(sections));
            if (sectionArray.Select(section => section.Id).Distinct(StringComparer.Ordinal).Count() != sectionArray.Length)
                throw new ArgumentException("Section identifiers must be unique within the entry.", nameof(sections));

            Id = id;
            Type = type;
            Title = title;
            Category = category;
            Visibility = visibility;
            Tags = Array.AsReadOnly(tagArray);
            Sections = Array.AsReadOnly(sectionArray);
            Locale = locale;
            Summary = summary;
            NeedsSectionProjection = sectionArray.Any(section => section.Reference.HasValue || section.RequiresDiscovery);
        }

        public KnowledgeId Id { get; }
        public string Type { get; }
        public string Title { get; }
        public string Category { get; }
        public KnowledgeVisibility Visibility { get; }
        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<KnowledgeSection> Sections { get; }
        public string Locale { get; }
        public string Summary { get; }

        internal bool NeedsSectionProjection { get; }
    }

    public readonly struct KnowledgeReference
    {
        public KnowledgeReference(KnowledgeId entryId, string sectionId = null)
        {
            entryId.RequireValue(nameof(entryId));
            if (sectionId != null)
                KnowledgeSyntax.RequireToken(sectionId, nameof(sectionId));

            EntryId = entryId;
            SectionId = sectionId;
        }

        public KnowledgeId EntryId { get; }
        public string SectionId { get; }
    }

    public sealed class KnowledgeSection
    {
        public KnowledgeSection(
            string id,
            string kind,
            string content = "",
            string resource = null,
            KnowledgeReference? reference = null,
            bool requiresDiscovery = false)
        {
            KnowledgeSyntax.RequireToken(id, nameof(id));
            KnowledgeSyntax.RequireToken(kind, nameof(kind));
            if (content == null)
                throw new ArgumentNullException(nameof(content));
            if (resource != null && !KnowledgeSyntax.IsResource(resource))
                throw new ArgumentException("Expected a logical resource key.", nameof(resource));

            if (kind == "reference")
            {
                if (!reference.HasValue)
                    throw new ArgumentException("A reference section requires a target.", nameof(reference));

                reference.Value.EntryId.RequireValue(nameof(reference));
                if (resource != null || !string.IsNullOrWhiteSpace(content))
                    throw new ArgumentException("A reference section carries only its target.", nameof(content));

                content = string.Empty;
            }
            else if (reference.HasValue)
            {
                throw new ArgumentException("Only a reference section can carry a target.", nameof(reference));
            }

            if ((kind == "media" || kind == "dynamic") && resource == null)
                throw new ArgumentException($"A {kind} section requires a resource key.", nameof(resource));

            Id = id;
            Kind = kind;
            Content = content;
            Resource = resource;
            Reference = reference;
            RequiresDiscovery = requiresDiscovery;
        }

        public string Id { get; }
        public string Kind { get; }
        public string Content { get; }
        public string Resource { get; }
        public KnowledgeReference? Reference { get; }
        public bool RequiresDiscovery { get; }
    }
}
