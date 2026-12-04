# Portable Knowledge source schema 1

A source is UTF-8 Markdown with flat metadata at its start. The optional BOM is permitted. The opening and closing metadata delimiters are each exactly `---` on their own lines. A metadata line consists of a case-sensitive key, colon and scalar value. Blank lines are allowed. Values have surrounding whitespace trimmed, and title values may contain Unicode and colons. Duplicate and unknown keys are errors. There is no implicit scalar casting, escaping, comment syntax or nested metadata.

```markdown
---
schema: 1
id: materials.iron
type: encyclopedia
title: Iron
category: materials/metals
tags: metal, craftable
visibility: public
locale: en-US
compose: supplement
---

Iron has long been traded along the river.

:::knowledge provenance markdown
## Provenance

Early settlements traded cast iron at seasonal markets.

:::knowledge equipment reference equipment.hammer
```

| Key | Contract |
| --- | --- |
| `schema` | Required. The sole supported value is `1`. Other versions fail with a diagnostic. |
| `id` | Required stable entry ID. One or more dot-separated tokens. Renaming a file has no effect on the ID. Renaming an ID requires migrating references and save data. |
| `type` | Required token. Suggested values include `document`, `encyclopedia`, `book`, `audio-log`, and `informational-tutorial`. |
| `title` | Required nonempty display string. |
| `summary` | Optional short, localized description indexed by search. |
| `category` | Required and hierarchical. One or more slash-separated tokens. |
| `tags` | Optional comma-separated tokens with whitespace around each item permitted. Empty and repeated items are invalid. |
| `visibility` | Required. `public`, `hidden`, or `placeholder`. |
| `locale` | Optional BCP 47-shaped locale key. Use a 2–8 letter ASCII language and optional hyphen-separated, 1–8 character ASCII alphanumeric subtags. Fallback and variant selection belong to tooling and adapters. Phase 1 loads one selected variant per entry. |
| `compose` | Optional. Omit for a standalone authored entry. Use `supplement` for an explicit overlay on a generated owner with the same ID, type, category and visibility. |

A token starts with an ASCII lowercase letter or digit and permits ASCII lowercase letters, digits and internal hyphens. Keys and IDs use ordinal comparisons. Future engines must preserve the same spelling and casing. Category ancestors are segment-based. In particular, `materials/metals` and `materials/metalsmithing` are siblings.

## Sections and references

Markdown before the first directive is an implicit `markdown` section with ID `body` if it has content. Each directive starts a section and consumes lines up to the next directive or end of file. The directive begins in column one outside top-level Markdown fenced code.

```text
:::knowledge <section-id> <kind> [resource]
:::knowledge-locked <section-id> <kind> [resource]
```

The locked form requires explicit section revelation. Reading the entry leaves the lock in place. Links to a locked anchor remain unavailable until it is revealed.

Section IDs are explicit tokens unique within an entry and remain stable across translation and heading edits. A `markdown` section carries normal Markdown. A `reference` section takes an entry ID or an entry ID plus `#section-id` as resource, with a blank body. Catalog validation resolves both endpoints and checks that a named section exists and is independently renderable. The visible target supplies the label. Rendering internal navigation through these sections lets the registry withhold inaccessible references. Regular Markdown can link to external material according to host renderer policy.

A `media` section takes a logical image key and may carry a caption. The `audio` and `video` kinds use logical media keys for playback. Their Markdown bodies are transcripts or descriptions available independently of playback, including when the key is omitted in schema 1 content. The kind determines the asset type, and keys can vary by locale. A resource key can have slash-separated segments. Each segment starts with an ASCII letter or digit and allows ASCII letters, digits, dots, underscores and hyphens.

In the Unity browser's continuous reading mode, a visible `media` section with ID `cover` appears above the summary and supplies the representative image. Its stable section anchor remains available. Other media sections and Markdown inline images retain their authored positions. A gated cover follows normal section visibility.

A `dynamic` section uses the resource position for a registered resolver key. Its optional body contains one `key=value` pair per nonempty line, with unique token keys. The resolver validates its allowed parameters. Use a `reference` section or the presentation's visibility-aware target lookup for links. No source directive executes arbitrary code.

The `properties` kind uses one `label | value` row per property. An optional third cell supplies the unit. An optional fourth cell links to an entry or an entry and section such as `materials.iron#provenance`. A blank unit is permitted when the reference is the fourth cell. This applies to descriptive properties and read-only projections. Mechanical data stays with gameplay.

The `table` kind uses a pipe-separated header, an optional divider row, and equally wide data rows. A Unity presentation can render these as columns or as stacked values labelled by the header. The shared parser reports malformed rows. Existing two-cell properties, portable source schema 1 and JSON package v1 remain supported.

Parser failures report source path and one-based line. Line endings normalize to LF. Blank framing lines around a section are trimmed. Normal Markdown inside top-level code fences remains literal. Catalog validation rejects collisions, unresolved relationship endpoints, unknown references, and missing anchor targets.

## Format rationale and runtime packages

JSON front matter is straightforward to share across engines but burdens the common authoring path with braces, escaped display text and quoting. General YAML is familiar in Markdown but includes implicit typing, anchors and nested constructs that would require an additional parser dependency. Schema 1's small scalar grammar is readable and allows precise line diagnostics across engines. Its deliberately small surface keeps the format stable as structured section payloads evolve.

Source Markdown is where authors edit text, localization and content keys. Compile it to one UTF-8 JSON package with the following v1 fields.

| Object | Fields |
| --- | --- |
| Package | `version` (integer 1), `entries` (array). |
| Entry contribution | `id`, `kind` (authored or supplement), relative `source`, `type`, `title`, optional `summary`, `category`, `visibility`, optional `locale`, `tags` (array), `sections` (array). |
| Section | `id`, `kind`, `content`, optional `resource`, optional reference `target` and `anchor`, optional `requiresDiscovery`. |

The compiler orders entries by ID and locale and tags ordinally. Section order follows the source. References may resolve against generated providers at catalog construction. The package carries authored contributions, while gameplay providers supply generated entries and relationship triples. The wire uses portable keys and no CLR type names.

An entry can have one document per locale. Variants share type, category, visibility, tags, ownership and ordered section IDs and kinds, including section gates and reference targets. Text and media keys can vary. Resolution tries the exact locale, parents, the configured fallback and its parents, then the neutral document. Supply a neutral or fallback document for catalogs that must load in other languages.
