# Use Knowledge Core

## Load a mixed catalog

Pass the text of each authored file and a source label to `KnowledgeDocumentParser.Parse`. The label appears in diagnostics. Return parsed contributions from an `IKnowledgeProvider` and take gameplay projections from other providers. The examples use names and entities independent of any game.

```csharp
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MToolKit.Knowledge;

var iron = new KnowledgeId("materials.iron");
var shears = new KnowledgeId("equipment.shears");
var authored = new CampaignDocuments(new[] { "iron.md", "observatory.md",
    "research-note.md", "using-shears.md" });
var registry = KnowledgeRegistry.Build(new IKnowledgeProvider[] { authored, new Workshop() });
var player = new KnowledgeState();

var article = registry.Find(iron, player).Entry;
var uses = registry.GetOutgoing(iron, player, type: "manufactures");
var inputs = registry.GetIncoming(shears, player, type: "manufactures");
var metals = registry.ByCategory("materials", player);
var craftable = registry.ByTag("craftable", player);

var note = new KnowledgeId("research.prism-notes");
player.Discovered += id => System.Console.WriteLine($"Discovered {id}");
player.Discover(note); // Invoke from the game's authoritative collection event.
var recoveredNote = registry.Find(note, player).Entry;

sealed class CampaignDocuments : IKnowledgeProvider
{
    private readonly string[] paths;

    public CampaignDocuments(string[] paths) => this.paths = paths;

    public string Name => "campaign-documents";

    public IEnumerable<KnowledgeContribution> GetEntries() =>
        paths.Select(path => KnowledgeDocumentParser.Parse(path, File.ReadAllText(path)));

    public IEnumerable<KnowledgeRelationship> GetRelationships() =>
        System.Array.Empty<KnowledgeRelationship>();
}

sealed class Workshop : IKnowledgeProvider
{
    public string Name => "workshop";

    public IEnumerable<KnowledgeContribution> GetEntries()
    {
        yield return new KnowledgeContribution(
            new KnowledgeEntry(new KnowledgeId("materials.iron"), "encyclopedia",
                "Iron", "materials/metals", tags: new[] { "metal" }, sections: new[]
                {
                    new KnowledgeSection("properties", "dynamic", resource: "example.material-properties")
                }),
            KnowledgeContributionKind.Generated);
        yield return new KnowledgeContribution(
            new KnowledgeEntry(new KnowledgeId("equipment.shears"), "encyclopedia",
                "Shears", "equipment/tools"),
            KnowledgeContributionKind.Generated);
    }

    public IEnumerable<KnowledgeRelationship> GetRelationships()
    {
        yield return new KnowledgeRelationship(new KnowledgeId("materials.iron"),
            "manufactures", new KnowledgeId("equipment.shears"));
    }
}
```

Run the sample relative to [the example directory](Examples). The [iron supplement](Examples/iron.md) and generated material form one entry. The generated shears entry needs only the provider, and the manufacturing relationship supports traversal from both endpoints. The [research note](Examples/research-note.md) becomes available through discovery. The [lore document](Examples/observatory.md) and [informational tutorial](Examples/using-shears.md) are ordinary Markdown sources.

For an exact lookup, inspect `KnowledgeLookup.Availability`. A hidden or nonexistent entry returns `Missing`. A placeholder returns `Undiscovered` with an empty entry value. `Available` includes the visibility-filtered definition. Refresh views when the game replaces the catalog or receives a discovery event.

## Present the same entry in different ways

After injecting the Unity services in a navigation scope, a collectible interaction can discover a journal and open the paginated reader. Later the game can open that same entry as a continuous document.

```csharp
var journal = new KnowledgeId("lore.workshop-journal");
runtime.State.Discover(journal);
await reader.OpenReaderAsync(journal, KnowledgeReadingMode.Paginated);
// On a later codex action:
await browser.OpenEntryAsync(journal);
```

The Workshop's informational popup and sequence use the same API with `InformationPopup` or `InformationSequence`. Dismissing those presentations does not revoke knowledge. See [Unity setup](Unity.md) for registration. To edit and validate content outside the engine, follow the [standalone tooling guide](Tooling.md).

## Run the tests outside Unity

From the package root, with the .NET 8 SDK or later and the test packages available:

```powershell
dotnet test 'Tests~/Knowledge/MToolKit.Knowledge.Tests.csproj' --configuration Release --artifacts-path "$env:TEMP/MToolKit.Knowledge"
```

Use the same command with `--filter FullyQualifiedName~LargeCatalogTests --logger 'console;verbosity=detailed'` to get registration and query timings for the synthetic catalog. The benchmark verifies query counts and reports machine-specific timings without a speed threshold.

The shared test sources also have a Unity Editor test assembly. In a project configured to run package tests, select `MToolKit.Knowledge.Tests` in the EditMode test runner.
