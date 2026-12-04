using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace MToolKit.Knowledge.Editor
{
    public static class KnowledgePackageCompiler
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>Validates a Markdown source tree and writes one portable UTF-8 package.</summary>
        public static void CompileDirectory(string sourceDirectory, string outputPath)
        {
            var root = Path.GetFullPath(sourceDirectory);
            var paths = Directory.EnumerateFiles(root, "*.md", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive
            }).OrderBy(path => path, StringComparer.Ordinal).ToArray();

            if (paths.Length == 0)
                throw new InvalidDataException($"No Knowledge Markdown documents found under '{root}'.");

            var documents = paths.Select(path =>
                new KeyValuePair<string, string>(Path.GetRelativePath(root, path), File.ReadAllText(path, Utf8)));
            var json = KnowledgePackage.Compile(documents).Write();
            var destination = Path.GetFullPath(outputPath);
            if (File.Exists(destination) && string.Equals(File.ReadAllText(destination, Utf8), json, StringComparison.Ordinal))
                return;

            var temporary = Path.Combine(Path.GetDirectoryName(destination), $".{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(temporary, json, Utf8);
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

        [MenuItem("Tools/MToolKit/Knowledge/Compile Markdown Catalog")]
        private static void CompileCatalog()
        {
            var source = EditorUtility.OpenFolderPanel("Knowledge Markdown source folder", Application.dataPath, "");
            if (string.IsNullOrEmpty(source))
                return;

            var asset = EditorUtility.SaveFilePanelInProject("Save Knowledge package",
                "knowledge.catalog", "json", "Choose a destination for the compiled catalog.");
            if (string.IsNullOrEmpty(asset))
                return;

            try
            {
                CompileDirectory(source, asset);
                AssetDatabase.ImportAsset(asset);
            }
            catch (Exception error) when (error is IOException || error is FormatException ||
                error is ArgumentException || error is UnauthorizedAccessException || error is KnowledgeCatalogException)
            {
                Debug.LogError(error.Message);
            }
        }
    }
}
