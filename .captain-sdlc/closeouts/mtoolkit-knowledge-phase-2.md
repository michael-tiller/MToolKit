# MToolKit Knowledge Phase 2 closeout

## Delivery

- Branch `captain/mtoolkit-knowledge-phase-1`, based on canonical MToolKit dev at `5beae8d3a189c3ab8a1b3bd1a306b4c88d13214c`. Phase 1 and Phase 2 source are retained together on this task branch. The [source manifest](../../artifacts/active/results/knowledge-phase2/source-sha256.txt) identifies the verified source before commit version bookkeeping.
- Criteria 1–8. Preserved the standalone Core and integrated the optional VContainer runtime, consolidated portable JSON, locale selection and labels, MessagePipe, and ES3 progress with profile and save-slot separation. The authored catalog supports stable IDs and gated sections. Gameplay providers remain authoritative on mechanical data.
- Criteria 9–14. Added the optional browser, contextual routes, category and search pagination, extensible mixed-content rendering, a synthetic gameplay provider, and the Knowledge Workshop sample. The sample uses actual MToolKit Navigation and the ES3 save coordinator. Its [setup guide](../../Documentation~/Knowledge/Unity.md) describes the normal integration and demo entry point.
- Criteria 15 and 18. Updated the [existing roadmap](../../Documentation~/Knowledge/Roadmap.md) with the downstream Tutorial contracts and deferred acceptance criteria. The developer preview is an isolated copy of MToolKit.Sandbox at `dcdb882` with its installed Unity 6000.3.10f1 project configuration and dependencies. The copy excluded stale sandbox-local tests that target older framework interfaces. MToolKit package tests, the actual package sources and the original sandbox and consuming games were preserved.

## Verification

| Check | Result |
| --- | --- |
| Phase 1 baseline | .NET 8 Release, 42 passed. [TRX](../../artifacts/active/results/knowledge-phase2/baseline.trx) |
| Portable suite | .NET SDK 8.0.412, Core targets .NET Standard 2.1, 70 passed. Includes compatibility, deterministic package data, malformed content, locale fallback, progress, composition, visibility and all benchmark sizes. [TRX](../../artifacts/active/results/knowledge-phase2/portable.trx) |
| Unity EditMode | Unity 6000.3.10f1, 90 passed. Includes 82 Knowledge tests and eight affected MToolKit persistence tests. Batched ES3 and profile/slot isolation passed after correcting save field serialization and the object envelope load path. [XML](../../artifacts/active/results/knowledge-phase2/editmode.xml) |
| Unity PlayMode | Two passed. Native Navigation and EventSystem journey, Back/Forward and original selection recovery, missing entry/media, compact chrome, and UI instance bounds at three catalog sizes. [XML](../../artifacts/active/results/knowledge-phase2/playmode.xml) |
| Running Workshop | Verified index, category, search, mixed-content equipment, relation traversal, collection anonymity, lore discovery, read and reveal, ES3 save/reset/restore, 200% text, contextual opening and focus restoration, and synthetic gamepad focus. [Game View captures](../../artifacts/active/results/knowledge-phase2/visuals.md) |
| Touch | The isolated Unity raycast reached the intended Workshop button. The synthetic touchscreen press did not reach the Input System. End-to-end touch and physical-device acceptance remain unresolved. [Diagnostic](../../artifacts/active/results/knowledge-phase2/touch-diagnostic.txt) |
| Source and integration | Scoped paths, package and assembly JSON, project XML, Unity GUID companions, documentation links and whitespace checked. The edited sample compiled and ran in the Unity Editor. Standalone Unity player performance, remote CI and a published release remain unverified. |

## Performance

Windows 11, AMD Ryzen 7 7800X3D, 64 GiB RAM. The portable benchmark used .NET 8 Release. The Editor runs used Unity 6000.3.10f1. Every fifth generated entry matched the search, one in ten entries started hidden, and each entry had a small plain Markdown section. Search is the mean of 40 warmed lookups returning at most 24 entries. Discovery times one hidden entry becoming visible. Allocations are current-thread .NET measurements. The PlayMode opening measurement includes applying the route and forcing Canvas layout on a separate 100%-matching fixture with short entries.

| Entries | .NET register | .NET index | .NET search | .NET bytes/search | .NET discovery | Editor register | Editor index | Editor search | Editor discovery | Unity entry opening | Active UI objects |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 | 0.287 ms | 0.139 ms | 0.012 ms | 1,384 | 0.007 ms | 0.644 ms | 0.854 ms | 0.052 ms | 0.015 ms | 3.594 ms | 77 |
| 1,000 | 3.357 ms | 1.185 ms | 0.134 ms | 5,712 | 0.007 ms | 3.036 ms | 3.996 ms | 0.548 ms | 0.020 ms | 3.211 ms | 77 |
| 10,000 | 38.984 ms | 48.341 ms | 0.622 ms | 34,456 | 0.023 ms | 77.992 ms | 239.780 ms | 9.986 ms | 0.026 ms | 3.189 ms | 77 |

Every measured Unity results page contained 24 result rows. Allocations and timings depend on the match distribution, markup length, media, and hardware. These synthetic cases establish a baseline.

## Remaining acceptance and limitations

- Complete touch acceptance with a physical touch device or a Unity harness that delivers touch events to the active UI module. Controller evidence uses a simulated Unity Input System Gamepad. The Workshop was captured at 1920×1080 with an in-view 200% text check. Small physical displays, other supported Unity versions and host theme or glyph configurations need their own review.
- The compiled authored text stays resident for indexing. Media is requested on demand. Chunked bodies, advanced search, rich media playback, paginated specialty books and the tutorial runtime remain roadmap items.
- The isolated Editor emitted an exception from Unity Search indexing while opening the preview. The Workshop ran and produced the listed captures. Keep that Editor startup issue separate from the verified package scenarios.
- Michael authorized committing and pushing this worktree branch. Phase 3 stays a separate task.
