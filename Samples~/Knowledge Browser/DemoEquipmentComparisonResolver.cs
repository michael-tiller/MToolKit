using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.Knowledge.Unity.Presentation;

namespace MToolKit.Knowledge.Demo
{
    /// <summary>Interactive UI over the Workshop's authoritative equipment calculation.</summary>
    public sealed class DemoEquipmentComparisonResolver : IKnowledgeDynamicResolver
    {
        private readonly DemoKnowledgeProvider workshop;

        public DemoEquipmentComparisonResolver(DemoKnowledgeProvider workshop) =>
            this.workshop = workshop ?? throw new ArgumentNullException(nameof(workshop));

        public string Key => "workshop.equipment-comparison";

        public event Action Invalidated
        {
            add => workshop.EquipmentChanged += value;
            remove => workshop.EquipmentChanged -= value;
        }

        public UniTask RenderAsync(KnowledgeDynamicRequest request, KnowledgeRenderContext context)
        {
            if (request.Parameters.Count != 1 ||
                !request.Parameters.TryGetValue("equipment", out var equipment) ||
                !string.Equals(equipment, request.EntryId.Value, StringComparison.Ordinal))
                throw new ArgumentException("The equipment parameter must identify the entry that owns the comparison.");

            var available = new List<KnowledgeEntry>();
            foreach (var id in workshop.GetCompatibleMaterials(request.EntryId))
            {
                if (context.TryGetEntry(id, out var material))
                    available.Add(material);
            }

            context.Text(context.Localize("workshop.comparison", "Material comparison"), KnowledgeTextStyle.Heading);
            if (available.Count == 0)
            {
                context.Text(context.Localize("workshop.no-materials", "No compatible materials are available."));
                return UniTask.CompletedTask;
            }

            var choices = context.Column("Material choices");
            var statistics = context.Region("Selected statistics");
            foreach (var material in available)
                choices.Button("comparison-material:" + material.Id, material.Title, () =>
                {
                    Present(material);
                    context.RefreshLayout();
                });

            Present(available[0]);
            return UniTask.CompletedTask;

            void Present(KnowledgeEntry material)
            {
                var result = workshop.CalculateEquipment(request.EntryId, material.Id);
                var region = statistics.Replace();
                region.Text($"{region.Localize("workshop.selected-material", "Selected material")} · {material.Title}",
                    KnowledgeTextStyle.Heading);
                region.Text(FormattableString.Invariant(
                    $"{region.Localize("workshop.weight", "Weight")} · {result.WeightKg:F2} kg"));
                region.Text(FormattableString.Invariant(
                    $"{region.Localize("workshop.durability", "Durability")} · {result.Durability}"));
                region.Text(region.Localize("workshop.ingredients", "Required crafting ingredients"), KnowledgeTextStyle.Secondary);
                region.Text(FormattableString.Invariant(
                    $"{result.Blanks} × {material.Title} {region.Localize("workshop.blanks", "blanks")}"));
                region.Text(FormattableString.Invariant(
                    $"{result.PivotPins} × {region.Localize("workshop.pivot-pins", "pivot pins")}"));
                region.Link(new KnowledgeReference(material.Id));
                region.Link(new KnowledgeReference(result.Recipe));
            }
        }
    }
}
