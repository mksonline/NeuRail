# Presentation, Doodle Video and Audio Narration widgets: agent and developer spec

- **Status:** owner's spec, copied from the claude.ai doc "Presentation, doodle video and audio narration widgets — input and
  storyboard specification" (tab *Agent and developer spec*), 2026-12-19. Planned as M13.1–M13.3 of
  `docs/iteration/iteration_3_2026-12-19.md`. User-facing version: `docs/help/media-widgets.md`.
- **Decisions:** DEC-084 (no Storyboard widget), DEC-085 (storyboards written outside NeuRail, one grammar), DEC-086 (deck
  package and the `deck` data type), DEC-087 (no built-in review step), all Proposed.
- **Where NeuRail differs or fills gaps:** `docs/superpowers/plans/2026-12-19-m13.1-plan.md` §12 lists the gaps found in
  review and the proposed answers; once the owner approves them, they are applied here. Port type names below are the
  spec's placeholders; the plan §4 maps them to NeuRail's data types and properties.
- **NeuRail additions:** draft and final runs with sampling (DEC-089, `docs/superpowers/specs/2026-12-19-draft-and-final-runs-design.md`):
  each widget below has a plan stage, shared by drafts and finals, and a render stage with a draft profile.

This spec defines what the Presentation, Doodle Video and Audio Narration widgets accept, how their agents fill gaps, and what passes between them. It is written for skill authors, widget developers and the agents themselves; the user guide (`docs/help/media-widgets.md`) is the user-facing version of the same rules.

Three principles hold across all three widgets:

- **The storyboard and the data are the truth.** Agents never invent numbers, names or facts. Where something is missing, they infer structure and wording, never content.
- **Infer, then flag.** Every inference that could change meaning (a column guessed, a join assumed, a chart type chosen) is logged as a warning in the Step Inspector with the choice made.
- **No built-in review step.** Users improve output by changing inputs and re-running; each widget re-does only what changed.

## Widget contracts

Each widget has linked inputs (ports), settings on its card, and outputs. Port type names below are placeholders for NeuRail’s port data types.

**Presentation widget**

| Name | Kind | Type | Required | Default |
|---|---|---|---|---|
| data | Input port, many | Excel (.xlsx, .xlsm) or CSV file | Yes | – |
| storyboard | Input port | Word (.docx) or text file | Yes | – |
| template | Input port | .potx or .pptx | No | Built-in clean corporate style |
| images | Input port, many | PNG, JPG, SVG | No | Images pasted in the storyboard |
| logo | Setting | Image | No | None |
| deck | Output | .pptx with speaker notes | – | – |
| deckPackage | Output | Deck package (see Hand-off contracts) | – | – |
| handout | Output | PDF, slides with notes | – | Generated with the deck |

**Doodle Video widget**

| Name | Kind | Type | Required | Default |
|---|---|---|---|---|
| deck | Input port | Deck package, or .pptx with speaker notes | Yes | – |
| videoStoryboard | Input port | Word or text file | No | None |
| music | Input port | MP3, WAV, M4A | No | None |
| voice | Setting | male, female | Yes | – |
| captions | Setting | on, off | No | on |
| targetMinutes | Setting | Number | No | Natural pace |
| video | Output | MP4, 16:9, 1920×1080, 30 fps | – | – |
| captionsFile | Output | SRT | – | When captions are on |
| renderPlan | Output | Video storyboard JSON (see Hand-off contracts) | – | – |

**Audio Narration widget**

| Name | Kind | Type | Required | Default |
|---|---|---|---|---|
| input | Input port | Deck package, or PDF, DOCX, PPTX, TXT, MD, HTML | Yes | – |
| narrationNotes | Input port | Text file | No | None |
| music | Input port | MP3, WAV, M4A | No | None |
| voice | Setting | male, female | Yes | – |
| mode | Setting | asWritten, narrated, summary | No | narrated |
| range | Setting | Text, for example “pages:1-10”, “slides:3-6” | No | All |
| targetMinutes | Setting | Number | No | Natural pace |
| transcript | Setting | on, off | No | off |
| audio | Output | MP3, 44.1 kHz, 128 kbps, with ID3 tags and chapters | – | – |
| transcriptFile | Output | Text or Markdown | – | When transcript is on |

A plain .pptx linked into Doodle Video or Audio Narration (not from the Presentation widget) is converted to a deck package first: speaker notes are parsed with the storyboard grammar, and slides are rendered to images.

## Storyboard grammar

All three storyboards (presentation, video, narration notes) share one line-based grammar, so one parser serves every widget. It is forgiving by design: non-technical users write it by hand or with an AI assistant.

```
storyboard     = header? sources? images? block*
header         = ("PRESENTATION" | "VIDEO" | "NARRATION") NL field*
sources        = "SOURCES" NL (alias "=" filename NL)+
images         = "IMAGES" NL (alias "=" filename NL)+
block          = slide | scene
slide          = "SLIDE" INT (dash title)? NL field* notes? video?
scene          = "SCENE" ("after" | "before") "SLIDE" INT (dash title)? NL field*
notes          = "NOTES:" NL (say | beat+)
beat           = "BEAT" INT NL ("ON:" elementRef NL)? say field*
say            = "SAY:" text
video          = "VIDEO:" NL field*
field          = LABEL ":" text           ; text continues until the next LABEL line
dataRef        = alias " › " sheet ":" column ("," column)*
column         = header (" › " subheader)*
elementRef     = "title" | "chart" INT? (" › " category)? | "point" INT
               | alias | "box › " label | "arrow › " label " → " label
```

**Parsing rules**

- Labels are matched case-insensitively; `>` is accepted for `›` and `->` for `→`.
- A field's text runs onto following lines until the next label, BEAT, SLIDE or SCENE line.
- In a Word storyboard, headings, bold and bullets are ignored for structure; only labels count. A pasted image belongs to the slide block it sits in, and its caption is its alias.
- `CONTENT` lines starting with `-` are bullets; indented ones are sub-bullets.
- An unknown label is kept as free text for the agent to read as context, with a warning.
- A slide with no `NOTES` gets agent-written notes (see Presentation inference rules).
- Slide numbers set the order. Gaps or duplicates are warnings; the parser keeps document order.
- `OPEN ITEMS` left over from the AI assistant's draft are errors: the run stops until they are removed.

## Presentation inference rules

**Reading workbooks**

- **Headers.** Detect the header block per sheet. Multi-row headers are flattened by carrying each merged parent across its span: `Revenue` over `Actual` and `Target` becomes `Revenue › Actual` and `Revenue › Target`.
- **Formulas.** Read the cached (calculated) values, never the formula text. If a formula cell has no cached value, recalculate the workbook headlessly (for example LibreOffice). If a value is still missing, typically a link to another workbook, stop with an error that names the sheet and cell.
- **Tables and named ranges.** When a DATA line names an Excel Table or named range, use its bounds instead of scanning the sheet.
- **Types.** Take dates, currency and percentages from the cell number formats, not from guessing at text.
- **Totals and blanks.** Rows labelled Total, Subtotal or Grand total are excluded from aggregation, with a warning. Fully blank rows end a table.
- **Column matching.** Exact match first, then case- and spacing-insensitive, then closest match. A closest match is always a warning; no reasonable match is an error listing the sheet’s real headers.

**Combining sources**

- A chart that uses two sources needs MATCH ON. Without it, the agent may infer a shared column only if exactly one header appears in both; that is a warning.
- Normalize keys before joining: trim, case-fold, and align obvious formats (“Q3”, “Q3 2026”). Report unmatched keys and counts.
- Aggregate each source to the key’s level before joining, so one-to-many rows never double-count.

**Aggregation defaults**

- Amounts and counts are summed. Identifiers are counted.
- Rates, percentages and averages are never summed. Recompute them from numerator and denominator when both exist; otherwise use a weighted average and warn.

**Choosing a chart when CHART does not say**

| Data shape | Chart |
|---|---|
| One measure over time | Line (more than 8 periods) or column |
| One measure across categories | Bar, sorted by value |
| Parts of a whole, up to 6 parts | Pie or donut; above 6, bar with the rest as Other |
| Two measures compared per category (actual vs target) | Clustered bar |
| Change from one total to another | Waterfall |
| Two dimensions and one measure | Pivot table |

**Building charts and tables**

- Use native PowerPoint charts with their data embedded, so users can edit them.
- The slide headline states the key message (an action title), not the chart’s topic.
- Highlight what the key message names (the Q3 bar, the Integration row) with the template’s accent colour; everything else stays neutral.
- Bar and column axes start at zero. Numbers use one format per chart ($1.2M, 15%).
- PowerPoint has no pivot object: pivots are computed by the agent and placed as a native table with totals. Above 8 rows or 6 columns, show the top rows and move the full table to an appendix slide, with a warning.

**Layout and text**

- Map LAYOUT to the template’s slide layouts by name; when no layout matches, use the closest one and warn.
- Limits: headline 12 words, up to 5 bullets of up to 12 words each. Longer text is shortened, never shrunk below the template’s font sizes. Shortening is a warning showing the original.

**Images and diagrams**

- Keep: place as given, cropped to fit without stretching.
- Redraw and SIMPLIFY: read the image’s boxes, labels and arrows, group detail to the requested box count, and rebuild it with native shapes, using the image’s own labels. Every label referenced by an ON line must exist in the rebuilt diagram.

**Speaker notes**

- SAY text is kept; the agent only fixes typos.
- Missing notes are written at 40–80 words from the key message, content and computed figures, in the header’s tone. Every number comes from the data.
- Each note is stored twice in the deck package: the display text (“$1.2M”) and the spoken text (“1.2 million dollars”).
- Each beat becomes one click animation (appear or fade) on the element it points at.

## Doodle Video inference rules

**Building the scene list**

- One scene per slide, in slide order, plus the video storyboard’s Intro, Outro and SCENE blocks at their stated positions. Slides marked Skip in video are dropped.
- Instructions merge in this order, first wins: video storyboard, VIDEO hints from the presentation storyboard, speaker notes and beats, agent choices.

**Splitting a scene into beats**

- Explicit BEAT blocks are used as written.
- A scene with a single SAY is split into sentences. Each sentence is matched to the slide element it talks about, in reading order: title, then content points or chart, then images. A sentence that matches nothing keeps the previous element on screen.
- Aim for 3–7 drawn elements per scene. More than that makes the canvas unreadable; extra elements are grouped and the grouping is logged.

**Timing: audio first**

- Generate the voice for each beat, measure its length, then time that beat’s drawing to fit inside it: drawing takes about 70% of the beat, and the finished drawing holds for the rest.
- Leave 0.3 s between beats and 0.8 s between scenes, plus any Pause or Hold instruction.
- HIGHLIGHT words are underlined or circled at the moment they are spoken, using the voice engine’s word timings.
- With a target length, adjust the speaking rate by up to 10% either way. Never cut or rewrite SAY text to fit: if the target is still missed, warn with the actual length.

**Drawing**

- Everything is drawn as SVG line art with a stroke-by-stroke reveal and a hand or pen following the stroke.
- Charts are redrawn from the deck package’s data, not traced from slide images, so the numbers are exact. Bars and slices are drawn in the order the narration mentions them.
- Pivot tables are reduced to the cells the key message names, or a bar chart of totals.
- Keep images fade or slide in as they are. Redraw images and rebuilt diagrams are drawn element by element, following the ON references.
- Icons come from a line-icon library first; the agent draws a simple custom doodle only when no icon fits. SHOW text is the brief for these choices.
- The accent colour is the deck theme’s accent; everything else is dark line on a white board. Each scene either clears the board or pans to fresh space.

**Voice, music and captions**

- Pick one voice for the whole video from the chosen gender and the deck’s language. Say it like this hints become pronunciation markup.
- Music is looped or trimmed to length, faded in and out over 2 s, and lowered by about 15–20 dB under the voice. No music mutes it for that scene.
- Captions come from the spoken text and word timings: up to 2 lines of up to 42 characters each.
- Encoding: H.264 video, AAC audio, 1920×1080 at 30 fps.

## Audio Narration inference rules

**From a deck package**

- asWritten reads each slide’s spoken notes text in order, beats joined into one passage.
- narrated adds a short spoken introduction from the deck title and key message, and a one-sentence bridge between slides where the topic changes.
- summary speaks one or two sentences per slide (the key message and its main figure), sized to the target length.
- Chapters: one per slide, named by the slide title.

**From a document**

- Extract text in reading order. Drop running headers and footers, page numbers, tables of contents, footnote markers, URLs, and repeated boilerplate.
- Structure comes from headings: each becomes a chapter and gets a short pause before it.
- Tables: speak the point in one or two sentences (largest, smallest, trend). Never read cells row by row.
- Charts and figures: one sentence on what they show, using their caption. Decorative images are skipped.
- Code and formulas: say what they do, not their symbols.
- Abbreviations: letters for initialisms (AWS), words for acronyms people say as words (NATO); expand on first use when narrated.
- Numbers and units: spoken form (“4.2 million dollars”, “twenty percent”).

**Modes on documents**

- asWritten keeps sentences as they are, after the clean-up above.
- narrated rewrites into speech: sentences under about 25 words, active voice, no parentheses, while keeping every fact.
- summary condenses to the target length, keeping the document’s order and conclusions.

**Audio**

- One voice from the chosen gender and the input’s language. Music is lowered under the voice as in Doodle Video.
- MP3, 44.1 kHz, 128 kbps; ID3 title and author from the deck or document; chapter markers in the file.

## Hand-off contracts

The Presentation widget hands over a **deck package** instead of a bare .pptx. It carries what the downstream widgets need and a .pptx cannot hold: chart data, element ids, spoken text and video hints.

**Deck package layout**

```
deck-package/
  manifest.json        slides, elements, notes, beats, hints (below)
  deck.pptx            the deck as delivered to the user
  slides/03.png …      each slide rendered at 1920×1080
  assets/              Keep images, logo, rebuilt diagrams as SVG
  data/s03-chart1.json the exact rows behind each chart
```

**manifest.json, one slide**

```
{
  "version": "1.0",
  "deck": { "title": "Order Platform Modernization – Q3 Update",
            "language": "en-CA", "tone": "formal",
            "theme": { "accent": "#1F6FEB", "font": "Segoe UI" } },
  "slides": [{
    "number": 3,
    "title": "Q3 beat target by 12%",
    "keyMessage": "Q3 beat target by 12%.",
    "layout": "Chart + points",
    "elements": [
      { "id": "title", "type": "text", "text": "Q3 beat target by 12%" },
      { "id": "chart1", "type": "chart", "chartType": "clusteredBar",
        "data": "data/s03-chart1.json",
        "categories": ["Q1", "Q2", "Q3", "Q4"], "highlight": ["Q3"] },
      { "id": "point1", "type": "bullet", "text": "Every quarter grew on the last" }
    ],
    "notes": {
      "beats": [
        { "on": "chart1",
          "display": "Revenue grew every quarter this year.",
          "spoken": "Revenue grew every quarter this year." },
        { "on": "chart1>Q3",
          "display": "Q3 is the standout – 12% above target.",
          "spoken": "Q3 is the standout, twelve percent above target.",
          "highlight": ["twelve percent"] }
      ],
      "authored": true
    },
    "video": { "show": "A rising arrow over Q3", "special": [] },
    "sources": ["Sales › Orders: Quarter, Revenue › Actual, Revenue › Target"]
  }],
  "warnings": [
    { "slide": 6, "code": "join-unmatched", "message": "2 Budget rows had no matching Quarter" }
  ]
}
```

`authored: false` marks notes the agent wrote, so downstream widgets and users can tell them apart.

**Render plan (Doodle Video output)**

The Doodle Video widget writes its own plan, so a run can be inspected and re-rendered without regenerating the voice.

```
{
  "scenes": [{
    "slide": 3,
    "beats": [
      { "draw": "chart1", "audio": "audio/s03-b1.mp3",
        "startSec": 41.2, "durationSec": 3.8 },
      { "draw": "chart1>Q3", "emphasis": ["twelve percent"],
        "audio": "audio/s03-b2.mp3", "startSec": 45.3, "durationSec": 4.6 }
    ],
    "holdSec": 0.8
  }],
  "voice": { "gender": "female", "id": "<engine voice id>", "rate": 1.0 },
  "music": { "file": "music.mp3", "duckDb": -18 },
  "output": { "width": 1920, "height": 1080, "fps": 30, "captions": true }
}
```

## Validation

Every widget validates before it builds. Errors stop the run; warnings let it finish and are listed in the Step Inspector and in the deck package’s `warnings`. Each message says what happened, where (file, sheet, cell or slide) and what to change, in plain words.

| Code | Level | Raised when | Message to the user |
|---|---|---|---|
| open-items | Error | The storyboard still has an OPEN ITEMS list | Resolve the open items from your AI assistant before running |
| source-missing | Error | A DATA alias is not under SOURCES or no file is linked | Slide 6 uses “Budget”, but no file is linked under that name |
| column-missing | Error | No reasonable column match | Slide 3: no column “Revenue › Actul” in Sales › Orders. Columns found: … |
| formula-uncached | Error | A formula has no value even after recalculation | Budget › Budget, cell F12: value missing (links to another workbook). Open it in Excel, recalculate and save |
| element-missing | Error | An ON reference names nothing on the slide | Slide 8, beat 3: no box called “Order Svc”. Boxes found: … |
| column-fuzzy | Warning | Column matched by similarity | Slide 4: used “Region Name” for “Region” |
| join-inferred | Warning | MATCH ON missing and inferred | Slide 6: matched the sources on “Quarter” |
| join-unmatched | Warning | Keys present in one source only | Slide 6: 2 Budget rows had no matching Quarter |
| totals-excluded | Warning | Total rows left out of aggregation | Sales › Orders: ignored row 48 (“Grand total”) |
| text-shortened | Warning | Slide text over the limits | Slide 9: shortened bullet 3 (original kept in notes) |
| number-mismatch | Warning | A number in SAY differs from the data | Slide 3: notes say 12%, data gives 11.6% |
| notes-generated | Info | Agent wrote missing notes | Slide 2: speaker notes written for you |
| length-missed | Warning | Video or audio misses its target length | Video is 4 min 40 s against a 4-minute target |

## Open questions

- **Edited decks.** If a user edits deck.pptx in PowerPoint and links the edited file to Doodle Video, element ids and spoken text are lost. Re-parse the edited file (PowerPoint charts embed their data, so charts survive), or only accept the deck package?
- **Deck package port.** A zip file, or a new NeuRail port data type that carries the manifest and files?
- **Data references.** Should DATA lines also accept NeuRail Data Table or ontology names, so users point at governed data instead of file › sheet › column?
- **Confidential data.** Confidential stores only go to local models. Which local voice and vision models handle narration and diagram reading for those runs?
- **Storyboard help for assistants.** Ship the template as a downloadable Word file only, or also as a ready-made skill or instruction file for Claude and Gemini?
- **Other languages.** Is a storyboard in one language and a video in another in scope, or does the video always follow the storyboard’s language?
