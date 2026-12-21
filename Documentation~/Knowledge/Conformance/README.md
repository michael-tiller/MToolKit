# Portable conformance fixture

Use the files in `sources` as one compilation input. The canonical UTF-8 output is `package.v1.json`. The `inventory.json` snapshot declares the generated ore owner, one directed relationship and the six logical media keys. It contains no mechanical values.

An independent runtime should observe the following results.

| Check | Expected behavior |
| --- | --- |
| Stable identifiers | Accept `lore.journal`, `materials.ore` and `special.river-ore`. Reject `Lore.journal`, `lore..journal`, `lore/notes` and `lore.ore-`. |
| Source metadata and sections | Preserve declaration order. Initial prose becomes section `body`. The journal has `atlas`, `recording`, `demonstration`, `stats`, `notes` and `origin`. Section `notes` is gated. |
| Locale selection | Requested `fr-CA` with `en` fallback selects French. A request for `es` falls back to English. Both runs use the neutral ore supplement. |
| Composition | Join the ore supplement to a generated `materials.ore` owner with matching type, category and visibility and a `properties` anchor. The final title is `River ore` and the section order is `body` then `properties`. |
| Media | `atlas` is an image, `recording` is audio and `demonstration` is video. French uses keys ending in `-fr`. The audio section body remains readable when the asset is unavailable. |
| Resolver declaration | The `stats` section refers to the `museum.stats` resolver with one parameter `sample=ore`. A game chooses the resolver implementation. |
| Relationship identity | The single directed triple is `(lore.journal, describes, materials.ore)`. Queries traverse that triple in either direction. No synthetic reverse edge is required. |
| Visibility | Before discovery, the journal is `Undiscovered`. Its content and related edges are unavailable. The collection can expose one anonymous outstanding item when the host permits that count. |
| Discovery and read state | Discovering the journal exposes the journal and its outgoing edge, while the ore gains an incoming edge. Read state leaves the `notes` section gated. Explicitly revealing `notes` exposes that section. |
| Coverage | Inventory validation succeeds. The neutral ore supplement produces missing-translation warnings for `en` and `fr`, since coverage counts explicit translations separately from runtime fallback. |
| Compiled JSON | Preserve version 1, deployment-relative source paths and logical resource keys. On canonical reserialization, retain entry order by ordinal ID and locale and section order from source. |

A native Unreal implementation can reproduce those data and visibility rules using its own player-state ownership, asset registry, audio and UI. The fixture provides the same interchange data to either engine.
