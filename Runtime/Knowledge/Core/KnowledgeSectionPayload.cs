using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MToolKit.Knowledge
{
    public sealed class KnowledgePayloadException : FormatException
    {
        public KnowledgePayloadException(int line, string reason) : base($"Line {line}: {reason}")
        {
            Line = line;
        }

        public int Line { get; }
    }

    public readonly struct KnowledgePropertyValue
    {
        internal KnowledgePropertyValue(string label, string value, string unit, KnowledgeReference? reference)
        {
            Label = label;
            Value = value;
            Unit = unit;
            Reference = reference;
        }

        public string Label { get; }
        public string Value { get; }
        public string Unit { get; }
        public KnowledgeReference? Reference { get; }
    }

    public sealed class KnowledgeTable
    {
        internal KnowledgeTable(IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows)
        {
            Columns = columns;
            Rows = rows;
        }

        public IReadOnlyList<string> Columns { get; }
        public IReadOnlyList<IReadOnlyList<string>> Rows { get; }
    }

    /// <summary>Parses optional presentation conventions without changing the package wire format.</summary>
    public static class KnowledgeSectionPayload
    {
        public static IReadOnlyList<KnowledgePropertyValue> ParseProperties(string content)
        {
            var properties = new List<KnowledgePropertyValue>();
            foreach (var (text, line) in Lines(content))
            {
                var fields = text.Split('|').Select(part => part.Trim()).ToArray();
                if (fields.Length < 2 || fields.Length > 4 || fields[0].Length == 0 || fields[1].Length == 0)
                    throw new KnowledgePayloadException(line, "Expected label | value [| unit [| entry-id#section-id]].");

                string unit = fields.Length >= 3 && fields[2].Length > 0 ? fields[2] : null;
                KnowledgeReference? reference = fields.Length == 4 && fields[3].Length > 0
                    ? ParseReference(fields[3], line)
                    : (KnowledgeReference?)null;
                properties.Add(new KnowledgePropertyValue(fields[0], fields[1], unit, reference));
            }

            return properties.AsReadOnly();
        }

        public static KnowledgeTable ParseTable(string content)
        {
            var lines = Lines(content).GetEnumerator();
            using (lines)
            {
                if (!lines.MoveNext())
                    return new KnowledgeTable(Array.Empty<string>(), Array.Empty<IReadOnlyList<string>>());

                var headers = Cells(lines.Current.Text);
                if (headers.Length == 0 || headers.Any(string.IsNullOrWhiteSpace) || headers.Any(IsDivider))
                    throw new KnowledgePayloadException(lines.Current.Line, "Table headings must be nonempty.");

                var rows = new List<IReadOnlyList<string>>();
                bool first = true;
                while (lines.MoveNext())
                {
                    var fields = Cells(lines.Current.Text);
                    if (fields.Length != headers.Length)
                        throw new KnowledgePayloadException(lines.Current.Line, $"Expected {headers.Length} cells, found {fields.Length}.");

                    bool divider = fields.All(IsDivider);
                    if (!divider)
                        rows.Add(Array.AsReadOnly(fields));
                    else if (!first)
                        throw new KnowledgePayloadException(lines.Current.Line, "The column divider belongs directly after the headings.");

                    first = false;
                }

                return new KnowledgeTable(Array.AsReadOnly(headers), rows.AsReadOnly());
            }
        }

        public static IReadOnlyDictionary<string, string> ParseParameters(string content)
        {
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (text, line) in Lines(content))
            {
                int delimiter = text.IndexOf('=');
                if (delimiter < 1)
                    throw new KnowledgePayloadException(line, "Expected a declarative key=value pair.");

                string key = text.Substring(0, delimiter).Trim();
                string value = text.Substring(delimiter + 1).Trim();
                if (!KnowledgeSyntax.IsToken(key) || value.Length == 0)
                    throw new KnowledgePayloadException(line, "A parameter requires a lowercase key and a nonempty literal value.");
                if (!parameters.TryAdd(key, value))
                    throw new KnowledgePayloadException(line, $"Parameter '{key}' appears more than once.");
            }

            return new ReadOnlyDictionary<string, string>(parameters);
        }

        private static KnowledgeReference ParseReference(string value, int line)
        {
            var parts = value.Split('#');
            try
            {
                if (parts.Length > 2)
                    throw new ArgumentException();
                return new KnowledgeReference(new KnowledgeId(parts[0]), parts.Length == 2 ? parts[1] : null);
            }
            catch (ArgumentException)
            {
                throw new KnowledgePayloadException(line, "Expected a valid knowledge entry or section reference.");
            }
        }

        private static IEnumerable<(string Text, int Line)> Lines(string content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));

            using var reader = new System.IO.StringReader(content);
            int number = 0;
            string row;
            while ((row = reader.ReadLine()) != null)
            {
                number++;
                string text = row.Trim();
                if (text.Length > 0)
                    yield return (text, number);
            }
        }

        private static string[] Cells(string row)
        {
            if (row.StartsWith("|", StringComparison.Ordinal))
                row = row.Substring(1);
            if (row.EndsWith("|", StringComparison.Ordinal))
                row = row.Substring(0, row.Length - 1);
            return row.Split('|').Select(cell => cell.Trim()).ToArray();
        }

        private static bool IsDivider(string value)
        {
            var trimmed = value.Trim(':');
            return trimmed.Length >= 3 && trimmed.All(character => character == '-');
        }
    }
}
