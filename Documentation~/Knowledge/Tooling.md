# Standalone Knowledge tooling

The same filesystem compiler runs in the Unity Editor and the .NET CLI. Both call the portable parser and package serializer. Source paths are relative to the selected directory and use slash separators. The compiler reads UTF-8 Markdown recursively, skips symbolic links and junctions under that directory, and preserves existing output when the canonical bytes match. An invalid input leaves the previous package untouched.

From the MToolKit package root, use the .NET 8 SDK.

```powershell
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- compile 'Documentation~/Knowledge/Conformance/sources' catalog.json
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- validate-source 'Documentation~/Knowledge/Conformance/sources' --inventory 'Documentation~/Knowledge/Conformance/inventory.json'
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- validate-package catalog.json --inventory 'Documentation~/Knowledge/Conformance/inventory.json'
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- inventory catalog.json --inventory 'Documentation~/Knowledge/Conformance/inventory.json'
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- check 'Documentation~/Knowledge/Conformance/sources' catalog.json
dotnet run --project 'Tools~/Knowledge/MToolKit.Knowledge.Cli.csproj' -- scaffold 'Documentation~/Knowledge/Conformance/inventory.json' 'Temp/KnowledgeDrafts'
```

Use `scaffold --write` after reviewing the dry run. The command skips every knowledge ID already authored anywhere in the source tree, even if its file has a different name. Draft filenames use `entry.<knowledge-id>.md`. A file created between planning and writing is preserved. A successful write keeps the supplied description and emits a supplement for a declared generated owner. Reserved directive lines in legacy descriptions are escaped so they remain prose. The inventory contains descriptive metadata, rather than the mechanical values that remain in the game.

A successful command exits 0. Invalid documents, failed content validation, unsupported packages, and stale output exit 1. Bad arguments and filesystem failures exit 2. Warnings can accompany success. Source syntax diagnostics carry the relative file and physical line. Structured section errors also report the section ID and a line within its payload. Registry-level and inventory diagnostics identify the involved entries, files or keys where available. The package and tooling do not execute dynamic declarations.

Unity's **Tools → MToolKit → Knowledge → Compile Markdown Catalog** command uses the same package writer. It shows semantic findings before importing the output. The existing editor API `KnowledgePackageCompiler.CompileDirectory` remains available for source compilation and build scripts. Use `KnowledgeFiles.ValidateSource` or `KnowledgeFiles.ValidatePackage` to run explicit content and inventory checks from an editor build.

## Entity inventory version 1

A game can export a JSON object containing `version` set to 1 and an `entities` array. The [synthetic fixture](Conformance/inventory.json) shows a complete example.

| Field | Wire contract |
| --- | --- |
| `entityId` | Required stable game-entity identifier as a nonempty, single-line string. |
| `id` | Required stable Knowledge ID. Both IDs are unique in the inventory. |
| `type`, `title`, `category` | Required source-compatible metadata for validators and scaffolding. |
| `visibility` | Optional Knowledge visibility. Defaults to `public`. |
| `generated` | Optional boolean. Set it when the game supplies this ID's generated owner. |
| `anchors` | Optional array of independently renderable section IDs on the generated owner. |
| `description` | Optional Markdown description used in migration scaffolds. |

The root may also contain `relationships` with directed `source`, `type` and `target` triples, `locales` with expected explicit translation keys, and `media` with the available logical keys. An omitted media inventory skips asset existence checks. An empty media inventory means the game declares no keys. Relationship targets may come from a generated owner or an authored entry. The export needs declared anchors to validate section-level references to generated content.

The inventory report lists authored variants, generated-only entries, missing documents, orphaned documents, missing explicit translations, unresolved links and edges, and per-category coverage. Valid internal links resolve against the authored variants and the generated IDs and anchors in the supplied inventory. Without an inventory, absent owners or targets produce warnings where a runtime provider could supply them. A missing anchor on a stand-alone authored entry remains an error. Media reporting covers the image, audio and video section kinds and logical-key Markdown images. The report also lists declared dynamic resolver names. The runtime is still responsible for registered resolver availability and game-specific parameter values.

The [conformance fixture](Conformance/README.md) defines observable data and behavior for another engine. The generated JSON still contains only authored data. A runtime joins its gameplay entries and relationships when constructing a catalog.

## Verification

```powershell
dotnet test 'Tests~/KnowledgeTooling/MToolKit.Knowledge.Tooling.Tests.csproj'
```

The same authoring checks run in Unity EditMode. That suite also compares output from the existing Editor entry point with the portable compiler. The golden fixture runs independently of Unity.
