using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MToolKit.Knowledge.Tooling
{
    public sealed class KnowledgeScaffold
    {
        internal KnowledgeScaffold(KnowledgeId entryId, string path, string markdown)
        {
            EntryId = entryId;
            Path = path;
            Markdown = markdown;
        }

        public KnowledgeId EntryId { get; }
        public string Path { get; }
        public string Markdown { get; }
    }

    /// <summary>Shared filesystem operations for the standalone CLI and the Unity Editor compiler.</summary>
    public static class KnowledgeFiles
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static KnowledgePackage CompileDirectory(string sourceDirectory) =>
            KnowledgePackage.Compile(ReadDocuments(sourceDirectory, false));

        public static void CompileDirectory(string sourceDirectory, string outputPath) =>
            WritePackage(CompileDirectory(sourceDirectory), outputPath);

        public static KnowledgePackage ReadPackage(string path) => KnowledgePackage.Read(ReadText(path));

        public static KnowledgeEntityInventory ReadInventory(string path) =>
            KnowledgeEntityInventory.Read(ReadText(path));

        public static KnowledgeAnalysis ValidateSource(string directory, KnowledgeEntityInventory inventory = null)
        {
            try
            {
                var documents = ReadDocuments(directory, false);
                KnowledgePackage package;
                try
                {
                    package = KnowledgePackage.Compile(documents);
                }
                catch (KnowledgeDocumentException)
                {
                    var diagnostics = new List<KnowledgeDiagnostic>();
                    foreach (var source in documents)
                    {
                        try
                        {
                            KnowledgeDocumentParser.Parse(source.Key, source.Value);
                        }
                        catch (KnowledgeDocumentException error)
                        {
                            var prefix = $"{error.Path}({error.Line}): ";
                            var message = error.Message.StartsWith(prefix, StringComparison.Ordinal)
                                ? error.Message.Substring(prefix.Length)
                                : error.Message;
                            diagnostics.Add(KnowledgeAuthoring.Error("invalid-source", message, error.Path, error.Line));
                        }
                    }

                    return new KnowledgeAnalysis(null, diagnostics);
                }

                return KnowledgeAuthoring.Inspect(package, inventory);
            }
            catch (Exception error) when (error is KnowledgeCatalogException || error is InvalidDataException)
            {
                return new KnowledgeAnalysis(null, new[] { KnowledgeAuthoring.Error("invalid-source", error.Message) });
            }
        }

        public static KnowledgeAnalysis ValidatePackage(string path, KnowledgeEntityInventory inventory = null)
        {
            try
            {
                return KnowledgeAuthoring.Inspect(ReadPackage(path), inventory);
            }
            catch (Exception error) when (error is KnowledgePackageException || error is InvalidDataException)
            {
                return new KnowledgeAnalysis(null, new[] { KnowledgeAuthoring.Error("invalid-package", error.Message, path) });
            }
        }

        public static bool IsCurrent(KnowledgePackage package, string path)
        {
            if (package == null)
                throw new ArgumentNullException(nameof(package));
            return IsCurrent(Utf8.GetBytes(package.Write()), path);
        }

        public static void WritePackage(KnowledgePackage package, string path)
        {
            if (package == null)
                throw new ArgumentNullException(nameof(package));
            var destination = Path.GetFullPath(path);
            if (string.Equals(Path.GetExtension(destination), ".md", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Compiled output must not overwrite Markdown sources.", nameof(path));

            var bytes = Utf8.GetBytes(package.Write());
            if (IsCurrent(bytes, destination))
                return;

            var temporary = Path.Combine(Path.GetDirectoryName(destination), $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    file.Write(bytes, 0, bytes.Length);
                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public static IReadOnlyList<KnowledgeScaffold> PlanScaffold(string sourceDirectory, KnowledgeEntityInventory inventory)
        {
            if (inventory == null)
                throw new ArgumentNullException(nameof(inventory));

            var root = Path.GetFullPath(sourceDirectory);
            var authoredIds = new HashSet<KnowledgeId>();
            if (Directory.Exists(root))
            {
                var current = KnowledgePackage.Compile(ReadDocuments(root, true));
                authoredIds.UnionWith(current.GetContributions().Select(item => item.Entry.Id));
            }

            var planned = new List<KnowledgeScaffold>();
            foreach (var entity in inventory.Entities)
            {
                var path = Path.Combine(root, $"entry.{entity.Id}.md");
                if (!authoredIds.Contains(entity.KnowledgeId) && !File.Exists(path) && !Directory.Exists(path))
                    planned.Add(new KnowledgeScaffold(entity.KnowledgeId, path, WriteMarkdown(entity)));
            }

            return planned.AsReadOnly();
        }

        public static IReadOnlyList<string> WriteScaffold(IEnumerable<KnowledgeScaffold> plan)
        {
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));

            var written = new List<string>();
            foreach (var document in plan)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(document.Path));
                var temporary = Path.Combine(Path.GetDirectoryName(document.Path), $".{Guid.NewGuid():N}.tmp");
                try
                {
                    using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    {
                        var bytes = Utf8.GetBytes(document.Markdown);
                        file.Write(bytes, 0, bytes.Length);
                    }
                    try
                    {
                        File.Move(temporary, document.Path);
                        written.Add(document.Path);
                    }
                    catch (IOException) when (File.Exists(document.Path) || Directory.Exists(document.Path))
                    {
                        // Existing content wins even when it appeared after the plan was made.
                    }
                }
                finally
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
            }

            return written.AsReadOnly();
        }

        private static bool IsCurrent(byte[] expected, string path) =>
            File.Exists(path) && new FileInfo(path).Length == expected.Length &&
            File.ReadAllBytes(path).SequenceEqual(expected);

        private static KeyValuePair<string, string>[] ReadDocuments(string sourceDirectory, bool allowEmpty)
        {
            var root = Path.GetFullPath(sourceDirectory);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive,
                IgnoreInaccessible = false
            };
            var paths = Directory.EnumerateFiles(root, "*.md", options)
                .Select(path => (Full: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
                .OrderBy(file => file.Relative, StringComparer.Ordinal).ToArray();
            if (paths.Length == 0 && !allowEmpty)
                throw new InvalidDataException($"No Knowledge Markdown documents found under '{root}'.");

            return paths.Select(file => new KeyValuePair<string, string>(file.Relative,
                ReadText(file.Full, file.Relative))).ToArray();
        }

        private static string ReadText(string path, string diagnosticPath = null)
        {
            try
            {
                return Utf8.GetString(File.ReadAllBytes(path));
            }
            catch (DecoderFallbackException error)
            {
                throw new InvalidDataException($"'{diagnosticPath ?? path}' is not valid UTF-8.", error);
            }
        }

        private static string WriteMarkdown(KnowledgeInventoryEntity entity)
        {
            var markdown = new StringBuilder().Append("---\nschema: 1\n")
                .Append("id: ").Append(entity.Id).Append('\n')
                .Append("type: ").Append(entity.Type).Append('\n')
                .Append("title: ").Append(entity.Title.Trim()).Append('\n')
                .Append("category: ").Append(entity.Category).Append('\n')
                .Append("visibility: ").Append(entity.Visibility).Append('\n');
            if (entity.Generated)
                markdown.Append("compose: supplement\n");
            markdown.Append("---\n\n");
            if (!string.IsNullOrEmpty(entity.Description))
            {
                foreach (var line in entity.Description.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    if (line.StartsWith(":::knowledge ", StringComparison.Ordinal) ||
                        line.StartsWith(":::knowledge-locked ", StringComparison.Ordinal) ||
                        line.StartsWith(":::knowledge\t", StringComparison.Ordinal) ||
                        line.StartsWith(":::knowledge-locked\t", StringComparison.Ordinal))
                    {
                        markdown.Append('\\');
                    }
                    markdown.Append(line).Append('\n');
                }
            }
            return markdown.ToString();
        }
    }
}
