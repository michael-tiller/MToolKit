# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
Releases are cut as annotated git tags and follow strict SemVer 2.0.0. Version
numbers are orthogonal to product milestones — a major bump signals an API break,
not a roadmap milestone.

## [Unreleased]

- Integrate the completed hierarchical action menus, gallery, shared input, and focus recovery on dev. Retain the Knowledge module and the selection reveal fixes verified in Dirigible. (v1.37.0)

### Added

- Add the optional Knowledge module with portable Markdown and JSON catalogs, scoped ES3 discovery, publication restrictions, a localized Unity browser with media and visit restoration, and the Workshop sample. (v1.7.0)

- Add GlyphInputAction buttons and GlyphInputActionStrip footers for live glyphs, scoped commands, and glyph-shaped hold feedback. (v1.34.0)

- Add hold-to-confirm activations, animated glyph progress, and a reusable command strip that displays the active tap or hold command. (v1.33.0)

- Add inline List option foldouts, rebindable cycle controls, and optional Pie center information with submenu Back and paging. The sample gallery isolates its input and restores the host's focus when disabled. (v1.32.0)

- Add configurable hold-to-confirm at the root and direct Back controls for replacement menus. Use shared, rebindable menu prompts with clickable gallery controls. Default keycaps use white fill and black ink, with larger symbol artwork and adjustable mouse and controller atlas scales. (v1.31.0)

- Add selected-action option strips, state-dependent artwork, and optional forward-only wheel groups. The gallery uses right-shoulder confirmation and supports touchscreen selection. (v1.30.0)

- Add an optional radial prompt layout with a wheel-group strip, selected-wedge glyphs, a viewport action list, and confirmation hints that follow the active gesture. (v1.29.0)

- Add grouped action wheels with independent wheel cycling, reusable wheel-group assets, and device-specific confirmation profiles. The gallery defaults to right-stick aim and supports rebinding to the left stick. (v1.28.0)

- Route hierarchical menus through shared contextual input profiles and ownership, including authored role-based glyphs, held-gesture transfer, pointer and controller selection, and native text focus. Add shared and per-style profile authoring, migrate the shipped gallery, and retain legacy bindings for existing profiles. (v1.27.0)

- Integrate shared contextual input alongside hierarchical action menus, preserving scoped rebinder ownership and execution-action identity. (v1.26.0)

- Add optional native list scrolling alongside default pagination, with typed/inline authoring, clipped flyout columns, keyboard/controller selection reveal and viewport navigation. Preserve native release/drag ownership and prevent stationary-pointer hover from taking selection back during scrolling. (v1.25.0)

- Add independent optional icon and full-color image sprites to runtime/authored menu actions, scoped child and secondary placements, widget snapshots and default item/center widgets. Preserve authored artwork color, collapse empty artwork slots, and clear reused visuals safely. Supply original artwork and editable examples across all four menu presentations, including dynamic inventory and auxiliary actions. (v1.24.0)

- Add reusable MTK Theme style-set assets and compact menu state slots with independent Swatch, Typeset and Spacing tokens. Add typed Wheel, Nested Wheel, Pie and List presentation theme sources, preserving runtime profile identities and input ownership. Preview token-preserving legacy conversion, retain ambiguous/raw overrides, and fence rebuilds against edits to referenced style assets. (v1.23.0)

- Add shared menu-style configuration assets and an editor wizard with specialized layout foldouts, guarded previews and in-place profile rebuilding. Expose sparse shared/per-style MTK Swatch, Typeset and Spacing overrides with skin fallback, visual states and a live backdrop role. Bind native widget content layouts and typography while preserving custom targets, callback ownership and pooled baselines. (v1.22.0)

- Add the `MToolKit.ContextMenus` module with runtime/authored hierarchical actions, shared sessions, inline list foldouts, native annular rendering, replacement and partial-arc concentric presentations, configurable widgets/profiles, semantic input ownership, secondary actions, theme bindings and optional transitions. Ship ten editable presenter/widget prefabs, six menu profiles, a host config and saved gallery scene; retain a safe fresh-destination generator and authoring/migration documentation. Add optional scoped rebinder registration for runtime action instances. (v1.21.0)

- Add typed contextual input roles, authored profiles, resolved prompts, scoped rebinding, and shared keyboard, controller, pointer, and touch command lifetimes. Coordinate native UI and gameplay ownership, and support an exact initialized handoff for timed dialogs. Modal placement keeps partial clones inactive until injection succeeds. (v1.22.0)

- Migrate explicitly authored legacy input binding overrides by stable action and binding IDs, and initialize settings against the owned execution asset while preserving foreign assets. (v1.21.0)

- Add per-key source-rectangle, alpha-bound and monochrome-ink sizing for central keycap artwork. Fit visible symbols without enlarging caps, retain source/importer identities and release prepared pixels on failure; verify actual authored arrows/Caps/Context art, legacy scale, colors and native rendering in Dirigible. (v1.20.0)

- Configure keycap caption color independently from artwork and select a native TMP font-material preset in saved profiles and the Atlas Wizard. Validate atlas compatibility consistently in previews and saved bakes; isolate and release temporary material copies while retaining existing tint behavior by default. Verify 38 native authoring cases in Dirigible. (v1.19.0)

- Add explicit unbound-prompt policies for localized Unbound, configured keyboard/mouse fallback, or hidden text. Preserve effective overrides, composite topology, native masks, player restrictions and binding indices; retain valid controller bindings and readable missing-art names. Expose per-instance TMP configuration and an optional compatible named-action adapter. (v1.18.0)

- Add the optional typed named-action display source so UI adapters can request an explicit style without changing shared configuration. Document independent TMP prompt instances and verify shared-service style changes and subscription cleanup. (v1.17.0)

- Implement actual-device prompts through the optional shared service, native layout inheritance and isolated device catalog rows. Add complete saved recipe roundtrips, native sprite renaming that preserves references, and configurable source RGBA tint without double tinting imported atlases. Verify 27 focused runtime/editor cases in Dirigible. (v1.16.0)

- Checkpoint optional device-prompt/catalog contracts, native five-button mouse guards and focused red specifications for identity selection, source-recipe metadata and reference-preserving sprite renaming. The optional 2D editor module and device selection remain scaffolds pending implementation; this is an explicitly requested in-progress retention commit. (v1.15.0)

- Add separate keyboard cap sheets for every configured Unity locale, per-locale fonts, configurable icon-plus-localized-label caps and direct wizard editing. Complete the installed physical-key layout additively, retain distinct numpad identities and configured fallback names, and select typed Windows/macOS/Linux variants with constructor-safe cached Unity OS detection. Preserve legacy authored/Image APIs and native resource identities; report translation/font coverage explicitly. (v1.14.0)

- Add per-key source artwork and locale-neutral symbol caps to saved keycap profiles, plus explicit imported-table validation and rebake guidance. Keep the localized name visible in GlyphAndName, preserve compact left/right modifier identity and retain native atlas/Image compatibility. Verify actual central-sprite rendering, moved localization assets and resource cleanup. (v1.13.0)

- Add a saved glyph-atlas wizard and configurable UGUI/TMP keycap bake profiles with fonts, static or nine-sliced border/background images, optional authored procedural prefabs, shared sizing and per-key width rules. Resolve generated localized caps with stale-label fallbacks, preserve native Sprite/material references during rebuilds, and verify real glyph pixels, locale switching and resource cleanup. (v1.12.0)

- Resolve effective input bindings into localized native TMP prompts with explicit device families and presentation styles, asset-driven glyphs, independent player contexts, live input/locale/rebinding updates, safe named composition and a lifecycle-owned TMP component. Preserve typed legacy Image icons and migrate settings labels; add native sprite authoring, focused regression coverage and configuration/migration examples. (v1.11.0)

- Add viewport capacity limits to applied UI scale while preserving the requested 75?300% preference. Reuse existing canvas/settings bindings, localized inline feedback and selection scrolling; expose pure CanvasScaler-consistent calculations and cover invalid/subminimum viewports without polling. Retain applied rebinding persistence during integration. (v1.10.0)

- Add persisted 75–300% reactive UI scaling above authored CanvasScaler resolution behavior, percentage controls and focused emergency recovery. Add runtime semantic accessibility floors, late-view typography and focus-to-scroll integration. Document migration for custom `IGraphicsSettings` implementations and keep scoped development INI isolation separate from normal settings persistence. (v1.9.0)

- Add independent camera pan and zoom sensitivity settings with neutral defaults, finite 10–300% ranges, Apply/Cancel/default baselines and INI persistence. Preserve existing binding behavior and legacy files without the new keys. (v1.8.0)

### Changed

- Consolidate the sample into WheelContextMenu, PieContextMenu, ListContextMenu and NestedWheelContextMenu, retaining the optional custom-center and custom-presenter examples. Preserve renamed profile GUIDs, remove the redundant single-ring preset, and supply shared authoring sources and reproducible themed widget prefabs. (v1.22.0)

### Fixed

- Consolidate the retained MTK histories and fetched interceptor squash on dev without changing runtime or test code; remove six trailing spaces from MessageBus metadata and retain integration provenance (v1.6.3).

- Reuse authored CanvasGroups for screen input gating and release audio slider bindings when their views are hidden. (v1.33.5)

- Keep the native Submit glyph visible across keyboard and mouse activity, including rebound shortcuts. (v1.33.4)

- Match native hold progress to the displayed binding glyph and retain the Cancel prompt during native input handoffs. (v1.33.3)

- Scope commands to the foreground navigation view, wait for held controls to release during view handoffs, and display progress from native hold bindings in command footers. (v1.33.2)

- Synchronize a settings slider's percentage with its initial thumb position, including when the loaded value already matches the prefab. (v1.33.1)

- Preserve inherited input when a submenu changes presentation and resume asynchronous menu refresh on Unity's main thread. Continue eligible input release handlers in order and restore desired action enablement when input ownership ends. Require Unity's successful terminal status in licensed test runs. (v1.32.4)

- Let VContainer use the application input-service constructor while the gallery retains its own scoped input service. (v1.32.3)

- Size menu option controls to fit their bound glyphs and keep glyph text clear of TMP ellipsis handling. (v1.32.2)

- Match the saved sample's command HUD size and style-button order to the generated and imported gallery. (v1.32.1)

- Center radial artwork, align command prompts, and keep selection on the nearest end when stick aim passes a child arc. Submenus in the gallery retain the selected presentation. (v1.30.0)

- Keep contextual menu controls above overlapping HUD widgets with an optional foreground canvas. Unobscured HUD controls remain clickable. (v1.29.2)

- Keep action names beside the cycle, wedge, and explicit confirmation glyphs in the radial prompt layout. (v1.29.1)

- Enable contextual menu actions from dedicated input maps through shared ownership leases. Restore their prior enablement when the last menu closes and verify that held controller navigation stays fenced until neutral. (v1.27.1)

- Keep gallery PlayMode layout and media regression coverage valid in Unity batch mode. (v1.25.15)

- Route licensed menu CI Unity stages through the pinned consumer's Captain Editor queue. (v1.25.14)

- Keep gallery media coverage aligned with the icon-only NestedWheel defaults. (v1.25.13)

- Use icon-only sectors in the supplied NestedWheel style while retaining selected-action details in its center. (v1.25.12)

- Render the wheel selection indicator as a theme-aware inset outer arc, preserving rectangular Pie and List markers and custom widget ownership. (v1.25.11)

- Give Pie menu titles readable room beside icons and images with wider typed theme defaults and non-overlapping button spacing. Rebuild the supplied profile in place and validate native labels, bounds and paging. (v1.25.10)

- Keep the menu1.25.8 fix note in Unreleased rather than repeating it in historical release sections. (v1.25.9)

- Give routed menu outside clicks one input owner so a submenu-opening press cannot become a native backdrop cancellation on release. Preserve native fallback, supplied widgets and scrolling controls. Reproduce deeper Pie replacement with the saved prefab and real Input System UI module. (v1.25.8)

- Preserve enabled hover feedback for actions activated through the semantic input router. Fence pointer, selection and activation callbacks against presenter replacement, including reused session/context instances. Target selection-reset fixtures by their bound action rather than native control order. (v1.25.7)

- Place radial paging controls above the outer composition, show them only for the focused menu's available pages, and measure complete labels/glyphs. Add shared local-Back suppression, explicit navigation prompt cleanup, stacked secondary rows, and a reusable gallery command HUD with per-binding glyph columns. Preserve theme/profile authoring and all four presentations. (v1.25.6)

- Clear abandoned pointer selections and reset analog selection after a configurable unscaled neutral grace period. Preserve center/auxiliary controls, submenu paths, input ownership and safe hold/release behavior; retain empty selection across availability refreshes and restore concentric ring navigation. Keep runtime binding-identity coverage on the selected center. (v1.25.5)

- Keep confirmation glyphs out of menu items and in the selected action's center, preserving explicit secondary bindings and clearing center ownership with selection. Correct the button-only corner test to sample settled layout while preserving all raycast/semantic assertions. (v1.25.4)

- Reserve measured footer glyph widths as layout minima under compression; keep wide paging keycaps visible at default menu widths and release space on rebinding. Validate the default-width native mesh regression and actual saved-gallery footer. (v1.25.3)

- Let native TMP glyph widths drive default footer layout so wide keyboard caps render, operation labels stay separate and rebinding releases extra space. Verify actual sprite meshes and layout with a focused native regression. (v1.25.2)

- Use native TMP glyph-only binding hints throughout default menu widgets, navigation and the saved gallery while preserving live rebinding and custom widget ownership. Author reusable keyboard, mouse and neutral controller glyph assets with unique, compact atlas names and protect existing sample assets during generation. (v1.25.1)

- Keep independently wired icons and labels visible beneath optional artwork containers, including initially inactive custom prefabs and widget reuse. Continue collapsing empty dedicated artwork leaves. (v1.24.1)

- Avoid invalidating every input prompt when menu routing enables or disables unchanged actions. Preserve synchronous binding, device and context refreshes; verify bulk, overlapping and deferred menu leases plus existing prompt ownership regressions. (v1.21.4)

- Preserve Generic Image glyph fallback after Sprite destruction and refresh native UI materials after glyph atlas rebakes, retaining the accepted native regression fixture alongside hierarchical menus. (v1.21.3)

- Write the generated Unity package manifest as UTF-8 without a byte-order mark, preserving non-ASCII local dependency paths for package resolution. (v1.21.2)

- Give the standalone menu gallery an explicit clearing camera so static UI remains visible when switching presentations. (v1.21.2)

- Hydrate ignored CI dependency directories around tracked candidate files without overwriting them. Recognize directory-only ignore rules, preserve equivalent tracked Git text checkout line endings, and retain raw and canonical digests with private hydration receipts. (v1.21.1)

- Apply the dedicated center theme role to default menu center backgrounds and enlarge the gallery center's description area without reducing text or interaction sizes. (v1.21.1)

- Retain independently acquired Addressables references for repeated assets and overlapping groups; release failed, canceled and unregistered acquisitions. Return menu provider/command/asset continuations to their captured Unity owner before framework state evaluation and cleanup, and reject stale worker notifications after replacement. Observe DI-owned request/canvas lifetime, retain live foreign-action prompt bindings, measure actual radial center/auxiliary bounds, and complete independent owned cleanup when custom widget or presenter lifecycle callbacks throw or reenter. (v1.21.0)

- Resolve authored actions by exact source membership, preserve unrelated PlayerInput components, and retire the execution owner with its root scope so recreation succeeds and competing roots fail closed. (v1.20.4)

- Resolve authored input-action state queries through the owned execution clone while preserving foreign actions, even when action GUIDs match. (v1.20.3)

- Normalize destroyed Unity Sprite wrappers before Image glyph fallback so usable Generic artwork is selected and exhausted lookups return real null. Preserve native TMP atlas presentation independently of its optional Sprite object; cover nine native destruction/compatibility cases in the consuming project. (v1.20.2)

- Refresh active UGUI materials after native input-atlas rebakes so unchanged text and Images recover from Unity's invalidated stencil-material cache. Queue one native material update without polling or forcing layout; verify the reproduced missing-label failure in Dirigible. (v1.20.1)

- Preserve normal text-em caption proportions in new keycap profiles and let standard named keys fit their labels. Keep saved profile dimensions explicit; verify native baked ink at SmallCopy and accessibility scales in Dirigible. (v1.19.1)

- Prefer the selected desktop device's bindings while preserving mixed chords and documented first-eligible composite representatives. Observe foreign binding changes without letting them change an owned player's device. Use valid family artwork, then Generic artwork for the same control, then the original localized name; retain native Image compatibility without borrowing Xbox art for unknown controllers. Verify 189 consuming-project input cases and align the stale VERSION companion with the package version. (v1.18.1)

- Preserve configured keycap color bytes in Linear projects by converting native UGUI/TMP preview vertex RGB before rendering, while retaining alpha and source artwork. Verify exact baked theme pixels and all affected authoring cases in Dirigible. (v1.16.1)

- Keep hydrated graphics settings intact when controls initialize; update bound dropdowns silently while retaining user input and safe rebinding. (v1.10.4)

- Reach semantic accessibility font floors at the viewport-supported scale endpoint, preserving ordinary75–100% typography and existing policy overloads. Reapply for capacity changes while suppressing redundant request-only updates; retain theme/lifecycle refresh and subscription cleanup. Add endpoint and binding regression coverage. (v1.10.3)

- Bind explicitly opted-in non-routed navigation canvases and the async autosave indicator during their owning container setup, including initially dormant UI. Preserve nested/world-space exclusions and existing setup compatibility. Verified through consuming-game lifecycle tests and native menu smoke. (v1.10.2)

- Describe constrained UI scaling in terms of the available UI layout area rather than implying a higher physical resolution necessarily increases logical capacity. Keep requested/effective behavior and configurable viewport policy unchanged. (v1.10.1)

- Keep live UI-scale dragging anchored to the pointer gesture while layout changes, preserve percentage keyboard control, localize captions through existing bindings, and reveal the scale row after deferred layout without moving unrelated settings. (v1.9.1)

- Persist canonical input binding overrides in INI, restore applied bindings on Cancel, and retain confirmed Defaults as the new baseline. Queue applied settings snapshots across overlapping saves; preserve per-action enablement and previous overrides during rebinding and conflict rejection. (v1.8.1)

- Persist confirmed default settings through the existing apply/save path while retaining immediate reset and cancellation baselines. (v1.7.3)

- Keep unpositioned one-shot audio centered and reset spatial playback on every pooled-source checkout; explicit world positions retain 3D playback when enabled. (v1.7.2)

- Isolate pending world-settings JSON and seed across profile transitions and inactive-profile saves. Preserve first-load queued values and settings supplied during new-world profile publication. (v1.7.1)

- Reconcile the enabled-backend bootstrap input fallback, cancellable serializer frame boundaries and quieter graph execution diagnostics with the retained VG logic, game rules and async fault handling. Preserve both reviewed source histories and public APIs (v1.6.2).
- Preserve fault-on-await when Addressables is disabled while clearing bootstrap compiler warnings; verify private serialized graph values during export. (v1.6.1)

### Added

- Add ordered required save preparation before snapshots, owned prepared capture scopes and explicit nested durable writes. Retain admission through temporary-profile capture and clean up on cancellation, wall-clock timeout or session change; preserve legacy saves without required participants. (v1.7.0)

- Add ordered, isolated GameRules, scoped state access, owned event teardown and canonical dialogue routing; preserve legacy interface implementers with default members. (v1.6.0)

- Add value transforms, conditional math, typed Select, and entry-derived event graph subscriptions; apply scoped Vector3 transform operations. (v1.5.0)
- Add typed scoped math and logic graph operations, including Subtract, Divide, Compare, AllTrue and AnyTrue, event graph contexts, and declaration validation. (v1.4.0)
- Shared graph-variable literal syntax supports all seven types with invariant finite numbers, escaped strings, vectors and RGBA colors; document the canonical Dirigible variables contract. (v1.3.0)

### Added

- Durable ES3 save contexts, awaited flush receipts, completion callbacks, and save-before-clone workflow, combined with discarded-local-restore recovery. Both coordinator save entry points retain the session boundary through flush completion and receipt notification (v1.2.0).
- Typed provisional capture participants preserve live controller save bindings across temporary-profile captures; coordinator scopes hold the session boundary and unwind participant scopes in reverse order (v1.2.0).

### Fixed


- Bootstrapper fallback polls the enabled Input System backend safely when keyboard or mouse devices are absent, preserving keyboard and mouse-button readiness and configured action ownership (v1.2.1).
- Sequential ES3 saves wait for a cancellable next-frame boundary after each controller, preserving durable receipts, aborted-batch cleanup and safe retry (v1.2.1).
- Routine graph routing and node execution use Debug; dialogue Information messages, warnings and errors retain their existing levels (v1.2.1).

- Cancelled or failed profile save batches discard cached controller writes before local-session recovery, preserve the original failure, and publish no completed receipt (v1.2.0).

- `InputService` now enables a `Shared` action map and resolves gameplay maps when they use a name other than `Player`; shared Pause takes priority while UI/Player fallbacks remain supported (v1.2.0).

### Changed

- `Bootstrapper` no longer calls `DontDestroyOnLoad`; the target scene loads as Single, so the bootstrapper is disposed with its own scene at the transition (v1.0.2)
- `NavigationSystem`: initial-canvas-shown and view-validation logging raised to Information; cancellation/failure logs now include `initialViewsShown` state and the exception object (v1.0.2)

### Added

- `SaveSystemCoordinator.BeginLocalSessionAfterDiscard()` enables recovery after a failed
  local restore once gameplay ownership is discarded. Complete coordinator save/load
  operations block recovery; severe truncation, global failure and unclassified save
  blocks remain application-sticky. (v1.1.0)
- `QuestObjectiveAddressableLocator` utility to validate Addressables key existence without triggering load errors in EditMode tests (v1.0.1)

### Changed

- Quest objective executors now pre-check asset existence before attempting Addressables load (v1.0.1)
- Objective executors fall back to state-based lookup if asset doesn't exist (for missing or test-synthetic GUIDs) (v1.0.1)
- Refactored duplicate "enqueue all outputs" pattern into helper methods across objective executors (v1.0.1)

### Fixed


- `Bootstrapper`: guard `OnBootstrappedAsync`/`ForceQuit` against running after the Single-mode scene load has already destroyed the bootstrapper object (v1.0.2)
- `GlobalInstaller`: log the destroyed plugin's type name when skipping it during initialization, and warn (not verbose) when `NavigationPlugin` is missing for canvas visibility handling (v1.0.2)
- `Bootstrapper` now uses `DestroyImmediate` in Editor when not playing, preventing stale-handle errors (v1.0.1)
- Quest objective executors no longer fail-load when Addressable keys reference non-existent or synthetic-GUID assets (v1.0.1)
- Null reference exceptions by using optional-chaining and null-coalesce in objective definition access (v1.0.1)
- Negative progress values now clamped to 0 in increment/set objective executors (v1.0.1)

### Added

- Message-bus interception — `GameMessageBroker`/`GlobalAsyncMessageBroker` gain `InterceptPre<T>` / `InterceptPost<T>` / `ResetInterceptors()`, plus `HandlerPriority` (First/Normal/Last bands) and the opt-in `ICancellableMessage`. A pre-op runs before the message reaches the bus and may veto it (`Cancel`); a post-op always runs afterward — including after a cancel and after a throwing subscriber — and can observe cancellation. Bands run ascending and registration order is execution order within a band. Registries are per broker scope, so game and global registrations never cross. A throwing interceptor is attributed to its `owner` and surfaced through `ErrorSystem` (i.e. `ErrorPanel`) rather than swallowed, with recursion closed by error-type suppression plus a reporting-depth guard. **Scope limit:** this intercepts the two static broker façades only — publishes made through an injected or resolved `IPublisher<T>` (e.g. `QuestManager`, `SettingsSystem`) are not intercepted. Cancellable messages must be reference types; this is enforced at registration and at dispatch, not merely documented. Purely additive — no existing call site changes.

- `ProfileMetaData.WorldSettingsJson` — an opaque per-profile string blob for consuming projects to persist their own world/game-creation settings model, threaded through the constructor and `SaveProfile`'s pending-merge exactly like the existing `WorldSeed` field. `IProfileManager.SetWorldSettingsJson(string)` mirrors `SetWorldSeed`'s pending-field + live-metadata-update pattern. MToolKit does not interpret the JSON — it's opaque storage, same contract as the rest of `ProfileMetaData`. Legacy profiles without the field deserialize to an empty string (best-effort persistence).

- `IGraphicsSettings.DisableCrt` / `IGraphicsSettings.DisableBloom` — two effect-agnostic `ReactiveSetting<bool>` graphics settings (default `false` = effect on), surfaced as bound toggles via `GraphicsSettingsInitializer` and persisted through the INI plumbing (`SettingsSystem` load/save + `IniService` populate-defaults). The settings are deliberately effect-agnostic: MToolKit only stores/persists the flags; the consuming project subscribes to the reactive value and performs the actual render-pipeline toggle. Additive — the only implementer is MToolKit's own `GraphicsSettingsModule`, updated here, so no external caller changes.

- `Swatch` — implicit conversion operators to `Color` and `Gradient`, so a swatch feeds a Color/Gradient API directly (e.g. `image.color = swatch`) without a preset or manual unwrap. A Color-typed swatch projects to its flat color (or a flat two-stop gradient); a Gradient-typed swatch samples at t=0 for Color and returns its gradient; a null swatch yields white. Purely additive — no caller changes required.

- `IIniService.Initialization` and `ISettingsSystem.Initialization` — `UniTask` members exposing when the INI / settings load has completed, so consumers can await one shared load. Additive: these are DI service contracts consumed rather than externally implemented (the only implementers are MToolKit's own `SettingsSystem` / `IniService` plus test doubles, all updated here), so this is a minor addition, not an API break.

- `AudioPanelComponent` / `AudioScrollbarComponent` — MonoBehaviours that play UI audio cues (panel open/close, scrollbar movement) through `IAudioService`.

- `ThemePreset.SetStart(asset)` — swaps the wired themed asset at runtime and re-applies, so the new asset becomes the resolve key for future theme changes (active-state feedback, e.g. button tint swaps).

- EditMode + PlayMode test suites: `AudioServiceInitializationTests`, `IniSettingsInitializationTests`, `AudioPanelComponentTests`, `AudioScrollbarComponentTests`, `GlobalMusicManagerTests`.

- `GraphEventRouter` feedback-loop guards. (1) A synchronous routing depth budget (`MaxRouteDepth`, 16): a graph that publishes an event it also subscribes to re-enters `RouteAsync` on the same call chain and previously recursed until the process died (stack overflow / OOM, no managed exception logged). Routing now drops the message with an Error log at the budget and unwinds via `finally`. (2) A per-runner dispatch-rate watchdog (`MaxDispatchesPerWindow` 100/s): a frame-deferred republish loop re-enters at depth 0 every hop and livelocks the main thread instead of overflowing — the watchdog suspends delivery to a runner exceeding the budget for `RateSuspendSeconds` (5s) with one Error log. `TimeProvider` is injectable for deterministic tests. Both shapes observed live from one wildcard content graph: first a hard editor crash (1,139 synchronous iterations), then a livelock (10 MB/min log storm) once the depth guard stopped the crash.

- Runtime theme system (`MToolKit.Theme`). `CurrentTheme` singleton broadcasts the active `Theme` over R3 (`OnThemeUpdated` value stream + `OnThemeChanged` old/new pair) plus a serialized `UnityEvent<Theme, Theme>` for Inspector listeners. A generic `ThemePreset<TAsset>` base binds a themed ScriptableObject to a target component and follows theme changes — resolving the same-Id asset from each new theme, falling back to the wired anchor, with an `overrideTheme` emergency hatch (Odin warning). Concrete presets: `SwatchPreset` (`Graphic` colour), `TypesetPreset` (TMP font / size / style / spacing + optional override material for outlines), `SpacingPreset` (`HorizontalOrVerticalLayoutGroup` padding / gap). `SwatchRegistry` / `TypesetStyleRegistry` / `SpacingRegistry` resolve assets by name-Id; `Theme` aggregates them. Enables light/dark and localization-font theming.

### Changed

- `GameMessageBroker` and `GlobalAsyncMessageBroker` are now façades over a shared `MessageBrokerCore<TScope>`; they were previously the same ~450-line implementation twice, differing only in log strings, one log level, and where the editor-only diagnostic DTOs were declared. Statics on a closed generic are distinct per scope, which reproduces the two-independent-brokers property exactly. **No API change** — every public signature, optional-parameter default, and `#if UNITY_EDITOR` boundary is preserved, as are the per-broker double-init log levels (Global `Verbose`, Game `Warning`) and Serilog source contexts. The one behavioural change is the unregistered-type remediation string, which named a specific consuming project's installer; it is now scope-generic.

- `IniService.LoadAsync` is now a poll-based single-flight (lock + completion flag): the first caller runs the physical load, concurrent callers await a `UniTask.WaitUntil` on a completion flag, and the load error (if any) is rethrown to every caller. Replaces the `LoadCoreAsync().Preserve()` + `AttachExternalCancellation` sharing, which threw `InvalidOperationException: "Already continuation registered, can not await twice"` under concurrent awaiters (`UniTaskCompletionSource`/`AsyncLazy`/`Preserve` are all single-continuation while pending).

- `AudioService` init hardened: `InitializeAsync` is a single-flight that awaits `settingsSystem.Initialization` before building the one-shot pool, wrapped in try/catch so a *faulted* settings init logs a warning and continues instead of leaving the pool unbuilt; `LoadAudioSourcePrefabAsync` / `InitializePool` / `SetMixerVolume` are now `protected virtual` (test seams).

- `SettingsSystem` implements `IDisposable` (disposal guard); `InitializeIniIntegrationAsync` is an awaited `UniTask` (was fire-and-forget `UniTaskVoid`), preserved into the new `Initialization` property.

- `GlobalMusicManager` awaits settings initialization before playing default music, and its crossfade cancellation uses a generation counter to avoid stale-fade races.

- `GlobalMusicManager` drives music loudness reactively from `MasterVolume × MusicVolume` (R3 subscription) at the `AudioSource` as the single authority — replaces a once-computed `playbackTargetVolume` snapshot and the mixer `MusicVolume` param (which the Music group was observed not to honor at runtime). The crossfade reads the live target so a mid-fade change is applied.

- `SubviewButton.targetSubview` is no longer `[Required]`, and `OnClickSetSubview` null-guards a missing target — it logs a warning (Serilog) and returns instead of throwing, so a tab whose subview isn't wired degrades gracefully rather than NRE-ing.

### Fixed


- `GameLoader` scene loading probed the key with `Addressables.LoadResourceLocationsAsync` before calling `LoadSceneAsync`. A manifest scene with no location made Addressables raise `InvalidKeyException` through its own delayed-action pump, which reaches the Unity console as an unhandled *error log* some frames later — during an EditMode run that log lands in whichever unrelated test is executing and fails it (observed poisoning `ES3SaveableTests` from `GameLoaderTests`). The probe returns an empty result instead of logging, so a missing scene now yields one deliberate warning and the same graceful skip.

- `IniService.LoadAsync` always routed non-first callers through `UniTask.WaitUntil`, even when the load had already finished, so `Initialization.Status` read `Pending` for a completed load until the next player-loop tick. Added the already-completed fast path; late callers now return synchronously.

- Boot-time "await twice" fault in the shared INI load faulted `SettingsSystem.Initialization` — a persistent bootstrap singleton, so the fault was cached for the whole session — and, because `AudioService` now awaits it before building its pool while `AudioPlugin` fire-and-forgets init, it silently killed ALL audio. Fixed by the poll-based single-flight above.

- `AudioService.PlayOneShotAsync` NRE (`audioSourcePool` null) when a one-shot fired before init completed or after dispose — now guarded to skip the sound.

- Music mute/volume race — setting Music to 0 only intermittently silenced playback because volume was captured at imperative snapshot moments and split between the `AudioSource` and the (runtime-unreliable) mixer param. The reactive source-volume authority makes `Music = 0` deterministically silent.

- `GraphRunner.HandleMessageAsync` now gates entry nodes on the triggering message: an entry node whose `Parameters` declare a `MessageType` only starts for messages of that exact type, and one declaring a `DomainFilter` only starts for that exact domain. Previously EVERY entry node in a multi-trigger graph fired on ANY subscribed message — trigger A's action chain ran for trigger B's event, which is both wrong and the ignition path for event-graph feedback loops. Entry nodes declaring neither (dialogue starts, legacy quest entries) keep the fire-on-dispatch behavior.

- `NavigationService.PushAsync` now activates the target canvas GameObject before pushing a view. Canvases that sit dormant during gameplay (e.g. the Overlay canvas used for modals) previously stayed inactive, so a modal pushed onto them never rendered. Activation only — never deactivates here, since other canvas types share this path and may be expected to stay active when their stack is empty.

## [1.0.0] - 2026-05-28

First release cut as an annotated git tag and the switchover to strict SemVer 2.0.0.
Earlier versions (0.3.5–0.7.0) shipped through `package.json` without tags under a
pre-1.0 "breaking changes bump the minor" convention; that convention is retired.
Version numbers are now orthogonal to product milestones — a major bump marks an
API break, not a roadmap point.

### Added

- `NavigationSystem.Instance` — static cross-scope accessor to the live `NavigationSystem`, set in `Awake` (with a duplicate-instance guard that keeps the prior instance and warns) and cleared on teardown. Lets game-scope installers forward `IModalService` across sibling-isolated VContainer scopes that share no DI parent chain.
- `TruncationEntry.ReasonBelowFloor` (`"below-floor"`) — canonical reason string for a best-effort load of a stamped save whose version is below the compatibility floor (no version-specific `Migrate` body runs); classified at least `Warning`.

### Changed

- **BREAKING:** `MigrationOutcome.TruncatedFromNewerBuild` renamed to `MigrationOutcome.TruncatedBestEffort`. *Migration:* update references to the new name; it now covers newer-build, below-floor, and shipping-build hash-drift loads.
- **BREAKING:** Removed `ForwardMigrator<T>.AllowsBestEffortNewerBuildLoad`. Per ADR-0016 a stamped save is never refused, so the opt-out no longer exists. *Migration:* delete any override — load-bearing schemas can no longer force `RefusedFatal` on a newer-build or hash-drift load.
- Below-floor loads (`loadedVersion < MinimumSupportedVersion`) now load best-effort (`EnsureContainers` + `Normalize` + re-stamp) with a `below-floor` truncation report instead of returning `RefusedFatal` (ADR-0016). `MinimumSupportedVersion` becomes the validated-transform boundary, not a refusal boundary; the only `RefusedFatal` path left is an unstamped save.
- `TruncationReport.ComputeSeverity` escalates `below-floor` entries to at least `Warning` (alongside `hash-drift-shipping`), since an unmigrated below-floor load is qualitatively stronger than plain version drift even at zero dropped items.
- `Runtime/Persistence/README.md` rewritten around ADR-0016: the compatibility floor documented as a validated-transform boundary, the 7-row load dispatch reflects never-refuse-stamped-saves, and `PolymorphicResolve` notes ES3 missing-type behavior is not yet empirically pinned.

## [0.7.0] - 2026-05-25

### Added

- `Runtime/Persistence/Prewarm/` — pre-load compatibility-check subsystem (ADR-0012 "save prewarm" tier). `ISavePrewarmChecker` / `SavePrewarmChecker` regex-scan the save file's metadata header (no DTO graph hydration, no Unity instantiation) and emit a `SavePrewarmReport` carrying build-version delta, per-domain schema-hash mismatches, and mod-manifest diff. `IContinueGuard` is the main-menu gate that consumes the report and surfaces the user modal; `IModManifestProvider` is the optional adapter for mod-aware games (omit for headless / template scenes). `SchemaHashRegistry.Build(...)` snapshots the current build's hashes once at startup, keyed by DTO type full name (so the checker matches against the save file's per-section `__type` field — robust against DomainKey vs save-section-key naming differences).
- `Runtime/Persistence/Interfaces/IPostLoadHydrator.cs` — `IPostLoadHydrator.HydrateAsync(CancellationToken)` formalizes post-load cross-reference hydration. Hydrators run inside the load scope (after every `ISaveDomainController.LoadAsync` completes, before the truncation reporter is drained) so cross-reference rot reported by handlers merges into the single drained report. Companion `INonMutatingHydrator` marker opts read-only/diagnostic hydrators out of the no-op-hydrator audit reflection guard.
- `Runtime/Persistence/Migration/IForwardMigratorBase.cs` — non-generic surface for `ForwardMigrator<T>` (exposes `Domain`, `CurrentSchemaVersion`, `CurrentSchemaHash`, `SaveDataType`) so infrastructure code (prewarm checker, diagnostics) can enumerate migrators without knowing each `TSaveData`. Generic `IForwardMigrator<TSaveData>` remains the typed surface used by save controllers.
- `TruncationEntry.ReasonRegistryReferenceDropped` / `ReasonLiveReferenceDropped` / `ReasonLiveReferenceDemoted` — canonical reason-prefix constants for the post-load hydrator pipeline. `ReasonLiveReferenceDemoted` carries a severity exemption (data is preserved; only the back-reference is lost), so a demote-only report stays at `Info`.
- `EnumClamp.ClampIntField<TEnum>(int, TEnum)` / `ClampByteField<TEnum>(byte, TEnum)` — storage-typed wrappers for `int`/`byte` fields backed by integer-enums; validates the fallback too so an out-of-range fallback (programmer error) can't silently stamp bad data.
- `SaveSystemCoordinator.IsSaveBlocked` — sticky `ReactiveProperty<bool>` that ratchets to `true` when `LoadAsync` drains a `BlockOverwrite`-severity truncation report. Guards `SaveAsync`, the auto-save loop, manual auto-save, and scene-change save uniformly; one-way (recovery requires app exit) so the save-safety invariant holds even when no presenter is alive.
- `AssetReferenceBase<T>(string guid, string subObjectName)` constructor — sub-asset addressing without requiring a custom subclass per sub-object name.

### Changed

- **BREAKING:** `IModalService.CreateModalView<T>` adds an optional `Action<T> postInit = null` parameter that runs after `Initialize` for subclass-specific setup (e.g., populating a scroll-list body). *Migration:* call sites are source-compatible (default value). External implementers of `IModalService` must add the new parameter to their method signature — a `null`-tolerant body is acceptable when the implementer has no per-subclass setup hook.
- `ForwardMigrator<T>` now implements `IForwardMigratorBase` via explicit interface implementation. Existing subclasses with `protected override string DomainKey => ...` are unaffected — the explicit-interface accessor delegates to `DomainKey`.
- `SaveSystemCoordinator.LoadAsync` now invokes `PostLoadHydrate` INSIDE the load scope so hydrator drops reported via `ITruncationReporter` merge into the single drained report (previously fired after the drain, so hydrator entries went unreported). Sets `IsSaveBlocked = true` BEFORE publishing `SaveTruncatedOnLoadMessage` when severity is `BlockOverwrite`, so any subscriber that reads `IsSaveBlocked` sees the consistent post-block state.
- `TruncationReport.ComputeSeverity` exempts entries whose reason starts with `ReasonLiveReferenceDemoted` from the drop accumulator and the "any non-zero drop" floor — demote preserves data, so a demote-only report stays at `Info`. `IsLoadBearing` still escalates if set on a demote entry (defensive — no current caller sets it).
- `GraphStateSaveController` demotes per-graph "save data contains state for graph X but no runner found" entries from Warning to Debug to avoid drowning the console with one warning per dungeon/dialogue/event graph in the save. The aggregate post-loop summary now escalates to Warning when `missingCount > 0`, preserving the operational signal.
- `ES3GameSaveSystem.LoadAsync` and `SaveSystemCoordinator.LoadAsync` error logs now include `ExType` and the full `ex.ToString()` (inner stack, nested exceptions) instead of just `ex.Message` — load failures inside ES3's reflection-driven deserializer often surface as bare `MissingMethodException`/`SerializationException` whose `Message` alone identifies neither the offending type nor the field.

### Fixed


- `NavigationInstaller.Install(IContainerBuilder builder)` was calling `base.Configure(builder)`, which resolved to `LifetimeScope`'s empty stub instead of this class's override — `INavigationService` and `IModalService` were silently dropped from the parent scope's registrations. Root cause of the `SaveTruncationDialogPresenter` not wiring in dependent game scopes. Now calls `Configure(builder)` directly.

## [0.6.0] - 2026-05-19

### Added

- `Runtime/Persistence/Migration/` — forward-only save migration framework. `ForwardMigrator<T>` stamps schema version + 12-hex SHA-256 hash on save and dispatches version/hash resolution on load via `SchemaHashWalker` (schema graph hash), `ES3MemberEnumerator` (ES3-serialized member walk), `PolymorphicResolve` (abstract ref resolution), and `EnumClamp` (enum drift normalization). All save DTOs flowing through migration must implement `ISchemaStampedSaveData`.
- `ITruncationReporter` / `TruncationReporter` / `TruncationReport` — collect best-effort load truncation entries per load (newer-build loads, hash drift in shipping builds, dropped polymorphic refs). Drained by `SaveSystemCoordinator` after a successful load.
- `SaveTruncatedOnLoadMessage` — broadcast on `GameMessageBroker` when a load completes with truncation entries. Carries `Severity` (`Info` / `Warning` / `BlockOverwrite`) so UI can offer "back out, don't save over this" flows.
- `SaveSystemCoordinator.LastLoadTruncationReport` (pull-mechanism for callers that can't subscribe to the broker message) and `SaveSystemCoordinator.PostLoadHydrate` event (cross-controller post-load hydration; handlers awaited sequentially with isolated per-handler failures).
- `SaveSystemCoordinator.UnregisterLocalController(...)` / `SaveDomainControllerRegistry.UnregisterController(...)` — scene plugins call this on Shutdown so controllers holding scene-scoped Unity refs don't outlive their owning scene.
- `ProfileMetaData.WorldSeed` (serialized `int`) and **BREAKING:** `IProfileManager.SetWorldSeed(int)` — new required interface member. *Migration:* external implementers must add the member; a no-op body is acceptable if your project doesn't use a world seed. Existing save files load with `WorldSeed = 0` (no save migration required).
- `StartupFlowState.PendingScenarioId` (string) — set by the scenario picker before the gameplay scene loads; consumed and cleared by the orchestrator.
- `IntBoundDropdown` optional prev/next button bindings (`prevButton`, `nextButton`, `showNextPrevButtons`).
- `QuestEnums.QuestArchetype.Emergent` (value 5) — for runtime-spawned, storyteller-driven quests.
- `Runtime/VisualGraphs/TROUBLESHOOTING.md` — symptom-indexed guide for quest/graph runtime issues (reentrancy, registration leaks, stale progress, missing subscriptions).

### Changed

- **BREAKING:** `SaveSystemCoordinator(...)` constructor now requires `ITruncationReporter`. *Migration:* DI consumers via `GlobalInstaller` are unaffected (the installer now registers `TruncationReporter` and wires it into the factory). Direct constructor callers must pass `new TruncationReporter(...)` or `NullTruncationReporter.Instance`.
- `SaveSystemCoordinator.LoadAsync` is serialized via a private `SemaphoreSlim(1, 1)` so overlapping callers don't corrupt the truncation reporter's load scope. On success the coordinator drains the reporter, publishes `SaveTruncatedOnLoadMessage` when entries exist, and invokes `PostLoadHydrate` handlers.
- `ES3GameSaveSystem.SaveAsync` instruments per-controller timing (Warning above 100ms, Debug below) and the ES3 cache flush separately at Information, so total wall-clock cost is attributable.
- `QuestObjectiveIncrementNodeExecutor` / `QuestObjectiveSetNodeExecutor` use `objectiveDef.RequiredProgress` when initializing new progress, replacing the placeholder `Required = 1` that caused single-event objectives to read as complete on the first matching event.
- `VisualGraphPlugin.OnShutdown` unregisters its `GraphStateSaveController` from `SaveSystemCoordinator`, preventing stale controllers from leaking across scene transitions.
- `GuidScriptableObject` — `Guid`, `Timestamp`, and `DisplayName` setters relaxed from `protected` to public so tooling can set them without subclassing.
- Logging verbosity demoted (`Debug` → `Verbose`) across `Bootstrapper`, `ErrorSystemPlugin`, `InputRebinderPlugin`, `SettingsPlugin`, and `ES3GameSavePlugin`, continuing the verbosity-reduction theme from 0.5.0.
- `Runtime/VisualGraphs/VISUAL_GRAPHS_ROADMAP.md` adds a "Related Plans (External Consumers)" section pointing at dirigible2D's parity plan.
- `.gitignore` excludes Windows-reserved filenames `CON` / `CON.meta`.

### Fixed


- `GraphRunner.HandleMessageAsync` — per-dispatch reentrancy guard (`HashSet<string> executedThisDispatch`) prevents nodes wired into authoring-time feedback edges (e.g. `Check → Increment → Check` for re-evaluate-after-increment) from executing N times on a single message. Quest objective progress now increments by 1 per matching event as intended. `MaxExecutionSteps` (256) remains as the runaway safety net.
