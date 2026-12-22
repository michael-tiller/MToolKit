using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge.Demo
{
    /// <summary>Projects the demonstration workshop's gameplay registries into Knowledge.</summary>
    public sealed class DemoKnowledgeProvider : IKnowledgeProvider
    {
        public const string IronId = "materials.iron";
        public const string SteelId = "materials.steel";
        public const string BronzeId = "materials.bronze";
        public const string ShearsId = "equipment.shears";
        public const string ShearsRecipeId = "recipes.shears";
        public const string CollectionId = "collections.foundry-notes";
        public const string NoteOneId = "lore.foundry-log";
        public const string NoteTwoId = "lore.annealing-note";
        public const string NoteThreeId = "lore.forge-diary";
        public const string LockedSectionId = "temperature";

        private readonly Workshop workshop = new Workshop();

        public string Name => "demo-workshop";

        public event Action EquipmentChanged;

        public void IncreaseIronDensity()
        {
            workshop.IncreaseIronDensity();
            EquipmentChanged?.Invoke();
        }

        public IReadOnlyList<KnowledgeId> GetCompatibleMaterials(KnowledgeId equipmentId) =>
            workshop.GetMaterialsFor(equipmentId.Value).Select(Id).ToArray();

        public WorkshopEquipmentStatistics CalculateEquipment(KnowledgeId equipmentId, KnowledgeId materialId) =>
            workshop.CalculateEquipment(equipmentId.Value, materialId.Value);

        public static KnowledgeCollection CreateNotesCollection() =>
            new KnowledgeCollection(Id(CollectionId), "Foundry Notes",
                new[] { Id(NoteOneId), Id(NoteTwoId), Id(NoteThreeId) }, showUndiscoveredCount: true);

        public IEnumerable<KnowledgeContribution> GetEntries()
        {
            foreach (var material in workshop.Materials)
            {
                yield return Generated(material.Id, material.Title, "materials/metals",
                    new[] { "craftable", "metal" },
                    new KnowledgeSection("properties", "properties",
                        FormattableString.Invariant($"density | {material.Density:F0} | kg/m³\nmelting-point | {material.MeltingPoint} | °C")));
            }

            foreach (var equipment in workshop.Equipment)
            {
                var comparisons = equipment.CompatibleMaterials.Select(materialId =>
                {
                    var stats = workshop.CalculateEquipment(equipment.Id, materialId);
                    var material = workshop.GetMaterial(materialId);
                    return FormattableString.Invariant($"| {material.Title} | {stats.WeightKg:F2} kg | {stats.Durability} |");
                });
                yield return Generated(equipment.Id, equipment.Title, "equipment/tools", new[] { "tool" },
                    new KnowledgeSection("mechanics", "properties",
                        FormattableString.Invariant($"base-durability | {equipment.Durability}\nvolume | {equipment.Volume * 1_000_000:F0} | cm³")),
                    new KnowledgeSection("comparison", "table",
                        "| material | calculated-weight | durability |\n| --- | --- | --- |\n" + string.Join("\n", comparisons)));
            }

            foreach (var recipe in workshop.Recipes)
            {
                yield return Generated(recipe.Id, recipe.Title, "manufacturing/metalwork", new[] { "recipe" },
                    new KnowledgeSection("process", "properties",
                        FormattableString.Invariant($"batch-size | {recipe.BatchSize}\nwork-time | {recipe.Seconds} | s\nmetal-blanks | {recipe.Blanks}\npivot-pins | {recipe.PivotPins}")));
            }
        }

        public IEnumerable<KnowledgeRelationship> GetRelationships()
        {
            foreach (var equipment in workshop.Equipment)
            {
                foreach (var material in equipment.CompatibleMaterials)
                    yield return new KnowledgeRelationship(Id(material), "compatible-with", Id(equipment.Id));
            }

            foreach (var recipe in workshop.Recipes)
            {
                yield return new KnowledgeRelationship(Id(recipe.Id), "produces", Id(recipe.Output));
                foreach (var material in workshop.GetEquipment(recipe.Output).CompatibleMaterials)
                    yield return new KnowledgeRelationship(Id(recipe.Id), "accepts-material", Id(material));
            }
        }

        private static KnowledgeContribution Generated(string id, string title, string category, string[] tags,
            params KnowledgeSection[] sections) =>
            new KnowledgeContribution(new KnowledgeEntry(Id(id), "encyclopedia", title, category, tags: tags,
                sections: sections), KnowledgeContributionKind.Generated);

        private static KnowledgeId Id(string value) => new KnowledgeId(value);

        private sealed class Workshop
        {
            private readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.Ordinal)
            {
                [IronId] = new Material(IronId, "Iron", 7870, 1538, 1),
                [SteelId] = new Material(SteelId, "Steel", 7850, 1450, 1.35),
                [BronzeId] = new Material(BronzeId, "Bronze", 8800, 950, .89)
            };

            private readonly Dictionary<string, EquipmentDefinition> equipment =
                new Dictionary<string, EquipmentDefinition>(StringComparer.Ordinal)
                {
                    [ShearsId] = new EquipmentDefinition(ShearsId, "Bench Shears", 0.00018, 140,
                        new[] { IronId, SteelId, BronzeId })
                };

            private readonly Recipe[] recipes = { new Recipe(ShearsRecipeId, "Manufacture Bench Shears", ShearsId, 1, 45, 2, 1) };

            public IEnumerable<Material> Materials => materials.Values;
            public IEnumerable<EquipmentDefinition> Equipment => equipment.Values;
            public IEnumerable<Recipe> Recipes => recipes;
            public Material GetMaterial(string id) => materials[id];
            public EquipmentDefinition GetEquipment(string id) => equipment[id];

            public IEnumerable<string> GetMaterialsFor(string equipmentId) =>
                equipment.TryGetValue(equipmentId, out var definition) ? definition.CompatibleMaterials : Array.Empty<string>();

            public WorkshopEquipmentStatistics CalculateEquipment(string equipmentId, string materialId)
            {
                var tool = GetEquipment(equipmentId);
                if (!tool.CompatibleMaterials.Contains(materialId, StringComparer.Ordinal))
                    throw new ArgumentException("The selected material cannot be used for this equipment.", nameof(materialId));
                var material = GetMaterial(materialId);
                var recipe = recipes.Single(item => item.Output == equipmentId);
                double weight = tool.Volume * material.Density;
                int durability = (int)Math.Round(tool.Durability * material.DurabilityMultiplier);
                return new WorkshopEquipmentStatistics(weight, durability, recipe.Blanks, recipe.PivotPins, Id(recipe.Id));
            }

            public void IncreaseIronDensity() => materials[IronId].Density += 500;
        }

        private sealed class Material
        {
            public Material(string id, string title, int density, int meltingPoint, double durabilityMultiplier)
            {
                Id = id;
                Title = title;
                Density = density;
                MeltingPoint = meltingPoint;
                DurabilityMultiplier = durabilityMultiplier;
            }

            public string Id { get; }
            public string Title { get; }
            public int Density { get; set; }
            public int MeltingPoint { get; }
            public double DurabilityMultiplier { get; }
        }

        private sealed class EquipmentDefinition
        {
            public EquipmentDefinition(string id, string title, double volume, int durability,
                IReadOnlyList<string> compatibleMaterials)
            {
                Id = id;
                Title = title;
                Volume = volume;
                Durability = durability;
                CompatibleMaterials = compatibleMaterials;
            }

            public string Id { get; }
            public string Title { get; }
            public double Volume { get; }
            public int Durability { get; }
            public IReadOnlyList<string> CompatibleMaterials { get; }
        }

        private sealed class Recipe
        {
            public Recipe(string id, string title, string output, int batchSize, int seconds, int blanks, int pivotPins)
            {
                Id = id;
                Title = title;
                Output = output;
                BatchSize = batchSize;
                Seconds = seconds;
                Blanks = blanks;
                PivotPins = pivotPins;
            }

            public string Id { get; }
            public string Title { get; }
            public string Output { get; }
            public int BatchSize { get; }
            public int Seconds { get; }
            public int Blanks { get; }
            public int PivotPins { get; }
        }
    }

    public readonly struct WorkshopEquipmentStatistics
    {
        internal WorkshopEquipmentStatistics(double weightKg, int durability, int blanks, int pivotPins, KnowledgeId recipe)
        {
            WeightKg = weightKg;
            Durability = durability;
            Blanks = blanks;
            PivotPins = pivotPins;
            Recipe = recipe;
        }

        public double WeightKg { get; }
        public int Durability { get; }
        public int Blanks { get; }
        public int PivotPins { get; }
        public KnowledgeId Recipe { get; }
    }
}
