using System;
using System.Collections.Generic;
using System.IO;

namespace MToolKit.Knowledge.Tests
{
    internal sealed class ExampleKnowledgeProvider : IKnowledgeProvider
    {
        public string Name => "example.world";
        public static readonly KnowledgeId Iron = new KnowledgeId("materials.iron");
        public static readonly KnowledgeId Shears = new KnowledgeId("equipment.shears");

        public IEnumerable<KnowledgeContribution> GetEntries()
        {
            yield return new KnowledgeContribution(
                new KnowledgeEntry(Iron, "encyclopedia", "Iron", "materials/metals",
                    tags: new[] { "metal" },
                    sections: new[]
                    {
                        new KnowledgeSection("properties", "dynamic", resource: "example.material-properties")
                    }),
                KnowledgeContributionKind.Generated);
            yield return new KnowledgeContribution(
                new KnowledgeEntry(Shears, "encyclopedia", "Shears", "equipment/tools",
                    tags: new[] { "tool" }),
                KnowledgeContributionKind.Generated);
        }

        public IEnumerable<KnowledgeRelationship> GetRelationships()
        {
            yield return new KnowledgeRelationship(Iron, "manufactures", Shears);
        }
    }

    internal sealed class ExampleDocumentProvider : IKnowledgeProvider
    {
        public string Name => "example.documents";

        public IEnumerable<KnowledgeContribution> GetEntries()
        {
            yield return Open("observatory.md");
            yield return Open("research-note.md");
            yield return Open("using-shears.md");
            yield return Open("iron.md");
        }

        public IEnumerable<KnowledgeRelationship> GetRelationships()
        {
            return Array.Empty<KnowledgeRelationship>();
        }

        private static KnowledgeContribution Open(string fileName)
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(KnowledgeRegistry).Assembly);
            var directory = Path.Combine(package.resolvedPath, "Documentation~", "Knowledge", "Examples");
#else
            var directory = Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "Examples");
#endif
            var path = Path.Combine(directory, fileName);
            return KnowledgeDocumentParser.Parse(path, File.ReadAllText(path));
        }
    }
}
