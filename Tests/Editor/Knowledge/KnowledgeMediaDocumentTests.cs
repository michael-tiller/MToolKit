using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeMediaDocumentTests
    {
        private const string Header = "---\nschema: 1\nid: lore.recording\ntype: document\ntitle: Recording\ncategory: lore\nvisibility: public\n---\n";

        [TestCase("audio")]
        [TestCase("video")]
        public void TranscriptOnlySectionRemainsCompatibleWithSchemaOne(string kind)
        {
            var document = KnowledgeDocumentParser.Parse("recording.md",
                Header + ":::knowledge recording " + kind + "\nTranscript.");

            var section = document.Entry.Sections.Single();
            Assert.That(section.Kind, Is.EqualTo(kind));
            Assert.That(section.Resource, Is.Null);
            Assert.That(section.Content, Is.EqualTo("Transcript."));
        }

        [TestCase("audio")]
        [TestCase("video")]
        public void InvalidMediaKeyReportsItsSourceLine(string kind)
        {
            var error = Assert.Throws<KnowledgeDocumentException>(() =>
                KnowledgeDocumentParser.Parse("recording.md", Header + ":::knowledge recording " + kind
                    + " archive/../secret\nTranscript."));

            Assert.That(error.Path, Is.EqualTo("recording.md"));
            Assert.That(error.Line, Is.EqualTo(9));
            Assert.That(error.Message, Does.Contain("resource"));
        }

        [TestCase("audio")]
        [TestCase("video")]
        [TestCase("media")]
        public void ExplicitMediaAndTranscriptRoundTrip(string kind)
        {
            var source = Header + ":::knowledge recording " + kind + " workshop/foundry-recording\nA transcript remains readable.";
            var package = KnowledgePackage.Compile(new[] { new KeyValuePair<string, string>("recording.md", source) });
            var loaded = KnowledgePackage.Read(package.Write()).Select("en-US", "en-US").GetEntries();
            var section = loaded.Single().Entry.Sections.Single();

            Assert.That(section.Kind, Is.EqualTo(kind));
            Assert.That(section.Resource, Is.EqualTo("workshop/foundry-recording"));
            Assert.That(section.Content, Is.EqualTo("A transcript remains readable."));
        }
    }
}
