using System;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeDocumentTests
    {
        private const string Source = "external/amber.md";
        private const string Header = "---\nschema: 1\nid: materials.amber\ntype: encyclopedia\n"
            + "title: Amber: a field guide\ncategory: materials/resins\nvisibility: public\n"
            + "tags: trade, resin\nlocale: en-US\n---\n";

        [Test]
        public void ParsesPortableFieldsAndComposableSectionsFromBomAndCrLf()
        {
            var text = Header
                + "An *amber* specimen.\n\n"
                + ":::knowledge appearance markdown\n## Appearance\n\nTranslucent.\n"
                + ":::knowledge photo media exhibits.amber-photo\n"
                + ":::knowledge trade-value dynamic workshop.trade-value\n"
                + ":::knowledge table consumer-table\nleft | right\n"
                + ":::knowledge related reference materials.copal#comparison\n";

            var document = KnowledgeDocumentParser.Parse(Source, "\uFEFF" + text.Replace("\n", "\r\n"));
            var entry = document.Entry;

            Assert.That(document.Kind, Is.EqualTo(KnowledgeContributionKind.Authored));
            Assert.That(entry.Id, Is.EqualTo(new KnowledgeId("materials.amber")));
            Assert.That(entry.Title, Is.EqualTo("Amber: a field guide"));
            Assert.That(entry.Type, Is.EqualTo("encyclopedia"));
            Assert.That(entry.Category, Is.EqualTo("materials/resins"));
            Assert.That(entry.Tags, Is.EquivalentTo(new[] { "resin", "trade" }));
            Assert.That(entry.Sections.Select(section => section.Id),
                Is.EqualTo(new[] { "body", "appearance", "photo", "trade-value", "table", "related" }));
            Assert.That(entry.Sections[0].Content, Does.Contain("*amber*"));
            Assert.That(entry.Sections[1].Content, Does.Contain("## Appearance\n\nTranslucent."));
            Assert.That(entry.Sections[2].Resource, Is.EqualTo("exhibits.amber-photo"));
            Assert.That(entry.Sections[3].Resource, Is.EqualTo("workshop.trade-value"));
            Assert.That(entry.Sections[4].Kind, Is.EqualTo("consumer-table"));
            Assert.That(entry.Sections[4].Content, Does.Contain("left | right"));
            Assert.That(entry.Sections[5].Reference,
                Is.EqualTo(new KnowledgeReference(new KnowledgeId("materials.copal"), "comparison")));
        }

        [Test]
        public void DirectiveInsideMarkdownFenceRemainsLiteral()
        {
            var text = Header
                + "~~~markdown\n"
                + ":::knowledge example dynamic sample.resolver\n"
                + "  ~~~\n"
                + ":::knowledge actual markdown\nPublished text.\n";

            var entry = KnowledgeDocumentParser.Parse(Source, text).Entry;

            Assert.That(entry.Sections.Select(section => section.Id), Is.EqualTo(new[] { "body", "actual" }));
            Assert.That(entry.Sections[0].Content, Does.Contain(":::knowledge example dynamic sample.resolver"));
        }

        [TestCase("schema: 1", "schema: 2", 2)]
        [TestCase("schema: 1", "schema: future", 2)]
        [TestCase("id: materials.amber", "id: Materials.Amber", 3)]
        [TestCase("category: materials/resins", "category: materials//resins", 6)]
        [TestCase("visibility: public", "visibility: secret", 7)]
        [TestCase("tags: trade, resin", "tags: trade, trade", 8)]
        [TestCase("locale: en-US", "locale: en_US", 9)]
        [TestCase("locale: en-US", "visibilty: visible", 9)]
        [TestCase("locale: en-US", "visibility: public", 9)]
        [TestCase("locale: en-US", "locale en-US", 9)]
        public void RejectsMalformedMetadataWithSourceLocation(string original, string replacement, int line)
        {
            var error = Assert.Throws<KnowledgeDocumentException>(
                () => KnowledgeDocumentParser.Parse(Source, Header.Replace(original, replacement)));

            Assert.That(error.Path, Is.EqualTo(Source));
            Assert.That(error.Line, Is.EqualTo(line));
            Assert.That(error.Message, Does.Contain(Source));
        }

        [Test]
        public void RequiresOpeningAndClosingFrontMatterAndRequiredFields()
        {
            Assert.Throws<KnowledgeDocumentException>(() => KnowledgeDocumentParser.Parse(Source, "# Amber"));
            Assert.Throws<KnowledgeDocumentException>(() => KnowledgeDocumentParser.Parse(Source, "---\nschema: 1"));
            Assert.Throws<KnowledgeDocumentException>(() => KnowledgeDocumentParser.Parse(Source, "---\nschema: 1\n---"));
        }

        [TestCase(":::knowledge duplicate markdown\nFirst.\n:::knowledge duplicate markdown\nSecond.", 13)]
        [TestCase(":::knowledge stats dynamic\n", 11)]
        [TestCase(":::knowledge image media\n", 11)]
        [TestCase(":::knowledge link reference materials.Copal\n", 11)]
        [TestCase(":::knowledge link reference materials.copal\nA leaking display title.\n", 12)]
        public void RejectsMalformedSectionDirectives(string body, int line)
        {
            var error = Assert.Throws<KnowledgeDocumentException>(
                () => KnowledgeDocumentParser.Parse(Source, Header + body));
            Assert.That(error.Line, Is.EqualTo(line));
        }

        [Test, SetCulture("tr-TR")]
        public void IdentityIsIndependentOfFileNameAndCulture()
        {
            var sameDocument = KnowledgeDocumentParser.Parse("renamed/guide.md", Header).Entry.Id;
            var originalDocument = KnowledgeDocumentParser.Parse(Source, Header).Entry.Id;

            Assert.That(originalDocument, Is.EqualTo(sameDocument));
            Assert.That(originalDocument.Value, Is.EqualTo("materials.amber"));
            Assert.That(originalDocument.GetHashCode(), Is.EqualTo(sameDocument.GetHashCode()));
            Assert.That(new KnowledgeId("materials.iron-ore"), Is.Not.EqualTo(new KnowledgeId("materials.iron")));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" materials.amber")]
        [TestCase("materials.amber ")]
        [TestCase("materials/A")]
        [TestCase("materials..amber")]
        [TestCase("materials.ámber")]
        [TestCase(".materials")]
        public void RejectsNonCanonicalIds(string value)
        {
            Assert.Catch<ArgumentException>(() => new KnowledgeId(value));
        }
    }
}
