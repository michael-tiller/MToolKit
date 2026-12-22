using System;
using System.IO;
using System.Linq;
using System.Text;
using MToolKit.Knowledge.Tooling;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tooling.Tests
{
    public sealed class KnowledgeToolingTests
    {
        private string directory;

        [SetUp]
        public void CreateFixtureDirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "MToolKitKnowledgeTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TearDown]
        public void RemoveFixtureDirectory()
        {
            Directory.Delete(directory, true);
        }

        [Test]
        public void WritesDeterministicBytesAndDetectsStaleOutput()
        {
            var source = Path.Combine(directory, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "b.MD"), Document("lore.b", "Second"));
            File.WriteAllText(Path.Combine(source, "a.md"), Document("lore.a", "First"));
            var output = Path.Combine(directory, "output.json");

            KnowledgeFiles.CompileDirectory(source, output);
            var expected = File.ReadAllBytes(output);
            var payload = KnowledgeFiles.CompileDirectory(source);
            Assert.That(KnowledgeFiles.IsCurrent(payload, output), Is.True);
            Assert.That(payload.GetContributions().Select(item => item.Entry.Id.Value),
                Is.EqualTo(new[] { "lore.a", "lore.b" }));

            File.AppendAllText(output, "\n");
            Assert.That(KnowledgeFiles.IsCurrent(payload, output), Is.False);
            KnowledgeFiles.CompileDirectory(source, output);
            Assert.That(File.ReadAllBytes(output), Is.EqualTo(expected));
            Assert.That(KnowledgeFiles.ReadPackage(output).Write(), Is.EqualTo(Encoding.UTF8.GetString(expected)));
        }

        [Test]
        public void RejectsBadDocumentsBeforeReplacingLastGoodPackage()
        {
            var source = Path.Combine(directory, "source");
            Directory.CreateDirectory(source);
            var path = Path.Combine(source, "broken.md");
            File.WriteAllText(path, "---\nschema: 22\n---");
            File.WriteAllText(Path.Combine(source, "broken2.md"), "missing front matter");
            var output = Path.Combine(directory, "book.json");
            File.WriteAllText(output, "preserve");

            var result = KnowledgeFiles.ValidateSource(source);
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Diagnostics.Select(item => (item.Path, item.Line)),
                Is.EqualTo(new[] { ("broken.md", (int?)2), ("broken2.md", (int?)1) }));
            Assert.Throws<KnowledgeDocumentException>(() => KnowledgeFiles.CompileDirectory(source, output));
            Assert.That(File.ReadAllText(output), Is.EqualTo("preserve"));
        }

        [Test]
        public void DistinguishesGeneratedTargetsFromInvalidTargetsAndValidatesPayloads()
        {
            var source = Path.Combine(directory, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "document.md"), Document("lore.document", "A journal",
                ":::knowledge descriptor properties\nSee | Material | | materials.ore#properties\n" +
                ":::knowledge equipment reference equipment.unknown\n" +
                ":::knowledge drawing media museum/missing\n" +
                ":::knowledge live dynamic workshop.stats\nmode\n" +
                ":::knowledge prose markdown\n![Image](museum/picture)\n\n~~~text\n![Code](museum/ignore)\n~~~"));

            var package = KnowledgeFiles.CompileDirectory(source);
            var incomplete = KnowledgeAuthoring.Inspect(package);
            Assert.That(incomplete.Diagnostics.Single(item => item.Code == "runtime-target" &&
                item.Message.Contains("equipment.unknown")).Severity,
                Is.EqualTo(KnowledgeDiagnosticSeverity.Warning));
            var complete = KnowledgeAuthoring.Inspect(package, Inventory);
            Assert.That(complete.Diagnostics.Any(item => item.Code == "broken-reference" && item.Message.Contains("equipment.unknown")), Is.True);
            Assert.That(complete.Diagnostics.Any(item => item.Code == "broken-reference" && item.Message.Contains("materials.ore")), Is.False);
            Assert.That(complete.Diagnostics.Single(item => item.Code == "invalid-section").Message, Does.Contain("live"));
            Assert.That(complete.Diagnostics.Single(item => item.Code == "missing-media").Message, Does.Contain("museum/missing"));
            Assert.That(complete.MediaKeys, Is.EqualTo(new[] { "museum/missing", "museum/picture" }));
            Assert.That(complete.ResolverKeys, Is.EqualTo(new[] { "workshop.stats" }));
        }

        [Test]
        public void ReportsCoverageByCategoryAndDetectsUnresolvedEdges()
        {
            var source = Path.Combine(directory, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "orphan.md"), Document("lore.orphan", "Orphan"));
            var analysis = KnowledgeFiles.ValidateSource(source, Inventory);

            var lore = analysis.Categories.Single(item => item.Category == "lore");
            var materials = analysis.Categories.Single(item => item.Category == "materials");
            Assert.That((lore.Entities, lore.Authored, lore.GeneratedOnly, lore.Orphaned), Is.EqualTo((1, 0, 0, 1)));
            Assert.That((materials.Entities, materials.Authored, materials.GeneratedOnly, materials.Orphaned), Is.EqualTo((1, 0, 1, 0)));
            Assert.That(analysis.Diagnostics.Select(item => item.Code), Does.Contain("broken-relationship"));
            Assert.That(analysis.Diagnostics.Select(item => item.Code), Does.Contain("undocumented-entity"));
        }

        [Test]
        public void ScaffoldPreservesDescriptionsAndNeverTruncatesAnExistingFile()
        {
            var plan = KnowledgeFiles.PlanScaffold(directory, Inventory);
            Assert.That(plan.Select(item => item.EntryId.Value), Is.EqualTo(new[] { "lore.notes", "materials.ore" }));
            Assert.That(Directory.EnumerateFiles(directory), Is.Empty);
            var existing = Path.Combine(directory, "entry.lore.notes.md");
            File.WriteAllText(existing, Document("lore.notes", "Already authored"));
            Assert.That(KnowledgeFiles.WriteScaffold(plan).Select(Path.GetFileName),
                Is.EqualTo(new[] { "entry.materials.ore.md" }));
            Assert.That(File.ReadAllText(existing), Does.Contain("Already authored"));
            var generated = File.ReadAllText(Path.Combine(directory, "entry.materials.ore.md"));
            Assert.That(generated, Does.Contain("compose: supplement").And.Contain("Ore was traded nearby."));
            Assert.That(KnowledgeFiles.PlanScaffold(directory, Inventory), Is.Empty);
        }

#if UNITY_EDITOR
        [Test]
        public void UnityEditorCompilerWritesTheSameBytesAsThePortableCompiler()
        {
            var source = Path.Combine(directory, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "note.md"), Document("lore.notes", "Journal"));
            var editor = Path.Combine(directory, "editor.json");
            var standalone = Path.Combine(directory, "standalone.json");
            MToolKit.Knowledge.Editor.KnowledgePackageCompiler.CompileDirectory(source, editor);
            KnowledgeFiles.CompileDirectory(source, standalone);
            Assert.That(File.ReadAllBytes(editor), Is.EqualTo(File.ReadAllBytes(standalone)));
        }
#endif

        private static string Document(string id, string title, string body = "Some Markdown.") =>
            $"---\nschema: 1\nid: {id}\ntype: document\ntitle: {title}\ncategory: lore\nvisibility: public\n---\n\n{body}\n";

        private static KnowledgeEntityInventory Inventory => KnowledgeEntityInventory.Read(@"{
  ""version"": 1,
  ""entities"": [
    { ""entityId"": ""ore-01"", ""id"": ""materials.ore"", ""type"": ""encyclopedia"",
      ""title"": ""Ore"", ""category"": ""materials"", ""generated"": true,
      ""anchors"": [""properties""], ""description"": ""Ore was traded nearby."" },
    { ""entityId"": ""notes-01"", ""id"": ""lore.notes"", ""type"": ""document"", ""title"": ""Notes"", ""category"": ""lore"" }
  ],
  ""relationships"": [{ ""source"": ""materials.ore"", ""type"": ""used-by"", ""target"": ""equipment.missing"" }],
  ""media"": [""museum/picture""],
  ""locales"": [""fr""]
}");
    }
}
