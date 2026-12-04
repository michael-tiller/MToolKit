using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Tests
{
    public sealed class KnowledgeSectionPayloadTests
    {
        [Test]
        public void PropertyLayoutsPreserveLegacyValuesAndValidateOptionalReferences()
        {
            var values = KnowledgeSectionPayload.ParseProperties(
                "melting-point | 1450 °C\nweight | 1.41 | kg | materials.iron#density");

            Assert.That(values[0].Label, Is.EqualTo("melting-point"));
            Assert.That(values[0].Value, Is.EqualTo("1450 °C"));
            Assert.That(values[0].Unit, Is.Null);
            Assert.That(values[1].Unit, Is.EqualTo("kg"));
            Assert.That(values[1].Reference.Value.EntryId.Value, Is.EqualTo("materials.iron"));
            Assert.That(values[1].Reference.Value.SectionId, Is.EqualTo("density"));

            var error = Assert.Throws<KnowledgePayloadException>(() =>
                KnowledgeSectionPayload.ParseProperties("weight | 1\nvolume | 2 | L | INVALID"));
            Assert.That(error.Line, Is.EqualTo(2));
        }

        [Test]
        public void TableLayoutsValidateAllRowsBeforeRendering()
        {
            var table = KnowledgeSectionPayload.ParseTable(
                "| Material | Weight |\n| :--- | ---: |\n| Iron | 1.41 kg |\nBronze | 1.58 kg");
            Assert.That(table.Columns, Is.EqualTo(new[] { "Material", "Weight" }));
            Assert.That(table.Rows.Select(row => row[1]), Is.EqualTo(new[] { "1.41 kg", "1.58 kg" }));

            var error = Assert.Throws<KnowledgePayloadException>(() =>
                KnowledgeSectionPayload.ParseTable("Material | Weight\n--- | ---\nIron"));
            Assert.That(error.Line, Is.EqualTo(3));
            Assert.Throws<KnowledgePayloadException>(() => KnowledgeSectionPayload.ParseTable("Material | \nIron | 1"));
        }

        [Test]
        public void DynamicParametersAreLiteralAndUnique()
        {
            var parameters = KnowledgeSectionPayload.ParseParameters(
                "equipment = equipment.shears\n\ncaption = x = y");
            Assert.That(parameters["equipment"], Is.EqualTo("equipment.shears"));
            Assert.That(parameters["caption"], Is.EqualTo("x = y"));
            Assert.That(KnowledgeSectionPayload.ParseParameters(""), Is.Empty);

            var duplicate = Assert.Throws<KnowledgePayloadException>(() =>
                KnowledgeSectionPayload.ParseParameters("equipment=first\nequipment=second"));
            Assert.That(duplicate.Line, Is.EqualTo(2));
            Assert.Throws<KnowledgePayloadException>(() => KnowledgeSectionPayload.ParseParameters("run()"));
        }
    }
}
