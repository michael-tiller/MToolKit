using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MToolKit.Knowledge
{
    public sealed class KnowledgePackageException : FormatException
    {
        internal KnowledgePackageException(string message, Exception inner = null)
            : base(message, inner)
        {
        }
    }

    internal static class KnowledgePackageJson
    {
        private const string Version = "1";

        public static string Write(IEnumerable<KnowledgeContribution> contributions)
        {
            var document = Object("root",
                Value("version", "number", Version),
                Array("entries", contributions.Select(WriteContribution)));

            using (var output = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(output, Encoding.UTF8, false))
                    document.WriteTo(writer);

                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        public static KnowledgePackage Read(string json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            if (json.Length > 0 && json[0] == '\uFEFF')
                json = json.Substring(1);

            RequireSingleObject(json);
            try
            {
                // Map the JSON wire format explicitly so Unity does not need to preserve reflection-only DTO fields.
                // Keep the nesting bound while allowing long Markdown bodies and large entry arrays.
                var quotas = new XmlDictionaryReaderQuotas
                {
                    MaxDepth = 16,
                    MaxStringContentLength = int.MaxValue,
                    MaxArrayLength = int.MaxValue
                };
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), quotas))
                {
                    var root = ReadObject(XElement.Load(reader, LoadOptions.PreserveWhitespace), "package", "version", "entries");
                    var version = ReadValue(root, "version", "number", true);
                    if (version != Version)
                        throw new KnowledgePackageException($"Unsupported knowledge package version '{version}'. Expected '{Version}'.");

                    var entries = ReadArray(root, "entries").Select(ReadContribution).ToArray();
                    return new KnowledgePackage(entries);
                }
            }
            catch (Exception error) when (error is XmlException || error is SerializationException ||
                error is ArgumentException || error is InvalidOperationException || error is KnowledgeCatalogException)
            {
                throw new KnowledgePackageException($"Invalid knowledge package: {error.Message}", error);
            }
        }

        // The BCL reader can stop after the first JSON value. Enforce the single-object envelope here.
        private static void RequireSingleObject(string json)
        {
            var start = SkipWhitespace(json, 0);
            if (start == json.Length || json[start] != '{')
                throw new KnowledgePackageException("Expected a JSON object for the knowledge package.");

            var depth = 0;
            var quoted = false;
            for (var index = start; index < json.Length; index++)
            {
                var character = json[index];
                if (quoted)
                {
                    if (character < ' ')
                        throw new KnowledgePackageException("An unescaped control character appeared in a JSON string.");
                    if (character == '\\')
                        index++;
                    else if (character == '"')
                        quoted = false;
                    continue;
                }

                switch (character)
                {
                    case '"':
                        quoted = true;
                        break;
                    case '{':
                    case '[':
                        depth++;
                        break;
                    case ',':
                        var next = SkipWhitespace(json, index + 1);
                        if (next < json.Length && (json[next] == '}' || json[next] == ']'))
                            throw new KnowledgePackageException("A trailing comma appeared in the knowledge package.");
                        break;
                    case ']':
                    case '}':
                        depth--;
                        if (depth == 0)
                        {
                            if (SkipWhitespace(json, index + 1) != json.Length)
                                throw new KnowledgePackageException("Unexpected data following the knowledge package.");

                            return;
                        }
                        break;
                }
            }

            throw new KnowledgePackageException("The knowledge package JSON object is incomplete.");
        }

        private static int SkipWhitespace(string json, int index)
        {
            while (index < json.Length && (json[index] == ' ' || json[index] == '\t' ||
                json[index] == '\n' || json[index] == '\r'))
                index++;

            return index;
        }

        private static XElement WriteContribution(KnowledgeContribution contribution)
        {
            var entry = contribution.Entry;
            return Object("item",
                Text("id", entry.Id.Value),
                Text("kind", contribution.Kind == KnowledgeContributionKind.Supplement ? "supplement" : "authored"),
                Text("source", contribution.Source),
                Text("type", entry.Type),
                Text("title", entry.Title),
                Text("summary", entry.Summary),
                Text("category", entry.Category),
                Text("visibility", entry.Visibility.ToString().ToLowerInvariant()),
                Text("locale", entry.Locale),
                Array("tags", entry.Tags.Select(tag => Text("item", tag))),
                Array("sections", entry.Sections.Select(WriteSection)));
        }

        private static XElement WriteSection(KnowledgeSection section)
        {
            return Object("item",
                Text("id", section.Id),
                Text("kind", section.Kind),
                Text("content", section.Content),
                Text("resource", section.Resource),
                Text("target", section.Reference?.EntryId.Value),
                Text("anchor", section.Reference?.SectionId),
                section.RequiresDiscovery ? Value("requiresDiscovery", "boolean", "true") : null);
        }

        private static KnowledgeContribution ReadContribution(XElement node)
        {
            var data = ReadObject(node, "entry",
                "id", "kind", "source", "type", "title", "summary", "category", "visibility", "locale", "tags", "sections");
            var source = KnowledgePackage.NormalizeSourcePath(RequiredString(data, "source"));
            var id = RequiredString(data, "id");

            try
            {
                var kind = RequiredString(data, "kind") switch
                {
                    "authored" => KnowledgeContributionKind.Authored,
                    "supplement" => KnowledgeContributionKind.Supplement,
                    var invalid => throw new KnowledgePackageException($"Unsupported contribution kind '{invalid}'.")
                };
                var visibility = RequiredString(data, "visibility") switch
                {
                    "public" => KnowledgeVisibility.Public,
                    "hidden" => KnowledgeVisibility.Hidden,
                    "placeholder" => KnowledgeVisibility.Placeholder,
                    var invalid => throw new KnowledgePackageException($"Unsupported visibility '{invalid}'.")
                };
                var entry = new KnowledgeEntry(new KnowledgeId(id), RequiredString(data, "type"),
                    RequiredString(data, "title"), RequiredString(data, "category"), visibility,
                    ReadArray(data, "tags").Select(tag => RequireType(tag, "string", "tag").Value),
                    ReadArray(data, "sections").Select(ReadSection), OptionalString(data, "locale"),
                    OptionalString(data, "summary"));
                return new KnowledgeContribution(entry, kind, source);
            }
            catch (Exception error) when (error is ArgumentException || error is KnowledgePackageException)
            {
                throw new KnowledgePackageException($"Knowledge package entry '{id}' from '{source}': {error.Message}", error);
            }
        }

        private static KnowledgeSection ReadSection(XElement node)
        {
            var data = ReadObject(node, "section", "id", "kind", "content", "resource", "target", "anchor", "requiresDiscovery");
            var target = OptionalString(data, "target");
            var anchor = OptionalString(data, "anchor");
            if (target == null && anchor != null)
                throw new KnowledgePackageException("Reference anchor has no entry target.");

            KnowledgeReference? reference = target == null
                ? (KnowledgeReference?)null
                : new KnowledgeReference(new KnowledgeId(target), anchor);
            var reveal = ReadValue(data, "requiresDiscovery", "boolean", false);
            return new KnowledgeSection(RequiredString(data, "id"), RequiredString(data, "kind"),
                RequiredString(data, "content"), OptionalString(data, "resource"), reference, reveal == "true");
        }

        private static Dictionary<string, XElement> ReadObject(XElement node, string label, params string[] fields)
        {
            if (node.Attribute("__type") != null)
                throw new KnowledgePackageException($"Unknown {label} property '__type'.");

            var data = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var child in RequireType(node, "object", label).Elements())
            {
                var key = child.Name.LocalName;
                if (!fields.Contains(key, StringComparer.Ordinal))
                    throw new KnowledgePackageException($"Unknown {label} property '{key}'.");
                if (!data.TryAdd(key, child))
                    throw new KnowledgePackageException($"Duplicate {label} property '{key}'.");
            }

            return data;
        }

        private static IEnumerable<XElement> ReadArray(Dictionary<string, XElement> data, string key)
        {
            if (!data.TryGetValue(key, out var value))
                throw new KnowledgePackageException($"Missing required array '{key}'.");

            return RequireType(value, "array", key).Elements();
        }

        private static string RequiredString(Dictionary<string, XElement> data, string key) =>
            ReadValue(data, key, "string", true);

        private static string OptionalString(Dictionary<string, XElement> data, string key) =>
            ReadValue(data, key, "string", false);

        private static string ReadValue(Dictionary<string, XElement> data, string key, string type, bool required)
        {
            if (data.TryGetValue(key, out var value))
                return RequireType(value, type, key).Value;
            if (required)
                throw new KnowledgePackageException($"Missing required property '{key}'.");

            return null;
        }

        private static XElement RequireType(XElement node, string type, string label)
        {
            if ((string)node.Attribute("type") != type)
                throw new KnowledgePackageException($"Expected {label} to be a JSON {type}.");

            return node;
        }

        private static XElement Object(string name, params XElement[] properties) =>
            new XElement(name, new XAttribute("type", "object"), properties);

        private static XElement Array(string name, IEnumerable<XElement> items) =>
            new XElement(name, new XAttribute("type", "array"), items);

        private static XElement Text(string name, string value) =>
            value == null ? null : Value(name, "string", value);

        private static XElement Value(string name, string type, string value) =>
            new XElement(name, new XAttribute("type", type), value);
    }
}
