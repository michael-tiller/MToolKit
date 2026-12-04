# Knowledge architecture

## Core

Knowledge owns descriptive text, explanations, instructions, lore, and discovery. Gameplay owns statistics, balance, recipes, compatibility, calculation formulas, inventory, and progression. Providers project that data into entries and typed relationships using stable game entity identifiers. Providers read authoritative definitions when the catalog is built. A game can rebuild the snapshot on a definition-change event so encyclopedia figures follow balance and compatibility changes. Context-dependent equipment calculations remain game services.

The Core assembly has no explicit assembly dependencies or engine references. Its provider abstraction supplies entry contributions and relationships. Entries share a metadata shape with a portable type key. Ordered sections use portable kind keys and carry markup or structured content for a renderer or resolver. A book and a lore article can use identical sections. New kinds, entry types, and relationship types use game-chosen keys. A catalog is an immutable snapshot. Discovery, read state and section revelation belong to the caller's independent scope.

Sources are human-editable UTF-8 Markdown. The portable compiler validates sources and emits a versioned JSON catalog with stable keys, deterministic ordering and media references. The Unity adapter loads one asset per package, selects a locale variant for each entry, and registers selected entries beside generated contributions. Generated entries still come from the game at runtime. The schema, collision and query semantics are the portability boundary for an Unreal implementation.

## Composition and visibility

The host can attach a `KnowledgeAccess` publication projection to a catalog when gameplay owns the unlock state. Update it with a batch of hidden entries and explicitly described safe placeholders. This projection takes precedence over saved discovery and stays outside the Knowledge save format. Ordinary lookups and references require published content. Browse and search can surface a placeholder through an opaque routing alias, using only the supplied title, category and hint. An open alias resolves to the corresponding entry once published. Anonymous relationship groups expose only direction, kind and count from a visible origin. Hidden entries contribute no anonymous count. Access notifications refresh affected search documents and the current browser route while retaining the composed catalog.

A contribution claims one entry ID as authored or generated, or explicitly supplements a generated entry. A catalog accepts a single authored or generated owner and at most one authored supplement per generated owner. Supplements match the owner's type, category and visibility, localize its title and content, merge tags, and prepend their sections. Section IDs must be disjoint. If both contributions specify a locale, they must match case-insensitively. Provider provenance appears in conflicts. Build validates the whole set before exposing it.

Relationship identity is the ordered triple of source, type and target. The registry indexes the same edge under both endpoints. Consumers choose traversal direction and presentation wording. Inverse edges need no duplicate declarations. Category lookup uses a path and includes its descendants. Tag lookup uses exact keys. Both indexes are ordinal and return fully visible entries in stable ID order.

Public entries are available at once. Hidden entries are absent until discovered. Placeholder entries yield only an undiscovered status on exact lookup until discovered. Category and tag listings, links, and both edge directions require visible targets. Lookup strips locked sections and references to unavailable entries or locked anchors. Search indexes this same projection. Prose and provider output are trusted content and must avoid revealing undiscovered facts on visible entries. This is a gameplay visibility contract. Catalog assets and source files may be inspectable by players.

Game code calls discovery or revelation in response to collection, encounter, study, or other authoritative events. State mutations are idempotent. Reading has its own flag and leaves section revelation alone. A discovered document survives losing the inventory object. A collection derives progress from catalog membership and discovered IDs. A game can explicitly publish a collection and its anonymous outstanding count. Entries that disappeared from the catalog are excluded from progress. The stored IDs survive content revisions, which lets temporarily absent content rejoin the catalog.

## Existing Unity services

MToolKit is a Unity package with Editor and PlayMode NUnit assemblies. Its default runtime assembly uses Unity and vendor references. The standalone test project compiles the same Knowledge sources against .NET Standard 2.1 and exercises them without a Unity project. Package-side EditMode tests can reuse those same fixtures.

The optional Unity adapter is a VContainer runtime plugin installed through `GlobalInstaller`. The existing `AbstractGamePlugin.Register` and `AbstractRuntimePlugin.PerformSetup` hooks register dependencies and initialize the integration. DI supplies providers, package sources and label resolvers. The adapter uses MessagePipe and R3 for typed notifications and locale changes. A provider invalidation reprojects gameplay data into a complete candidate snapshot and publishes it on success. A failed refresh retains the last good catalog. Discovery and revelation update the affected search entry. A locale change or scope restore rebuilds the corresponding index.

| Need | MToolKit seam | Adapter responsibility |
| --- | --- | --- |
| Load catalogs and media | `Runtime/AssetLoader/Interfaces/IAssetLoader.cs`, ContentLoaderService, Addressables | Map logical asset keys and release handles on scope teardown. |
| Localize content | `Runtime/Localization/ILocalizationService.cs`, R3 language observable | Choose a locale variant and fallback, refresh when the language changes. Stable IDs preserve discovery and deep links. |
| Persist progress | `Runtime/Persistence/ES3Integration`, scoped save domains, schema-stamped data and forward migration | Persist stable entry and section IDs and read state in the game-selected profile, character, world, party or session scope. |
| Present and navigate | `Runtime/Navigation/Interfaces/INavigationService.cs`, views, modal views and navigation messages | Open the dedicated Knowledge index from the pause menu, or open an entry or section from a contextual link. Use the existing navigation stack for history and Back. Gameplay owns pause policy. |
| Input and accessibility | MToolKit Input, navigation focus and theme/typography | Route mouse, keyboard, controller and touch through existing input. Provide focus, readable typography and accessible content using available infrastructure as it matures. |

The optional browser is one view on the existing navigation stack. The browser keeps internal route and scroll history until Back returns to the invoking view. Its single-column layout bounds category and result rows by page and keeps documents scrollable. Entity inspectors, inventory and crafting screens pass entry and optional section IDs through a contextual binding. A reader route presents a selected section or page using the same entry and renderers. Its previous, next, dismiss and skip actions are presentation actions. Gameplay decides separately whether to discover an entry or offer an informational presentation.

Each section renderer receives a surface, focusable controls, typography, a visible catalog lookup and a cancellation lifetime. The lifetime owns subscriptions and loaded assets through the existing MToolKit loader. The browser retires it on rerender or dismissal. An audio or video section owns its own playback session and releases it with the section. Transcripts and alternatives are readable before assets resolve. Reading remains explicitly tracked independently of playback.

Generated providers project stable catalog facts. A `dynamic` section asks a registered resolver to interpret validated declarative parameters when the entry is visible. Interactive state, such as a selected material, stays in that section's render lifetime. A gameplay definition event can invalidate one resolver without rebuilding the catalog for every selection. Workshop equipment calculations run through the demonstration's gameplay service. The resolver formats those results and links only to visible entries.

## Functional references

The design takes material and recipe projections from Oxygen Not Included, discovery and set progress from Red Dead Redemption 2, categorized lore from Mass Effect, readable collectible books from Skyrim, written and audio logs from Doom 3, independently reviewable instructions from Cyberpunk 2077, and replayable instructional sandboxes from Final Fantasy Tactics.

Dirigible can project materials, items, equipment and classes, crafting and manufacturing, creatures, buildings, professions and gameplay systems. Its gameplay definitions retain mechanics and stable knowledge references as descriptions migrate, and its existing quest onboarding can remain. Spell Seed can combine documentation, collectibles and spell interaction links and later use informational and interactive tutorials. An Unreal co-op game can use the same source formats for notes, journals and audio log references.

## Decisions and open issues

The catalog is a snapshot so collisions and indexes can be validated once and queries stay deterministic. Games own replacement of the snapshot. Host code should marshal updates to its owning execution context. Discovery state is local to that context.

The catalog has one selected locale per entry. Fallback selects requested locale and its parents, then the configured fallback and its parents, then neutral. Locale variants share stable structural IDs and gates. The runtime retains package document bodies in memory for indexing. Chunked body loading and large media streaming remain follow-up work where profiling justifies them. Renderer payloads are declarative and never executed as Markdown code. Renaming an ID requires explicit reference and save migration.

The .NET CLI and Unity Editor importer call the same filesystem compiler. An optional portable entity inventory gives validation authoritative knowledge IDs, relationship endpoints and media keys. The report describes authored coverage and unresolved runtime edges, and scaffolding writes descriptive text only. [Tooling and inventory workflow](Tooling.md)
