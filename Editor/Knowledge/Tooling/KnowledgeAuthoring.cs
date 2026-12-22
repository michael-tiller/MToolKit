using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MToolKit.Knowledge.Tooling
{
    public enum KnowledgeDiagnosticSeverity { Error, Warning }

    public sealed class KnowledgeDiagnostic
    {
        public KnowledgeDiagnostic(KnowledgeDiagnosticSeverity severity, string code, string message,
            string path = null, int? line = null)
        {
            Severity = severity;
            Code = code;
            Message = message;
            Path = path;
            Line = line;
        }

        public KnowledgeDiagnosticSeverity Severity { get; }
        public string Code { get; }
        public string Message { get; }
        public string Path { get; }
        public int? Line { get; }

        public override string ToString()
        {
            var location = Path == null ? string.Empty : Line.HasValue
                ? FormattableString.Invariant($"{Path}({Line}) ") : Path + " ";
            return $"{location}{Severity.ToString().ToLowerInvariant()} {Code} {Message}";
        }
    }

    public sealed class KnowledgeEntryCoverage
    {
        internal KnowledgeEntryCoverage(KnowledgeId id, string category, bool hasEntity, bool generated,
            string[] locales, string[] missingLocales, bool orphaned)
        {
            Id = id;
            Category = category;
            HasEntity = hasEntity;
            Generated = generated;
            Locales = Array.AsReadOnly(locales);
            MissingLocales = Array.AsReadOnly(missingLocales);
            Orphaned = orphaned;
        }

        public KnowledgeId Id { get; }
        public string Category { get; }
        public bool HasEntity { get; }
        public bool Generated { get; }
        public bool Authored => Locales.Count > 0;
        public IReadOnlyList<string> Locales { get; }
        public IReadOnlyList<string> MissingLocales { get; }
        public bool Orphaned { get; }
    }

    public sealed class KnowledgeCategoryCoverage
    {
        internal KnowledgeCategoryCoverage(string category, IEnumerable<KnowledgeEntryCoverage> entries)
        {
            Category = category;
            var rows = entries.ToArray();
            Entities = rows.Count(row => row.HasEntity);
            Authored = rows.Count(row => row.HasEntity && row.Authored);
            GeneratedOnly = rows.Count(row => row.Generated && !row.Authored);
            Orphaned = rows.Count(row => row.Orphaned);
            Entries = rows.Length;
        }

        public string Category { get; }
        public int Entries { get; }
        public int Entities { get; }
        public int Authored { get; }
        public int GeneratedOnly { get; }
        public int Orphaned { get; }
    }

    public sealed class KnowledgeAnalysis
    {
        internal KnowledgeAnalysis(KnowledgePackage package, IEnumerable<KnowledgeDiagnostic> diagnostics,
            IReadOnlyList<KnowledgeEntryCoverage> entries = null, IReadOnlyList<string> mediaKeys = null,
            IReadOnlyList<string> resolverKeys = null)
        {
            Package = package;
            Diagnostics = Array.AsReadOnly(diagnostics.OrderBy(item => item.Path, StringComparer.Ordinal)
                .ThenBy(item => item.Line).ThenBy(item => item.Code, StringComparer.Ordinal)
                .ThenBy(item => item.Message, StringComparer.Ordinal).ToArray());
            Entries = entries ?? Array.Empty<KnowledgeEntryCoverage>();
            Categories = Array.AsReadOnly(Entries.GroupBy(row => row.Category, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new KnowledgeCategoryCoverage(group.Key, group)).ToArray());
            MediaKeys = mediaKeys ?? Array.Empty<string>();
            ResolverKeys = resolverKeys ?? Array.Empty<string>();
        }

        public KnowledgePackage Package { get; }
        public IReadOnlyList<KnowledgeDiagnostic> Diagnostics { get; }
        public IReadOnlyList<KnowledgeEntryCoverage> Entries { get; }
        public IReadOnlyList<KnowledgeCategoryCoverage> Categories { get; }
        public IReadOnlyList<string> MediaKeys { get; }
        public IReadOnlyList<string> ResolverKeys { get; }
        public bool IsValid => !Diagnostics.Any(item => item.Severity == KnowledgeDiagnosticSeverity.Error);
    }

    public static class KnowledgeAuthoring
    {
        public static KnowledgeAnalysis Inspect(KnowledgePackage package, KnowledgeEntityInventory inventory = null)
        {
            if (package == null)
                throw new ArgumentNullException(nameof(package));

            var authored = package.GetContributions().GroupBy(item => item.Entry.Id)
                .ToDictionary(group => group.Key, group => group.ToArray());
            var entities = inventory?.Entities.ToDictionary(entity => entity.KnowledgeId)
                ?? new Dictionary<KnowledgeId, KnowledgeInventoryEntity>();
            var allIds = authored.Keys.Union(entities.Keys).OrderBy(id => id);
            var diagnostics = new List<KnowledgeDiagnostic>();
            var coverage = new List<KnowledgeEntryCoverage>();
            var media = new SortedSet<string>(StringComparer.Ordinal);
            var resolvers = new SortedSet<string>(StringComparer.Ordinal);
            var availableMedia = inventory?.MediaKeys == null ? null : new HashSet<string>(inventory.MediaKeys, StringComparer.Ordinal);

            foreach (var id in allIds)
            {
                authored.TryGetValue(id, out var variants);
                entities.TryGetValue(id, out var entity);
                var first = variants?.FirstOrDefault();
                var locales = variants?.Select(item => item.Entry.Locale ?? string.Empty).ToArray() ?? Array.Empty<string>();
                var missingLocales = inventory == null || first == null ? Array.Empty<string>() :
                    inventory.Locales.Except(locales, StringComparer.OrdinalIgnoreCase).ToArray();
                var orphaned = inventory != null && entity == null && first != null;
                coverage.Add(new KnowledgeEntryCoverage(id, entity?.Category ?? first.Entry.Category,
                    entity != null, entity?.Generated == true, locales, missingLocales, orphaned));

                if (first == null)
                {
                    diagnostics.Add(Warning("undocumented-entity", $"Entity '{entity.EntityId}' ({id}) has no authored document."));
                    continue;
                }

                if (orphaned)
                    diagnostics.Add(Warning("orphaned-document", $"'{id}' is absent from the supplied entity inventory.", first.Source));
                foreach (var locale in missingLocales)
                    diagnostics.Add(Warning("missing-translation", $"'{id}' has no authored '{locale}' variant.", first.Source));

                ValidateOwnership(first, entity, inventory != null, diagnostics);
                foreach (var variant in variants)
                {
                    foreach (var section in variant.Entry.Sections)
                    {
                        foreach (var key in KnowledgeMedia.GetResourceKeys(section).Distinct(StringComparer.Ordinal))
                        {
                            media.Add(key);
                            if (availableMedia != null && !availableMedia.Contains(key))
                            {
                                diagnostics.Add(Error("missing-media", $"Section '{section.Id}' refers to unlisted media '{key}'.",
                                    variant.Source));
                            }
                        }

                        if (section.Kind == "dynamic" && section.Resource != null)
                            resolvers.Add(section.Resource);
                        foreach (var reference in ReadReferences(section, variant.Source, diagnostics))
                            ValidateReference(reference, section, variant.Source, authored, entities, inventory != null, diagnostics);
                    }
                }
            }

            if (inventory != null)
            {
                foreach (var edge in inventory.Relationships)
                {
                    if (!IsEndpoint(edge.Source, authored, entities) || !IsEndpoint(edge.Target, authored, entities))
                        diagnostics.Add(Error("broken-relationship", $"Relationship '{edge}' has an unresolved endpoint."));
                }
            }

            return new KnowledgeAnalysis(package, diagnostics, coverage.AsReadOnly(),
                Array.AsReadOnly(media.ToArray()), Array.AsReadOnly(resolvers.ToArray()));
        }

        private static IEnumerable<KnowledgeReference> ReadReferences(KnowledgeSection section, string path,
            List<KnowledgeDiagnostic> diagnostics)
        {
            if (section.Reference is KnowledgeReference reference)
                return new[] { reference };

            try
            {
                switch (section.Kind)
                {
                    case "properties":
                        return KnowledgeSectionPayload.ParseProperties(section.Content).Where(value => value.Reference.HasValue)
                            .Select(value => value.Reference.Value);
                    case "table":
                        KnowledgeSectionPayload.ParseTable(section.Content);
                        break;
                    case "dynamic":
                        KnowledgeSectionPayload.ParseParameters(section.Content);
                        break;
                }
            }
            catch (KnowledgePayloadException error)
            {
                diagnostics.Add(Error("invalid-section",
                    $"Section '{section.Id}' payload line {error.Line.ToString(CultureInfo.InvariantCulture)}. {error.Message}",
                    path));
            }

            return Array.Empty<KnowledgeReference>();
        }

        private static void ValidateOwnership(KnowledgeContribution first, KnowledgeInventoryEntity entity,
            bool hasInventory, List<KnowledgeDiagnostic> diagnostics)
        {
            var entry = first.Entry;
            if (first.Kind != KnowledgeContributionKind.Supplement)
            {
                if (entity?.Generated == true)
                    diagnostics.Add(Error("duplicate-owner", $"'{entry.Id}' also has a generated owner. Declare compose: supplement.", first.Source));
                return;
            }

            if (entity?.Generated != true)
            {
                var message = $"Supplement '{entry.Id}' requires a generated owner.";
                diagnostics.Add(hasInventory ? Error("missing-owner", message, first.Source) :
                    Warning("runtime-owner", message, first.Source));
                return;
            }

            if (entry.Type != entity.Type || entry.Category != entity.Category ||
                entry.Visibility.ToString().ToLowerInvariant() != entity.Visibility)
            {
                diagnostics.Add(Error("incompatible-owner", $"Supplement '{entry.Id}' must match its owner's type, category and visibility.",
                    first.Source));
            }

            foreach (var anchor in entity.Anchors.Intersect(entry.Sections.Select(section => section.Id), StringComparer.Ordinal))
                diagnostics.Add(Error("duplicate-anchor", $"Supplement '{entry.Id}' repeats generated section '{anchor}'.", first.Source));
        }

        private static bool IsEndpoint(KnowledgeId id, Dictionary<KnowledgeId, KnowledgeContribution[]> authored,
            Dictionary<KnowledgeId, KnowledgeInventoryEntity> entities)
        {
            return (authored.TryGetValue(id, out var variants) && variants[0].Kind == KnowledgeContributionKind.Authored) ||
                (entities.TryGetValue(id, out var entity) && entity.Generated);
        }

        private static void ValidateReference(KnowledgeReference reference, KnowledgeSection section, string path,
            Dictionary<KnowledgeId, KnowledgeContribution[]> authored, Dictionary<KnowledgeId, KnowledgeInventoryEntity> entities,
            bool hasInventory, List<KnowledgeDiagnostic> diagnostics)
        {
            var id = reference.EntryId;
            authored.TryGetValue(id, out var variants);
            entities.TryGetValue(id, out var entity);
            var first = variants?.FirstOrDefault();
            var anchor = reference.SectionId;
            if ((anchor == null && IsEndpoint(id, authored, entities)) ||
                first?.Entry.Sections.Any(candidate => candidate.Id == anchor && !candidate.Reference.HasValue) == true ||
                (entity?.Generated == true && entity.Anchors.Contains(anchor, StringComparer.Ordinal)))
            {
                return;
            }

            var target = anchor == null ? id.Value : $"{id}#{anchor}";
            if (!hasInventory && (first == null || first.Kind == KnowledgeContributionKind.Supplement))
            {
                diagnostics.Add(Warning("runtime-target", $"Section '{section.Id}' needs runtime provider resolution for '{target}'.", path));
                return;
            }

            diagnostics.Add(Error("broken-reference", $"Section '{section.Id}' refers to an unresolved target '{target}'.", path));
        }

        internal static KnowledgeDiagnostic Error(string code, string message, string path = null, int? line = null) =>
            new KnowledgeDiagnostic(KnowledgeDiagnosticSeverity.Error, code, message, path, line);

        private static KnowledgeDiagnostic Warning(string code, string message, string path = null) =>
            new KnowledgeDiagnostic(KnowledgeDiagnosticSeverity.Warning, code, message, path);
    }
}
