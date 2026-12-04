using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge
{
    /// <summary>A compiled, locale-aware catalog of authored contributions.</summary>
    public sealed class KnowledgePackage
    {
        private readonly KnowledgeContribution[][] variants;

        internal KnowledgePackage(IEnumerable<KnowledgeContribution> contributions)
        {
            variants = contributions.OrderBy(item => item.Entry.Id)
                .ThenBy(item => item.Entry.Locale, StringComparer.Ordinal)
                .GroupBy(item => item.Entry.Id)
                .Select(group => group.ToArray())
                .ToArray();
            foreach (var group in variants)
                ValidateVariants(group);
        }

        /// <summary>Parses source paths and Markdown into a deterministic runtime package.</summary>
        public static KnowledgePackage Compile(IEnumerable<KeyValuePair<string, string>> documents)
        {
            if (documents == null)
                throw new ArgumentNullException(nameof(documents));

            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            var contributions = new List<KnowledgeContribution>();
            foreach (var source in documents.Select(document => (
                Path: NormalizeSourcePath(document.Key), Markdown: document.Value))
                .OrderBy(document => document.Path, StringComparer.Ordinal))
            {
                if (!seenPaths.Add(source.Path))
                    throw new KnowledgeCatalogException($"Duplicate knowledge document source '{source.Path}'.");

                contributions.Add(KnowledgeDocumentParser.Parse(source.Path, source.Markdown));
            }

            return new KnowledgePackage(contributions);
        }

        /// <summary>Loads the versioned portable JSON package.</summary>
        public static KnowledgePackage Read(string json) => KnowledgePackageJson.Read(json);

        /// <summary>Writes canonical JSON. Encode the result as UTF-8 for interchange.</summary>
        public string Write() => KnowledgePackageJson.Write(GetContributions());

        /// <summary>Enumerates authored contributions including every locale variant in package order.</summary>
        public IEnumerable<KnowledgeContribution> GetContributions() => variants.SelectMany(group => group);

        /// <summary>Creates a provider with exactly one selected variant per authored entry.</summary>
        public IKnowledgeProvider Select(string locale, string fallback, string providerName = "authored-knowledge")
        {
            if (string.IsNullOrWhiteSpace(providerName))
                throw new ArgumentException("A knowledge provider name is required.", nameof(providerName));

            var candidates = LocaleChain(locale, nameof(locale)).Concat(LocaleChain(fallback, nameof(fallback)))
                .Append(null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var selected = new KnowledgeContribution[variants.Length];
            for (var index = 0; index < selected.Length; index++)
            {
                var group = variants[index];
                foreach (var candidate in candidates)
                {
                    selected[index] = Array.Find(group, item =>
                        StringComparer.OrdinalIgnoreCase.Equals(item.Entry.Locale, candidate));
                    if (selected[index] != null)
                        break;
                }

                if (selected[index] == null)
                {
                    throw new KnowledgeCatalogException(
                        $"No eligible translation for '{group[0].Entry.Id}' with locale '{locale}' and fallback '{fallback}'.");
                }
            }

            return new SelectedPackageProvider(providerName, selected);
        }

        internal static string NormalizeSourcePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A relative knowledge source path is required.", nameof(path));

            var normalized = path.Replace('\\', '/');
            if (normalized.Contains(':') || normalized.Split('/').Any(part =>
                part.Length == 0 || part == "." || part == ".."))
            {
                throw new ArgumentException($"Knowledge source path must be relative and canonical: '{path}'.", nameof(path));
            }

            return normalized;
        }

        private static IEnumerable<string> LocaleChain(string locale, string parameter)
        {
            if (locale == null)
                yield break;
            if (!KnowledgeSyntax.IsLocale(locale))
                throw new ArgumentException("Expected a locale key such as en-US.", parameter);

            while (true)
            {
                yield return locale;
                var separator = locale.LastIndexOf('-');
                if (separator < 0)
                    yield break;

                locale = locale.Substring(0, separator);
            }
        }

        private static void ValidateVariants(KnowledgeContribution[] group)
        {
            var seen = new Dictionary<string, KnowledgeContribution>(StringComparer.OrdinalIgnoreCase);
            var first = group[0];
            foreach (var variant in group)
            {
                var locale = variant.Entry.Locale ?? string.Empty;
                if (seen.TryGetValue(locale, out var previous))
                    throw VariantError(previous, variant, "duplicate locale");

                seen.Add(locale, variant);
                var entry = variant.Entry;
                var baseline = first.Entry;
                if (variant.Kind != first.Kind || entry.Type != baseline.Type ||
                    entry.Category != baseline.Category || entry.Visibility != baseline.Visibility ||
                    !entry.Tags.SequenceEqual(baseline.Tags, StringComparer.Ordinal) ||
                    entry.Sections.Count != baseline.Sections.Count)
                {
                    throw VariantError(first, variant, "ownership, category, visibility, tags and section structure must match");
                }

                for (var index = 0; index < entry.Sections.Count; index++)
                {
                    var section = entry.Sections[index];
                    var original = baseline.Sections[index];
                    if (section.Id != original.Id || section.Kind != original.Kind ||
                        section.RequiresDiscovery != original.RequiresDiscovery ||
                        section.Reference?.EntryId != original.Reference?.EntryId ||
                        section.Reference?.SectionId != original.Reference?.SectionId ||
                        (section.Kind == "dynamic" && section.Resource != original.Resource))
                    {
                        throw VariantError(first, variant, $"section '{section.Id}' does not match its translated structure");
                    }
                }
            }
        }

        private static KnowledgeCatalogException VariantError(
            KnowledgeContribution first, KnowledgeContribution second, string reason)
        {
            return new KnowledgeCatalogException(
                $"Knowledge variants for '{first.Entry.Id}' from '{first.Source}' and '{second.Source}' conflict: {reason}.");
        }

        private sealed class SelectedPackageProvider : IKnowledgeProvider
        {
            private readonly IReadOnlyList<KnowledgeContribution> entries;

            public SelectedPackageProvider(string name, KnowledgeContribution[] entries)
            {
                Name = name;
                this.entries = Array.AsReadOnly(entries);
            }

            public string Name { get; }
            public IEnumerable<KnowledgeContribution> GetEntries() => entries;
            public IEnumerable<KnowledgeRelationship> GetRelationships() => Array.Empty<KnowledgeRelationship>();
        }
    }
}
