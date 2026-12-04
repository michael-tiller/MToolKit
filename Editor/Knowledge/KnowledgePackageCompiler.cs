using System;
using System.IO;
using MToolKit.Knowledge.Tooling;
using UnityEditor;
using UnityEngine;

namespace MToolKit.Knowledge.Editor
{
    public static class KnowledgePackageCompiler
    {
        /// <summary>Validates a Markdown source tree and writes one portable UTF-8 package.</summary>
        public static void CompileDirectory(string sourceDirectory, string outputPath) =>
            KnowledgeFiles.CompileDirectory(sourceDirectory, outputPath);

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
                var analysis = KnowledgeFiles.ValidateSource(source);
                foreach (var item in analysis.Diagnostics)
                {
                    if (item.Severity == KnowledgeDiagnosticSeverity.Error)
                        Debug.LogError(item.ToString());
                    else
                        Debug.LogWarning(item.ToString());
                }
                if (!analysis.IsValid)
                    return;

                KnowledgeFiles.WritePackage(analysis.Package, asset);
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
