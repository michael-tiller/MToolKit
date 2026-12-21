# Knowledge roadmap

## Phase 1 — Core foundation

Deliver a portable Markdown parser, an engine-independent assembly, authored/generated composition, typed relationships and basic visibility-aware queries. Accept when the standalone suite demonstrates mixed catalogs, conflict diagnostics, bidirectional traversal, scoped discovery, and reproducible synthetic catalog measurements.

## Phase 2 — Unity integration and Knowledge browser

Schema 1 sources compile to deterministic JSON using the portable compiler and Unity Editor command. Localized variants share stable structure and visibility, and the Unity adapter selects fallbacks, loads compiled assets, and builds the catalog with registered game providers. Provider invalidation refreshes a validated snapshot. Entry discovery, section revelation and read state use existing ES3 scope and migration conventions. Catalog and progress notifications use MessagePipe.

The optional Knowledge browser uses existing Navigation and supports direct entry and section routes, categories, collections, search, scrollable documents, mixed renderers and internal history. The Workshop sample uses a pause menu and inspector, exercises authoritative generated stats and relationships, and demonstrates collecting and saving knowledge. Acceptance requires the running Unity workflow, including contextual Back, focus and scroll recovery, long documents and large text, plus the applicable automated and visual evidence. Record measured limits and any unresolved device or visual checks in the phase closeout.

Search keeps document text resident and scans normalized text. A browser page instantiates at most 24 result rows. The synthetic fixture and Workshop measurements establish initial Editor and desktop .NET baselines. Measure representative Unity players before choosing further indexing, chunking or media-loading work.

## Phase 3 — Presentation extensions and consumer tooling

Phase 3 adds scoped interactive renderers, declarative dynamic section resolution, responsive tables, paginated readers, informational popup and page-sequence routes, and audio/video sections. The Workshop uses generated equipment comparisons to exercise three materials and gameplay invalidation. The CLI and Unity importer share compilation. Portable inventories and conformance fixtures cover validation, authored coverage and dry-run scaffolding for future migrations.

Read the [Phase 3 closeout](../../.captain-sdlc/closeouts/mtoolkit-knowledge-phase-3.md) for Unity Editor and standalone measurements, device evidence, and any unresolved acceptance. Resident normalized text and bounded result pages remain the search design. Profile typical consumer catalogs before choosing chunking, fuzzy indexing or extra caches.

A separately authorized Dirigible migration can document materials, equipment, recipes, creatures, buildings, professions and systems. Its quest onboarding remains independent. Require authoritative projections for properties and relationships. Accept when a mechanical change updates the encyclopedia and migrated descriptions have one source.

## Phase 4 — Standalone authoring

Depends on the compiler/validator and portable sources. Add creation wizards and templates, category and relationship editing with backlinks, full-text search, bulk edits, preview, validation, localization tracking, coverage and migration tools. Accept when a project can round-trip entirely through the source files and produce reviewable text diffs. Any index or cache is rebuildable from those files.

## Future subsystem — Tutorials

Tutorials consume Knowledge and, for interactive sequences, VisualGraphs. Informational tutorials use one ordinary Knowledge entry in a popup, modal sequence or contextual overlay and in the reviewable continuous document. Accept when changing the source updates both modes and an informational tutorial can be dismissed and opened again.

Interactive authoring should extend MToolKit's `Runtime/VisualGraphs/TEXT_AUTHORING_SCHEMA.md`, shared typed literal syntax, validation and stable compiled graph identity. Dirigible provides examples in its Quest and Event text parsers, importers, exporters and `GraphVariablesTextAuthoring`. The current event text importer supports linear action chains, with an asset-canonical path for richer topologies. Extend the existing supported topology deliberately. Use the same `GraphRunner` definition in both contexts with injected graph state, services and event emitter.

Mandatory acceptance criteria for the interactive tutorial runtime and sandbox:

- Every tutorial can be skipped and replayed. Written instructions remain independently reviewable. Disabling automatic presentation preserves knowledge availability and every gameplay benefit.
- Authoritative gameplay success advances instruction. Actions demonstrated before or during the instruction count. Completion never asks the player to repeat a demonstrated action solely to move the tutorial forward.
- Skipping or completing disposes of associated UI, highlights, restrictions, subscriptions and execution state. Exercise both terminal paths, including cancellation during a transition.
- Run the same graph during the first encounter and in a reproducible replay sandbox. The replay scope injects temporary instances of production gameplay services. First-encounter changes persist normally, while the replay's economy, inventory and progression stay isolated.
- Bind one-time rewards to authoritative gameplay grant IDs independent of completion and tutorial history. A first-time player who skips receives the same benefit. Replay never duplicates persistent grants. Resetting tutorial history leaves reward eligibility intact. In the currency example, the first-encounter 100 coins can be used to buy the 100-coin item even when instruction is disabled. Replay makes the same purchase against temporary economy and inventory.

Depends on the Knowledge view and authored content, stable event-based progression predicates, VisualGraphs cancellation and teardown, isolated service scopes, and a durable idempotent grant operation. Interactive runtime, sandbox and tutorial nodes are later work.

## Later portability and scale

An Unreal port depends on published package fixtures and conformance cases for IDs, composition, relationship traversal and visibility. Accept when an independent native implementation reads the same portable authored or compiled content, including media keys, and passes the shared cases.

Multiplayer replication depends on explicit ownership and authority in a consuming game. Accept when session synchronization respects scoped progress and visibility. Keep replication in the host.

Consider binary packaging after profiling representative catalogs. A binary implementation must preserve portable schema meaning, deterministic content and conformance results. Retain the JSON reference representation.
