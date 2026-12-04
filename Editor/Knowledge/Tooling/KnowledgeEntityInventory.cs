using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace MToolKit.Knowledge.Tooling
{
    /// <summary>An authoring-time snapshot of the game's Knowledge entities, edges, and media keys.</summary>
    public sealed class KnowledgeEntityInventory
    {
        private static readonly Regex Locale = new Regex(
            @"\A[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*\z", RegexOptions.CultureInvariant);
        private readonly InventoryWire wire;

        private KnowledgeEntityInventory(InventoryWire wire)
        {
            this.wire = wire;
            if (wire.Version != 1)
                throw new FormatException($"Unsupported knowledge inventory version '{wire.Version}'. Expected 1.");
            if (wire.Entities == null || wire.Entities.Any(entity => entity == null))
                throw new FormatException("Knowledge inventory entities must be an array of entity objects.");

            foreach (var entity in wire.Entities)
                entity.Validate();
            wire.Entities = wire.Entities.OrderBy(entity => entity.Id, StringComparer.Ordinal).ToArray();
            RejectDuplicates(wire.Entities.Select(entity => entity.Id), StringComparer.Ordinal, "knowledge ID");
            RejectDuplicates(wire.Entities.Select(entity => entity.EntityId), StringComparer.Ordinal, "entity ID");
            Entities = Array.AsReadOnly(wire.Entities);

            wire.Relationships ??= Array.Empty<RelationshipWire>();
            if (wire.Relationships.Any(edge => edge == null))
                throw new FormatException("Knowledge inventory relationships must be relationship objects.");
            var relationships = wire.Relationships.Select(edge => edge.ToRelationship()).ToArray();
            if (relationships.Length != relationships.Distinct().Count())
                throw new FormatException("Knowledge inventory relationships include a duplicate directed triple.");
            wire.Relationships = wire.Relationships.OrderBy(edge => edge.Source, StringComparer.Ordinal)
                .ThenBy(edge => edge.Type, StringComparer.Ordinal).ThenBy(edge => edge.Target, StringComparer.Ordinal).ToArray();
            Relationships = Array.AsReadOnly(wire.Relationships.Select(edge => edge.ToRelationship()).ToArray());

            if (wire.Media != null)
            {
                foreach (var key in wire.Media)
                {
                    if (key == null)
                        throw new FormatException("Media inventory keys must be logical resource strings.");
                    _ = new KnowledgeSection("asset", "media", resource: key);
                }

                RejectDuplicates(wire.Media, StringComparer.Ordinal, "media key");
                wire.Media = wire.Media.OrderBy(key => key, StringComparer.Ordinal).ToArray();
                MediaKeys = Array.AsReadOnly(wire.Media);
            }

            wire.Locales ??= Array.Empty<string>();
            if (wire.Locales.Any(locale => locale == null || !Locale.IsMatch(locale)))
                throw new FormatException("Inventory locales must have a BCP 47-shaped key such as en-US.");
            RejectDuplicates(wire.Locales, StringComparer.OrdinalIgnoreCase, "locale");
            wire.Locales = wire.Locales.OrderBy(locale => locale, StringComparer.Ordinal).ToArray();
            Locales = Array.AsReadOnly(wire.Locales);
        }

        public IReadOnlyList<KnowledgeInventoryEntity> Entities { get; }
        public IReadOnlyList<KnowledgeRelationship> Relationships { get; }
        /// <summary>Null means the game did not supply an authoritative media inventory.</summary>
        public IReadOnlyList<string> MediaKeys { get; }
        public IReadOnlyList<string> Locales { get; }

        public static KnowledgeEntityInventory Read(string json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            try
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
                var wire = Serializer().ReadObject(stream) as InventoryWire;
                if (wire == null)
                    throw new FormatException("Expected a Knowledge inventory object.");
                return new KnowledgeEntityInventory(wire);
            }
            catch (Exception error) when (error is SerializationException || error is ArgumentException)
            {
                throw new FormatException($"Invalid Knowledge inventory: {error.Message}", error);
            }
        }

        public string Write()
        {
            using var stream = new MemoryStream();
            Serializer().WriteObject(stream, wire);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static DataContractJsonSerializer Serializer() =>
            new DataContractJsonSerializer(typeof(InventoryWire));

        private static void RejectDuplicates(IEnumerable<string> keys, StringComparer comparer, string description)
        {
            var duplicate = keys.GroupBy(key => key, comparer).FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null)
                throw new FormatException($"Duplicate inventory {description} '{duplicate.Key}'.");
        }

        [DataContract]
        private sealed class InventoryWire
        {
            [DataMember(Name = "version", Order = 0, IsRequired = true)] public int Version { get; set; }
            [DataMember(Name = "entities", Order = 1, IsRequired = true)] public KnowledgeInventoryEntity[] Entities { get; set; }
            [DataMember(Name = "relationships", Order = 2)] public RelationshipWire[] Relationships { get; set; }
            [DataMember(Name = "media", Order = 3, EmitDefaultValue = false)] public string[] Media { get; set; }
            [DataMember(Name = "locales", Order = 4)] public string[] Locales { get; set; }
        }

        [DataContract]
        private sealed class RelationshipWire
        {
            [DataMember(Name = "source", Order = 0, IsRequired = true)] public string Source { get; set; }
            [DataMember(Name = "type", Order = 1, IsRequired = true)] public string Type { get; set; }
            [DataMember(Name = "target", Order = 2, IsRequired = true)] public string Target { get; set; }

            public KnowledgeRelationship ToRelationship() =>
                new KnowledgeRelationship(new KnowledgeId(Source), Type, new KnowledgeId(Target));
        }
    }

    [DataContract]
    public sealed class KnowledgeInventoryEntity
    {
        [DataMember(Name = "entityId", Order = 0, IsRequired = true)]
        public string EntityId { get; private set; }
        [DataMember(Name = "id", Order = 1, IsRequired = true)]
        public string Id { get; private set; }
        [DataMember(Name = "type", Order = 2, IsRequired = true)]
        public string Type { get; private set; }
        [DataMember(Name = "title", Order = 3, IsRequired = true)]
        public string Title { get; private set; }
        [DataMember(Name = "category", Order = 4, IsRequired = true)]
        public string Category { get; private set; }
        [DataMember(Name = "visibility", Order = 5)]
        public string Visibility { get; private set; }
        [DataMember(Name = "generated", Order = 6)]
        public bool Generated { get; private set; }
        [DataMember(Name = "anchors", Order = 7)]
        private string[] anchors;
        [DataMember(Name = "description", Order = 8, EmitDefaultValue = false)]
        public string Description { get; private set; }

        public IReadOnlyList<string> Anchors { get; private set; }
        public KnowledgeId KnowledgeId { get; private set; }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(EntityId) || EntityId.Any(char.IsControl))
                throw new FormatException("An inventory entity needs a single-line entity ID.");
            if (string.IsNullOrWhiteSpace(Title) || Title.Any(char.IsControl))
                throw new FormatException($"Inventory entity '{EntityId}' needs a single-line title.");

            Visibility ??= "public";
            if (!Enum.TryParse<KnowledgeVisibility>(Visibility, true, out var visibility) ||
                visibility.ToString().ToLowerInvariant() != Visibility)
            {
                throw new FormatException($"Unknown visibility '{Visibility}' for inventory entity '{EntityId}'.");
            }

            anchors ??= Array.Empty<string>();
            if (!Generated && anchors.Length > 0)
                throw new FormatException($"Only generated inventory entities can declare anchors ('{EntityId}').");
            Array.Sort(anchors, StringComparer.Ordinal);
            KnowledgeId = new KnowledgeId(Id);
            _ = new KnowledgeEntry(KnowledgeId, Type, Title, Category, visibility,
                sections: anchors.Select(anchor => new KnowledgeSection(anchor, "markdown")));
            Anchors = Array.AsReadOnly(anchors);
        }
    }
}
