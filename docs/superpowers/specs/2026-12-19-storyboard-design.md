# Storyboard widget: design (superseded)

> **Superseded on 2026-12-19 by DEC-084 and DEC-085 (owner).** NeuRail has no Storyboard widget: users write storyboards
> outside NeuRail with an AI assistant, in one grammar read by one parser, and the Presentation, Doodle Video and Audio
> Narration widgets build from them. See `docs/superpowers/specs/2026-12-19-media-widgets-design.md` and
> `docs/iteration/iteration_3_2026-12-19.md`. Kept as history; its user help page was removed. What carries over: no
> Review step (now DEC-087), output widgets own presentation (templates, voices, music).

Owner-approved on 2026-12-19 (DEC-083). Supersedes the Storyboard, Review and partial re-run rows of M13 in `docs/ROADMAP.md`
and `docs/WIDGET_CATALOG.md`.

## Intent
One general-purpose Storyboard widget turns content into an ordered list of scenes for one kind of output. NeuRail's
core ships the skills, tuned for the best result per output type, so users get good results without writing system
prompts.

## Goals
- One widget, five core skills, one storyboard per output type.
- Users only link inputs and (rarely) change the skill; nothing is typed on the card.
- Scenes trace back to their Source and Guide passages.
- Output widgets (Document Writer, audio generator, video generator) render a storyboard without re-interpreting it.

## Non-goals
- A Review or Human Review step, or partial re-run from an editor. Users improve results by changing inputs and
  running again; result caching re-does only what changed.
- Templates, title styling, fonts, voices, music, resolution or subtitles in the storyboard. Output widgets own them.
- A story-type setting (explain, teach, persuade, report, tell a story). The Prompt covers it for now.

## Anti-goals
- Invented facts, characters or numbers that are not in the inputs.
- Charts with numbers retyped by the model. A chart spec names Source columns; the renderer reads the data.
- Extra work for the user when making several outputs from the same content.

## Approaches considered
| Approach | Trade-off | Outcome |
|---|---|---|
| A. One shared, layered storyboard (Core, Document, Script, Visual layers) feeding every output | Cheaper, one run; but every scene must suit a page and a screen, and the skills' scenes differ too much | Dropped |
| B. One storyboard per output type, one skill each | Best result per output; two runs for two outputs, made cheap by shared indexing and a one-click second storyboard | **Chosen** |

## Design
**Inputs (ports, all linked):**
- **Source** (required): the data. From Data Source, Data Table or Text. Facts come from here.
- **Guide** (optional, recommended): what to make. Text, or a Word document from a Document Store: a requirement, or
  the content laid out (a slide-by-slide outline, a video script).
- **Prompt** (optional, recommended): extra context from a Prompt widget: audience, length, tone, focus, exclusions.

**Setting:** **Skill**, single choice. Auto-picked from the linked output widget; the user can change it when an output
accepts several (a video generator takes Simple Video, Doodle or Cinematic).

**Output:** Storyboard: ordered scenes in the skill's shape.

| Skill | One scene is | Scene holds | Feeds |
|---|---|---|---|
| Documentation | a slide or section | title, bullets or body, chart spec bound to Source columns, speaker notes | Document Writer |
| Narration | a titled passage | title, paragraphs, optional speaker | audio generator |
| Simple Video | a segment | narration, host, what is on screen | video generator |
| Doodle | one idea | narration, what to draw, reveal order | doodle and video generators |
| Cinematic | a shot | background and setting, characters present, action, dialogue, camera, mood | video generator |

Every scene also has an order, a title and references to the Source and Guide passages it used. The three video
skills also output a cast and setting sheet so characters, places and style stay consistent.

**Guide rule:** a Guide written for the same type is followed exactly (a 12-slide outline gives 12 slides in order).
A Guide written for another type is a reference: content is kept, dialogue becomes prose, staging (background,
camera, music, sound) is dropped.

**Precedence:** the Guide sets structure, the Source supplies facts, the Prompt adjusts tone and focus. Conflicts
(for example a chart the Source cannot support) are flagged in the Step Inspector, never guessed.

**Several outputs:** an "Add storyboard for another output" action on the card adds a second Storyboard pre-linked
to the same Source, Guide and Prompt. The Source is indexed once and shared; caching avoids repeat work.

**Skills as core packs:** each skill is a versioned pack (instructions, references, output schema, examples, checks;
`WIDGET_CATALOG.md` § Skills) shipped in `NeuRail.Core`, with its output validated against its schema (one repair
retry).

## Left to the builder
- The exact field schema per skill and how packs are stored and versioned in Core.
- How "auto-pick from the linked output" works when nothing is linked yet (default skill).
- Already settled for M13 (ROADMAP): Repeat Until stays as a general flowchart shape; Slide Builder is folded into
  Document Writer (.pptx on a template); demo = a slide-outline Guide and a Source folder become a 10-slide deck,
  saved to a read-and-add store.

## Ideas raised, not decided
Length from a time budget (about 150 spoken words a minute); a faithfulness default per skill; Storyboard export and
import as JSON or Markdown for hand edits; two-pass storyboarding for long sources; more skills (short vertical clips,
comic panels, course series, branching training, data stories); multi-language output; captions and audio
description; a cost estimate before the run; the Ontology glossary for consistent terms; a likeness and copyright
warning for Cinematic.
