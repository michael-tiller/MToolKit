# Reader and recording demonstrations

The same Knowledge entry can be opened using `IKnowledgeNavigationService.OpenEntryAsync` for continuous review or `IKnowledgeReaderService.OpenReaderAsync` for a paginated reading experience. Supply an optional stable section ID to begin at a particular visible section. A locked or undiscovered entry remains governed by the usual visibility rules.

Collect the Workshop Journal, read the pages, then close it and locate it in the collection. The host calls discovery and presentation independently. Save and restore the existing Workshop scope to retain collection progress.

Collect the Foundry Keeper’s Recording and open it from the Workshop collection. Its transcript remains accessible during loading or playback. The play control alternates between Play, Pause, and Resume. Stop and five-second seek controls are independently focusable when supported by the clip. The demonstration also contains a short original bench diagram and an intentionally unavailable reel. Leave the entry or close Knowledge to stop its audio and video.

Present **Before the First Cut** as a popup or sequence. Skip or dismiss immediately, advance and go back in a sequence, then manually replay it or open the same entry in the browser. The informational view does not mark a document read, reveal content, or write tutorial history. The ordinary browser provides the optional explicit read action.

The sample audio uses an original script voiced by Windows speech synthesis. The silent WebM diagram is an original synthetic clip. Video depends on an available Unity platform decoder. A clip that cannot load or prepare retains its written alternative. Unity’s one-shot sound service remains suitable for ordinary UI cues, while recording controls use local AudioSource transport through the existing asset loader and optional host AudioMixerGroup routing.
