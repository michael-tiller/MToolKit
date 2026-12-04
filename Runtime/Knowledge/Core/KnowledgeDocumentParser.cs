using System;
using System.Collections.Generic;

namespace MToolKit.Knowledge
{
    public sealed class KnowledgeDocumentException : FormatException
    {
        public string Path { get; }
        public int Line { get; }

        internal KnowledgeDocumentException(string path, int line, string message)
            : base($"{path}({line}): {message}")
        {
            Path = path;
            Line = line;
        }
    }

    /// <summary>Parses version 1 of the portable Knowledge Markdown format.</summary>
    public static class KnowledgeDocumentParser
    {
        private const string Delimiter = "---";
        private const string Directive = ":::knowledge";
        private const string LockedDirective = ":::knowledge-locked";
        private static readonly char[] DirectiveSeparators = { ' ', '\t' };
        private static readonly HashSet<string> MetadataKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "schema", "id", "type", "title", "summary", "category", "tags", "visibility", "locale", "compose"
        };

        public static KnowledgeContribution Parse(string path, string text)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A source path is required.", nameof(path));
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var metadata = ReadMetadata(path, lines, out int end);

            MetadataField schema = Require(path, metadata, "schema", end);
            if (schema.Value != "1")
                throw new KnowledgeDocumentException(path, schema.Line, $"Unsupported schema version '{schema.Value}'. Expected '1'.");

            MetadataField id = Require(path, metadata, "id", end);
            var entryId = ReadId(path, id.Line, id.Value);
            MetadataField type = Require(path, metadata, "type", end);
            if (!KnowledgeSyntax.IsToken(type.Value))
                throw new KnowledgeDocumentException(path, type.Line, "Entry type must be a token.");

            MetadataField title = Require(path, metadata, "title", end);
            MetadataField category = Require(path, metadata, "category", end);
            if (!KnowledgeSyntax.IsCategory(category.Value))
                throw new KnowledgeDocumentException(path, category.Line, "Category must be a slash-separated token path.");

            MetadataField visibility = Require(path, metadata, "visibility", end);
            KnowledgeVisibility policy = ReadVisibility(path, visibility);
            string[] tags = metadata.TryGetValue("tags", out var tagField)
                ? ReadTags(path, tagField)
                : Array.Empty<string>();
            string locale = null;
            if (metadata.TryGetValue("locale", out var localeField))
            {
                if (!KnowledgeSyntax.IsLocale(localeField.Value))
                    throw new KnowledgeDocumentException(path, localeField.Line, "Locale must be a BCP 47-shaped key.");
                locale = localeField.Value;
            }

            var contribution = KnowledgeContributionKind.Authored;
            if (metadata.TryGetValue("compose", out var compose))
            {
                if (compose.Value != "supplement")
                    throw new KnowledgeDocumentException(path, compose.Line, "Compose must be 'supplement' when specified.");
                contribution = KnowledgeContributionKind.Supplement;
            }

            var sections = ReadSections(path, lines, end + 1);
            var entry = new KnowledgeEntry(entryId, type.Value, title.Value, category.Value, policy, tags, sections,
                locale, metadata.TryGetValue("summary", out var summary) ? summary.Value : null);
            return new KnowledgeContribution(entry, contribution, path);
        }

        private static Dictionary<string, MetadataField> ReadMetadata(string path, string[] lines, out int end)
        {
            if (lines[0] != Delimiter)
                throw new KnowledgeDocumentException(path, 1, "Expected an opening '---' metadata delimiter.");

            var metadata = new Dictionary<string, MetadataField>(StringComparer.Ordinal);
            for (int index = 1; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line == Delimiter)
                {
                    end = index;
                    return metadata;
                }
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                int colon = line.IndexOf(':');
                if (colon <= 0)
                    throw new KnowledgeDocumentException(path, index + 1, "Expected 'key: value' metadata.");

                string key = line.Substring(0, colon);
                if (!MetadataKeys.Contains(key))
                    throw new KnowledgeDocumentException(path, index + 1, $"Unknown metadata key '{key}'.");

                string value = line.Substring(colon + 1).Trim();
                if (value.Length == 0)
                    throw new KnowledgeDocumentException(path, index + 1, $"Metadata key '{key}' requires a value.");
                if (!metadata.TryAdd(key, new MetadataField(value, index + 1)))
                    throw new KnowledgeDocumentException(path, index + 1, $"Duplicate metadata key '{key}'.");
            }

            throw new KnowledgeDocumentException(path, lines.Length, "Expected a closing '---' metadata delimiter.");
        }

        private static MetadataField Require(string path, Dictionary<string, MetadataField> metadata, string key, int end)
        {
            if (metadata.TryGetValue(key, out var field))
                return field;
            throw new KnowledgeDocumentException(path, end + 1, $"Required metadata key '{key}' is missing.");
        }

        private static KnowledgeId ReadId(string path, int line, string value)
        {
            try
            {
                return new KnowledgeId(value);
            }
            catch (ArgumentException)
            {
                throw new KnowledgeDocumentException(path, line, $"Invalid knowledge identifier '{value}'.");
            }
        }

        private static KnowledgeVisibility ReadVisibility(string path, MetadataField field)
        {
            switch (field.Value)
            {
                case "public": return KnowledgeVisibility.Public;
                case "hidden": return KnowledgeVisibility.Hidden;
                case "placeholder": return KnowledgeVisibility.Placeholder;
                default:
                    throw new KnowledgeDocumentException(path, field.Line, "Visibility must be 'public', 'hidden' or 'placeholder'.");
            }
        }

        private static string[] ReadTags(string path, MetadataField field)
        {
            string[] tags = field.Value.Split(',');
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < tags.Length; index++)
            {
                string tag = tags[index].Trim();
                if (!KnowledgeSyntax.IsToken(tag))
                    throw new KnowledgeDocumentException(path, field.Line, $"Invalid tag '{tag}'.");
                if (!seen.Add(tag))
                    throw new KnowledgeDocumentException(path, field.Line, $"Duplicate tag '{tag}'.");
                tags[index] = tag;
            }

            return tags;
        }

        private static List<KnowledgeSection> ReadSections(string path, string[] lines, int start)
        {
            var sections = new List<KnowledgeSection>();
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            var header = new SectionHeader("body", "markdown", null, null, 0);
            int contentStart = start;
            var fence = new MarkdownFence();
            for (int index = start; index < lines.Length; index++)
            {
                string line = lines[index];
                if (fence.Consumes(line) || !line.StartsWith(Directive, StringComparison.Ordinal))
                    continue;

                AddSection(path, sections, usedIds, header, lines, contentStart, index);
                header = ReadSectionHeader(path, line, index + 1);
                contentStart = index + 1;
            }

            AddSection(path, sections, usedIds, header, lines, contentStart, lines.Length, fence.IsOpen);
            return sections;
        }

        private static SectionHeader ReadSectionHeader(string path, string line, int lineNumber)
        {
            string[] parts = line.Split(DirectiveSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts.Length > 4 || (parts[0] != Directive && parts[0] != LockedDirective))
                throw new KnowledgeDocumentException(path, lineNumber,
                    $"Expected '{Directive}' or '{LockedDirective}' followed by <section-id> <kind> [resource].");
            if (!KnowledgeSyntax.IsToken(parts[1]) || !KnowledgeSyntax.IsToken(parts[2]))
                throw new KnowledgeDocumentException(path, lineNumber, "Section ID and kind must be tokens.");

            string resource = parts.Length == 4 ? parts[3] : null;
            bool locked = parts[0] == LockedDirective;
            switch (parts[2])
            {
                case "reference":
                    if (resource == null)
                        throw new KnowledgeDocumentException(path, lineNumber, "A reference requires a target entry ID.");
                    int hash = resource.IndexOf('#');
                    string entry = hash < 0 ? resource : resource.Substring(0, hash);
                    string section = hash < 0 ? null : resource.Substring(hash + 1);
                    if (section != null && !KnowledgeSyntax.IsToken(section))
                        throw new KnowledgeDocumentException(path, lineNumber, "Reference section ID must be a token.");

                    var reference = new KnowledgeReference(ReadId(path, lineNumber, entry), section);
                    return new SectionHeader(parts[1], parts[2], null, reference, lineNumber, locked);

                case "media":
                case "dynamic":
                    if (resource == null)
                        throw new KnowledgeDocumentException(path, lineNumber, $"A '{parts[2]}' section requires a resource key.");
                    break;
            }

            if (resource != null && !KnowledgeSyntax.IsResource(resource))
                throw new KnowledgeDocumentException(path, lineNumber, $"Invalid resource key '{resource}'.");

            return new SectionHeader(parts[1], parts[2], resource, null, lineNumber, locked);
        }

        private static void AddSection(string path, List<KnowledgeSection> sections, HashSet<string> usedIds,
            SectionHeader header, string[] lines, int start, int end, bool preserveTrailingLines = false)
        {
            while (start < end && string.IsNullOrWhiteSpace(lines[start]))
                start++;
            if (!preserveTrailingLines)
            {
                while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
                    end--;
            }

            if (header.Line == 0 && start == end)
                return;
            if (header.Reference.HasValue && start < end)
                throw new KnowledgeDocumentException(path, start + 1, "A reference section must have a blank body.");
            if (!usedIds.Add(header.Id))
                throw new KnowledgeDocumentException(path, header.Line, $"Duplicate section ID '{header.Id}'.");

            string content = string.Join("\n", lines, start, end - start);
            sections.Add(new KnowledgeSection(header.Id, header.Kind, content, header.Resource, header.Reference,
                header.RequiresDiscovery));
        }

        private readonly struct MetadataField
        {
            public readonly string Value;
            public readonly int Line;

            public MetadataField(string value, int line)
            {
                Value = value;
                Line = line;
            }
        }

        private readonly struct SectionHeader
        {
            public readonly string Id;
            public readonly string Kind;
            public readonly string Resource;
            public readonly KnowledgeReference? Reference;
            public readonly int Line;
            public readonly bool RequiresDiscovery;

            public SectionHeader(string id, string kind, string resource, KnowledgeReference? reference, int line,
                bool requiresDiscovery = false)
            {
                Id = id;
                Kind = kind;
                Resource = resource;
                Reference = reference;
                Line = line;
                RequiresDiscovery = requiresDiscovery;
            }
        }

        private struct MarkdownFence
        {
            private char marker;
            private int length;

            public bool IsOpen => length > 0;

            public bool Consumes(string line)
            {
                int start = 0;
                while (start < line.Length && start < 4 && line[start] == ' ')
                    start++;

                if (start >= line.Length || start > 3 || (line[start] != '`' && line[start] != '~'))
                    return length > 0;

                char candidate = line[start];
                int end = start;
                while (end < line.Length && line[end] == candidate)
                    end++;
                int count = end - start;
                if (length > 0)
                {
                    // A closing fence uses the same marker, at least as many times, and only trailing space or tabs.
                    if (candidate == marker && count >= length && OnlySpaceOrTab(line, end))
                        length = 0;

                    return true;
                }

                if (count < 3 || (candidate == '`' && line.IndexOf(candidate, end) >= 0))
                    return false;

                marker = candidate;
                length = count;
                return true;
            }

            private static bool OnlySpaceOrTab(string value, int start)
            {
                for (int index = start; index < value.Length; index++)
                {
                    if (value[index] != ' ' && value[index] != '\t')
                        return false;
                }

                return true;
            }
        }
    }
}
