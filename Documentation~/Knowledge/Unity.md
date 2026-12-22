# Install Knowledge in Unity

## Catalog and runtime

1. Author Markdown using the [portable schema](Schema.md). Use **Tools → MToolKit → Knowledge → Compile Markdown Catalog** or call `KnowledgePackageCompiler.CompileDirectory` as part of a build. Commit the sources and regenerate the catalog when they change.
2. Install a `KnowledgePlugin` through MToolKit's runtime plugin lifecycle. Configure a compiled TextAsset, its Addressables key, or inject an `IKnowledgePackageSource` for a game-specific loader.
3. Register each gameplay projection as an `IKnowledgeProvider` in the same VContainer lifetime. Keep descriptive supplements in Markdown and stable relationships in the provider that owns them.
4. Inject `KnowledgeRuntime`. Read `IsReady` before using `Catalog`. Use the catalog's visibility-aware methods with `runtime.State`. Call `InvalidateAsync` after authoritative gameplay definitions change. Subscribe to `KnowledgeCatalogChangedMessage` and `KnowledgeProgressChangedMessage` through MessagePipe.

The runtime parses package data once at initialization and selects the requested locale whenever MToolKit Localization changes. Failed initialization surfaces a diagnostic. Failed provider or locale refresh retains the previous catalog. A game can register `IKnowledgeLabelProvider` to resolve labels in its existing localization tables. The browser uses keys under `knowledge.category.`, `knowledge.property.`, `knowledge.relationship.` and `knowledge.collection.`. Source variants supply titles, summaries, bodies and their media keys.

## Progress and visibility

Choose `None`, `Profile` or `Save` on KnowledgePlugin. ES3 stores stable discovered and read entry IDs and revealed entry/section pairs. The controller uses separate keys in the active profile file. A save-owned runtime selects a slot with `KnowledgeSaveController.SetSaveSlot` and restores it through the existing save coordinator. A profile-owned runtime uses its profile key and refreshes when the active profile changes. Host code decides whether additional session-only scopes exist. A new slot or profile clears the scope before restore.

Call `Discover` from the game event that awards permanent knowledge. Call `Reveal` for progressive milestones. The browser can mark currently available entries read. Scope reset clears the selected state. A subsequent save persists the change. Known IDs absent from a newer catalog are retained in the save and excluded from current progress. Publish anonymous collection counts only by setting the collection's explicit option.

## Browser and input

Install `KnowledgeBrowserPlugin` in the navigation lifetime or register `KnowledgeNavigationService` there. Supply the browser template on a dedicated Overlay canvas when another view must remain available beneath it. Configure an existing GamepadIconsData asset for glyphs. The browser uses TMP text and MToolKit theme typesets, supports a host text scale and has an in-view Text size control. Use the existing Input System UI event module. Give focused Knowledge controls first access to Cancel so it can traverse internal history. The outer MToolKit stack closes the browser when its internal history is exhausted. Pause behavior belongs to the invoking game.

Inject `IKnowledgeNavigationService` to open an index, entry, section, category or collection. Add `KnowledgeLink` to a contextual Button and bind it to the entry and optional section. Use stable IDs throughout. A game that supplies its own presentation can use the Unity runtime plugin alone.

The index opens with populated categories, published collections, global search, and All entries. Each category lists its immediate children and directly placed articles. All entries is paged and ordered by title. Register an optional `IKnowledgeBrowsePlacementProvider` for entries that belong in additional or different categories. It receives readable entries and returns the ordered browse paths. Use the first path as the preferred path for a direct link. Return null for the canonical category or an empty list for entries that should remain searchable and directly addressable without a category row. Undiscovered entries use only their published placeholder category. Canonical categories continue to govern authored and generated composition.

Breadcrumbs follow the placement the reader used. Back and Forward restore the visit's search, page, scroll, selected control, and renderer state. A renderer can use `KnowledgeRenderContext.PageIndex` on a named region to retain disclosure or paging. Use `TargetSection` and `RegisterAnchor` when that region lays out a section inside a larger shared renderer.

Browser renderers are registered by section kind. `markdown` supports headings, paragraphs, emphasis, lists, code, and logical-key images. Use structured `reference` sections for internal links. Properties can display a unit and a visibility-checked explanatory link. Tables display columns when space permits and stacked label/value rows on compact layouts.

Register an `IKnowledgeSectionRenderer` through the navigation lifetime for a new kind. Use its `KnowledgeRenderContext` to create controls, resolve visible references, and own subscriptions and in-flight asset work. A renderer should subscribe to a gameplay event and rebuild its own region if only one section changes. Register an `IKnowledgeDynamicResolver` for a named `dynamic` section. Validate the parsed parameters before projecting gameplay data. Handle refreshes using the context's cancellation token.

Inject `IKnowledgeReaderService` for paginated reading, a single informational popup, or an informational page sequence. The reader route accepts the same entry and optional section ID. The host can call discovery first when a collectible grants permanent knowledge. Close, Skip and replay use the same portable document and preserve independently reviewable access.

Install an `IRuntimeAssetService` for logical image, audio and video keys. Asset loading occurs when the section renders. Playback pauses and stops through per-section controls and releases on dismissal or navigation. A transcript and a media-unavailable message remain usable when a platform or key cannot play the asset. Configure a supported Unity codec and platform importer for video.

Search covers visible titles, summaries, tags, category paths and labels, and Markdown body text. It matches all terms case-insensitively, ranks title matches highest, and uses stable IDs to break ties. Results use pages of 24. Locked section content, omitted links and undiscovered entries are removed before indexing. The simple index scans compiled text. Current large-catalog timings use synthetic inputs and do not model the cost of media-heavy player scenes.

## Workshop

The **Knowledge Browser** Package Manager sample includes a standalone scene creator, synthetic material/equipment/recipe definitions, authored locale files and a generated catalog. Import the sample, select **Tools → MToolKit → Knowledge → Open Workshop Demo**, and enter Play Mode. Its own README contains the walkthrough for pause-menu and inspector links, category and search navigation, a mechanical balance edit, collection, revelation and save/restore.
