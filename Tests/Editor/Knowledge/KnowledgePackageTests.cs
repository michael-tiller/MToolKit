using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgePackageTests
    {
        [Test]
        public void CompilesDeterministicallyAndRoundTripsPortableData()
        {
            var documents = new[]
            {
                Source("lore/en.md", "en", "Field notes", body: "Trade extended over the winter."),
                Source("lore/fr.md", "fr", "Carnet d’hiver", body: "Le commerce a continué."),
                Source("ore.md", null, "Beginnings", id: "materials.ore", category: "materials",
                    type: "encyclopedia", extra: "compose: supplement\n", body: "Ore proved useful.")
            };

            var bytes = KnowledgePackage.Compile(documents).Write();
            Assert.That(KnowledgePackage.Compile(documents.Reverse()).Write(), Is.EqualTo(bytes));
            Assert.That(bytes, Does.StartWith("{\"version\":1,\"entries\":"));
            var decoded = KnowledgePackage.Read(bytes);
            Assert.That(decoded.Write(), Is.EqualTo(bytes));
            var selected = decoded.Select("fr", "en").GetEntries().ToArray();

            Assert.That(selected.Select(entry => entry.Entry.Id.Value),
                Is.EqualTo(new[] { "lore.notes", "materials.ore" }));
            Assert.That(selected[0].Entry.Sections.Single().Content, Is.EqualTo("Le commerce a continué."));
            Assert.That(selected[1].Kind, Is.EqualTo(KnowledgeContributionKind.Supplement));
            Assert.That(selected[1].Source, Is.EqualTo("ore.md"));
        }

        [Test]
        public void SelectsExactParentConfiguredFallbackThenNeutral()
        {
            var package = KnowledgePackage.Compile(new[]
            {
                Source("fr-ca.md", "fr-CA", "Exact"),
                Source("fr.md", "fr", "Parent"),
                Source("en.md", "en", "Configured"),
                Source("neutral.md", null, "Neutral")
            });

            Assert.That(Title(package, "FR-ca", "en"), Is.EqualTo("Exact"));
            Assert.That(Title(package, "fr-FR", "en"), Is.EqualTo("Parent"));
            Assert.That(Title(package, "de", "en"), Is.EqualTo("Configured"));
            Assert.That(Title(package, "de", "es"), Is.EqualTo("Neutral"));
            Assert.That(Title(package, null, "en"), Is.EqualTo("Configured"));
        }

        [Test]
        public void DoesNotChooseAnArbitraryUnavailableTranslation()
        {
            var package = KnowledgePackage.Compile(new[] { Source("fr.md", "fr", "Carnet") });
            var error = Assert.Throws<KnowledgeCatalogException>(() => package.Select("de", "en"));
            Assert.That(error.Message, Does.Contain("lore.notes"));
        }

        [Test]
        public void RejectsDuplicateLocaleVariantsAndReportsBothSources()
        {
            var error = Assert.Throws<KnowledgeCatalogException>(() => KnowledgePackage.Compile(new[]
            {
                Source("first.md", "en-US", "First"),
                Source("second.md", "EN-us", "Second")
            }));

            Assert.That(error.Message, Does.Contain("first.md").And.Contain("second.md"));
        }

        [Test]
        public void RejectsLocalizedVisibilityOrSectionChangesAndAllowsLocalizedMedia()
        {
            Assert.Throws<KnowledgeCatalogException>(() => KnowledgePackage.Compile(new[]
            {
                Source("en.md", "en", "First"),
                Source("fr.md", "fr", "Second", visibility: "hidden")
            }));
            Assert.Throws<KnowledgeCatalogException>(() => KnowledgePackage.Compile(new[]
            {
                Source("en.md", "en", "First", body: ":::knowledge drawing media images/en.png"),
                Source("fr.md", "fr", "Second", body: ":::knowledge illustration media images/fr.png")
            }));

            var package = KnowledgePackage.Compile(new[]
            {
                Source("en.md", "en", "First", body: ":::knowledge drawing media images/en.png"),
                Source("fr.md", "fr", "Second", body: ":::knowledge drawing media images/fr.png")
            });

            Assert.That(package.Select("fr", "en").GetEntries().Single().Entry.Sections.Single().Resource,
                Is.EqualTo("images/fr.png"));
        }

        [Test]
        public void AuthoredReferencesCanResolveAgainstGeneratedEntries()
        {
            var package = KnowledgePackage.Compile(new[]
            {
                Source("notes.md", null, "Notes", body: ":::knowledge ore reference materials.ore#properties")
            });

            var material = new KnowledgeEntry(new KnowledgeId("materials.ore"), "encyclopedia", "Ore",
                "materials", sections: new[] { new KnowledgeSection("properties", "markdown", "Heavy") });
            var provider = new TestProvider("workshop", new[]
            {
                new KnowledgeContribution(material, KnowledgeContributionKind.Generated)
            });

            var catalog = KnowledgeRegistry.Build(new[] { package.Select("en", null), provider });
            var entry = catalog.Find(new KnowledgeId("lore.notes")).Entry;
            Assert.That(entry.Sections.Single().Reference.Value.EntryId, Is.EqualTo(material.Id));
            Assert.That(entry.Sections.Single().Reference.Value.SectionId, Is.EqualTo("properties"));
        }

        [Test]
        public void RetainsLongMarkdownSummariesAndProgressiveSectionFlags()
        {
            var longText = new string('a', 16_000) + "\n\nShown after study.";
            var source = Source("notes.md", "en", "Notes", extra: "summary: A brief overview.\n",
                body: "Opening.\n\n:::knowledge-locked methods markdown\n" + longText);
            var package = KnowledgePackage.Compile(new[] { source });
            var entry = KnowledgePackage.Read(package.Write()).Select("en", null).GetEntries().Single().Entry;

            Assert.That(entry.Summary, Is.EqualTo("A brief overview."));
            Assert.That(entry.Sections.Last().RequiresDiscovery, Is.True);
            Assert.That(entry.Sections.Last().Content, Is.EqualTo(longText));
        }

        [Test]
        public void PreservesSourcePathAndPhysicalLineForAuthoringErrors()
        {
            var invalid = new KeyValuePair<string, string>("lore/notes.md", "---\nschema: 22\n---");
            var error = Assert.Throws<KnowledgeDocumentException>(() => KnowledgePackage.Compile(new[] { invalid }));
            Assert.That(error.Path, Is.EqualTo("lore/notes.md"));
            Assert.That(error.Line, Is.EqualTo(2));
        }

        [TestCase("")]
        [TestCase("[1,2]")]
        [TestCase("{\"version\":2,\"entries\":[]}")]
        [TestCase("{\"version\":1}")]
        [TestCase("{\"version\":1,\"entries\":{}}")]
        [TestCase("{\"version\":1,\"entries\":[null]}")]
        [TestCase("{\"version\":1,\"entries\":[{}]}")]
        [TestCase("{\"version\":1,\"entries\":[],\"version\":1}")]
        [TestCase("{\"version\":1,\"entries\":[]} {}")]
        [TestCase("{\"version\":1,\"entries\":[],}")]
        [TestCase("{\"__type\":\"third-party\",\"version\":1,\"entries\":[]}")]
        public void RejectsMalformedAndUnsupportedCompiledPackages(string contents)
        {
            Assert.Throws<KnowledgePackageException>(() => KnowledgePackage.Read(contents));
        }

        private static string Title(KnowledgePackage package, string locale, string fallback) =>
            package.Select(locale, fallback).GetEntries().Single().Entry.Title;

        private static KeyValuePair<string, string> Source(
            string path, string locale, string title, string body = "Text.",
            string id = "lore.notes", string category = "lore", string type = "document",
            string visibility = "public", string extra = "")
        {
            var language = locale == null ? string.Empty : $"locale: {locale}\n";
            return new KeyValuePair<string, string>(path,
                $"---\nschema: 1\nid: {id}\ntype: {type}\ntitle: {title}\ncategory: {category}\n" +
                $"visibility: {visibility}\n{language}{extra}---\n\n{body}");
        }
    }
}
