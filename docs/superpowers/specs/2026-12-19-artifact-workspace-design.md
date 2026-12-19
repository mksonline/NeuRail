# Artifact workspace: generated files, cache, lineage and corrections

- **Status:** proposed design, 2026-12-19 (owner's brief in chat: keep generated artifacts, cache, renders and
  inferences in the workspace; hash to detect changes between sessions; tidy folders and names; show artifacts in the UI
  and per step in the Live Terminal; let users correct what agents got wrong). DEC-085, Proposed.
- **Built as:** M12.1 of `docs/iteration/iteration_3_2026-12-19.md`, in two sessions (store and keys; see and correct).
- **Serves:** M12's Live Terminal (artifact lines per step), M12.2 Documents, M13.1–M13.3 (media widgets), and any later
  widget that produces something worth keeping or reusing.
- **Fits with:** DEC-079 (redaction at the source), DEC-083 (deck package), DEC-084 (no review step: corrections here are
  input edits made after a run, never a pause inside one), the ontology helpers (*Why?*, health dots, Explain).

## 1. Principles
1. **Two places, two owners.** *Deliverables* (what the user asked for: `.pptx`, `.pdf`, `.mp4`, `.mp3`) go to the user's
   Document Store, as today. *Working artifacts* (parsed inputs, inferences, previews, voice clips, packages, cache) go to
   NeuRail's own artifact area in the data folder. The user's folders stay clean.
2. **Every artifact is a cache entry, and every cache entry is an artifact.** There is no separate cache folder: an
   artifact is found again by the hash of what produced it.
3. **Immutable files, moving pointers.** A file never changes after it is written; its name carries its content hash.
   "Current" is a pointer per widget, like a Git branch.
4. **Ids resolve, names explain.** Folder and file names are readable for people browsing the disk, but NeuRail always
   finds things by id and hash, so a renamed widget or project never breaks anything, and no user text becomes a path.
5. **Every decision has evidence.** An inference records what it decided, how, how sure, the alternatives and the input
   it came from, so the UI can explain it and the user can change it.
6. **Corrections are inputs.** A correction is saved with the workflow (it round-trips), applies on the next run, and
   re-does only what depends on it.
7. **Stored where defined, traced where called.** An artifact lives with the widget node that *defines* the work
   (project, workflow, node), never under each place that *calls* it. Where it was called from is lineage (§13). This
   keeps one copy when a project is reused as a widget in many places, and keeps folders shallow.

## 2. Folder layout
```
App_Data/                                   data directory (Flowchemy:DataDirectory), unchanged parts kept
├─ flowchemy.db                             + tables Artifacts, ArtifactUses, Fingerprints (§6)
├─ files/  keys/  tmp/                      unchanged
└─ artifacts/
   └─ ws-<workspaceId8>/                    one folder per workspace; only ids on disk at this level
      ├─ projects/
      │  └─ <project-slug>--p<projectId8>/
      │     ├─ _project.json                id, name, created; rebuilds the catalog if the database is lost
      │     └─ <workflow-id>/               the project's workflow, usually main
      │        └─ <widget-slug>--n<nodeId8>/  one folder per widget node, e.g. presentation-steering-deck--n3fa91c02
      │           ├─ _widget.json           type, version, label, definition hash, the "current" pointers per call path
      │           ├─ _index.json            every artifact in this folder with its metadata (catalog backup)
      │           ├─ sources/               what the widget read, fingerprinted and parsed
      │           ├─ inferences/            decisions by rules or models, with evidence
      │           ├─ renders/               previews and media pieces
      │           └─ packages/              hand-offs to other widgets (deck package, render plan)
      └─ trash/                             unreferenced artifacts wait here 7 days before deletion (§8)
```
Rules: the workspace and project levels use ids, so two projects with the same name never collide; the slug in a folder
name is set when the folder is created and is cosmetic (a **Tidy names** action renames folders to current labels); there
is no `runs/` folder, because what a run read and wrote is lineage in the catalog (§6), not copies. The depth is fixed
whatever the nesting of reused projects (principle 7).

**Path length:** Windows tools still trip over paths longer than 260 characters, so names have budgets: project slug 24,
workflow id 16, widget slug 24, file name 100. With a typical data folder that keeps every path under about 230
characters; the host also opts into long paths where the OS allows it.

## 3. Naming convention
**File name:** `<subject>--<kind>[--<qualifier>]--<hash8>.<ext>`

| Part | Meaning | Examples |
|---|---|---|
| subject | what the artifact is about, most general first; `.` for parts | `deck`, `storyboard`, `slide-03`, `slide-03.chart-1`, `slide-08.box-api-gateway`, `beat-03-2`, `scene-intro`, `sheet-sales-orders`, `chapter-02` |
| kind | a closed vocabulary per folder (below) | `parsed`, `column-match`, `notes`, `preview`, `voice` |
| qualifier | optional variant | `en-ca`, `1080p`, `female`, `thumb` |
| hash8 | first 8 hex digits of the content's SHA-256 (the full hash is in the catalog) | `9f2c1a7b` |

Lower-case ASCII, `-` inside a part, `--` between parts, zero-padded numbers so files sort in deck order, at most 120
characters. Examples: `slide-03--notes--9f2c1a7b.json`, `slide-03--preview--thumb--1a2b3c4d.png`,
`beat-03-2--voice--female--77e0a91c.mp3`, `deck--package--5d6e7f80/manifest.json`.

**Kinds by folder:**
- `sources/`: `fingerprint`, `parsed` (storyboard model), `table` (a sheet or data ref as rows), `schema` (headers and types).
- `inferences/`: `column-match`, `join`, `aggregation`, `chart-choice`, `layout-match`, `diagram-read`, `facts`,
  `fitted-text`, `notes`, `spoken`, `beat-plan`, `timing`, `pronunciation`.
- `renders/`: `preview` (SVG), `thumb`, `pdf`, `voice`, `music-mix`, `frames`, `video`, `audio`, `captions`.
- `packages/`: `package` (folder), `render-plan`, `resolved-storyboard`.

**Artifact id** (shown in the UI, the terminal and logs; copyable):
`<project-slug>[:<workflow-id>]/<widget-slug>/<kind>/<subject>@<hash8>`, e.g.
`steering/presentation/notes/slide-03@9f2c1a7b` (`:main` is left out). Without `@hash` it means the current version. The
id resolves through the catalog, never by walking folders. Inside a reused project, the UI adds the call path in front:
`board-pack › n7 › steering/presentation/notes/slide-03` (§13).

**Deliverables in the user's store** keep one family name from **Save as**, with a suffix per output:
`steering-q3.pptx`, `steering-q3.handout.pdf`, `steering-q3.doodle.mp4`, `steering-q3.doodle.srt`,
`steering-q3.narration.mp3`, `steering-q3.storyboard.resolved.txt`. Save to Store's rule applies to the whole family:
never overwrite; when a name is taken the family moves together to `steering-q3 (2).*`.

## 4. Hashing and change detection
- **Content hash:** SHA-256 of the bytes. Structured artifacts are hashed as canonical JSON (RFC 8785: sorted keys,
  normalized numbers, UTF-8), so the same content always has the same hash.
- **Source fingerprints:** for each file a widget reads: store, path, size, last-write time, the store's etag when it has
  one (OneDrive, Google Drive), and SHA-256. Next session, an unchanged size + time + etag skips re-hashing; anything
  else is re-hashed. Kept in `Fingerprints`, so this holds across sessions and restarts.
- **Operation key (a Merkle key):** `SHA-256(canonical JSON of { op, opVersion, producer: type@version + the node's
  definition hash (its type, version and properties, not the whole workflow's version), inputs: [input hashes], params,
  model: { id, settings, promptHash }, overrides: [hashes of the corrections that apply, from every level, §13] })`.
  Editing an unrelated node in the same workflow changes nothing here; the caller is not part of the key, so two callers
  that pass the same inputs share one artifact. Render artifacts also carry the render quality (draft profile or final,
  DEC-086) in their key and as their qualifier; plan artifacts don't, so a draft and its final share them. Change one
  input and only the keys built from it change, so only those artifacts are rebuilt.
- **Granularity:** per slide, per beat, per sheet, per chapter. Editing slide 4's storyboard block rebuilds slide 4's
  facts, notes and preview, the deck file and the package, and nothing else.
- **Model outputs are frozen.** A model answer is stored under its key and reused until an input, the model, the prompt
  or a correction changes, or the user presses **Regenerate**. Runs stay repeatable even with models that vary.
- **Stable subjects.** Slide numbers move when a slide is inserted, so a subject is anchored by an optional id in the
  storyboard (`SLIDE 3 – Revenue vs target {#revenue}`), otherwise by title and key message. After edits NeuRail
  re-attaches moved slides the way Git detects renames; one it can't re-attach is shown as *needs review*, never guessed.
- **The engine uses it too.** A widget's reads (fingerprints) are recorded with its step, so a step that reads a store
  can be served from the step cache while those reads are unchanged. This replaces today's "widgets with a Store
  property are never cached" rule.

## 5. Inferences: what agents decided, and why
Every inference is a small JSON artifact:
```json
{
  "subject": "slide-04", "kind": "column-match",
  "question": "Which column is \"Region\" in Sales › Orders?",
  "answer": "Region Name",
  "method": "rule:closest-match@1",
  "confidence": 0.82,
  "alternatives": [ { "value": "Region Code", "score": 0.61 }, { "value": "Sales Region", "score": 0.58 } ],
  "evidence": [ { "storyboard": { "line": 74, "text": "DATA: Sales › Orders: Region, Revenue › Actual" } },
                { "cell": "Sales_Ops_2026.xlsx › Orders › C1" } ],
  "status": "inferred",
  "warning": "FCH8105"
}
```
`method` is a rule (`rule:<name>@<version>`) or a model (`model:<assistant>/<model>`). `status` is `inferred`,
`confirmed`, `overridden` or `stale`. Model-written text (notes, shortened text) keeps the numbers as fact references
(`{f3}`) with the fact sheet as evidence, so the UI can show where each number came from.

## 6. Catalog (database)
| Table | Columns | Purpose |
|---|---|---|
| `Artifacts` | Id, WorkspaceId, ProjectId, WorkflowId, NodeId, DefinitionHash, Kind, Subject, Qualifier, Hash, OpKey, RelativePath, Size, MediaType, Sensitivity, Status, ProducerVersion, CreatedAt, LastUsedAt, Pinned | find by key, by id, by subject; quotas and clean-up |
| `ArtifactUses` | RootRunId, RunId, CallPath, StepId, ArtifactId, Role (`read`, `reused`, `produced`, `override`), At | lineage: which step used what, from which caller; "Where used?" |
| `Fingerprints` | WorkspaceId, Store, Path, Size, LastWriteUtc, ETag, Sha256, CheckedAt | change detection across sessions |

Every query is scoped to the workspace. The `_index.json` files let a maintenance command rebuild the catalog from disk.

## 7. Correcting what an agent got wrong
Corrections never pause a run (DEC-084). The user runs, looks, corrects, runs again.

**Seven actions on any inference:**
| Action | What it does | Saved as |
|---|---|---|
| Confirm ✓ | accepts the guess; its warning goes quiet | override with the same value |
| Choose ▾ | picks one of the listed alternatives | override |
| Edit ✎ | types a value (headline, notes, spoken form, a box label, a join key map) | override |
| Regenerate ↻ | asks the model again, optionally with a hint ("shorter", "mention Atlantic") | override param; new frozen answer |
| Reject ✕ | "don't guess here": the next run stops with an error until the input is fixed | override |
| Promote ⇪ | writes corrections into a new storyboard revision, `…storyboard.resolved.txt`, in a read-and-add store, so the storyboard stays the truth | file; the promoted overrides are cleared |
| Teach ★ | makes it a workspace rule: a column alias goes into the ontology's "also called"; a pronunciation goes into a workspace lexicon; a layout mapping is kept for that template's hash | ontology, lexicon or template map |

**Where corrections live:** in the widget's `overrides` property (hidden on the card, edited from the Decisions view), so
they save, export, import and version with the workflow. Each override holds `subject`, `kind`, `value`, the `basedOn`
hash of the inference it corrects, and its anchor.

**Levels:** a correction made on a project's own widget belongs to that project. When the project is reused as a widget
elsewhere, the caller can also correct inside it for that use only; see §13 for where each is saved and which wins.

**Staleness:** if the input behind an override changes so much that the question changed (the header was renamed, the
slide was removed), the override is marked *stale*, shown in Issues ("a correction no longer applies"), and not applied
silently. The user re-attaches it or drops it.

**Editors by kind:** a column match shows the candidates with scores and sample values; a join shows unmatched keys and a
key map; a diagram reading overlays the read boxes and arrows on the original image to rename, merge or delete; notes and
spoken text edit side by side; a chart choice or layout shows live thumbnails; video timing is dragged on a timeline with
beat markers (M13.2); a word in a transcript gets "Say it like…" (M13.3).

## 8. Retention, quota and clean-up
- Kept: every artifact that a widget's current pointers reach, those used by the last 20 runs of each widget, deliverable
  links, pinned artifacts, and everything an override refers to.
- The rest is moved to `trash/` by a mark-and-sweep after each run and deleted after 7 days.
- A workspace quota (default 10 GB, an admin setting). Over the quota, the least recently used renders and voice clips go
  first; inferences and overrides in use are never evicted.
- **Settings → Storage:** usage by project, widget and kind; *Clear cache* for a project (renders only, or everything).

## 9. Front end
**Artifacts view** (project page, beside the canvas; also a tab in the Step Inspector filtered to the selected step):
- Three lenses: **By widget** (project ▸ widget ▸ folder ▸ subject), **By run** (each run ▸ step ▸ read, reused,
  produced), **By source** (a file in a store ▸ everything made from it).
- Deliverables pinned at the top with Open, Download and Show in store.
- Each row: kind icon, subject, status chip (♻ reused, ● new, △ changed, ✎ corrected, ⚠ low confidence, ⊘ stale), size,
  run, "used by" count.
- Detail pane: a previewer per kind (storyboard outline, table grid, chart, SVG slide, PDF, audio with beat markers,
  video with scene markers, JSON tree), the metadata, a lineage strip (inputs → this → consumers), versions with a diff
  between any two, and actions: Copy id, Where used, Pin, Regenerate, Delete.

**Decisions view** (tab next to Issues): every inference, sorted lowest confidence first ("3 things NeuRail wasn't sure
about"), filterable by slide, kind and status, with the seven actions of §7. Slide thumbnails carry health dots (green
confirmed, amber inferred, red error, blue corrected); clicking an element on a thumbnail opens *Why?* for it.

**Canvas:** a widget card shows the count of its artifacts and corrections and the thumbnail of its last deliverable;
clicking opens the Artifacts view filtered to it.

## 10. Live Terminal
- Each step's trace entries carry the artifacts they touched, as `artifact:<role>` details (`read`, `reused`, `produced`,
  `override`) holding artifact ids, so no new run event is needed.
- Example (Simple detail):
```
15:30:12.402  ▶ Presentation "Steering deck"     read 3 · reused 41 · produced 6 · corrected 2
15:30:12.410    ♻ facts/slide-03@9f2c1a7b                         unchanged inputs
15:30:12.455    ✎ column-match/slide-04 → "Region Name"            your correction
15:30:13.980    ● notes/slide-04@0c11d2e9                          model: ollama/llama3.1 · 2.1 s
15:30:14.120    ● preview/slide-04@4b5a6c7d   ● package/deck@5d6e7f80
15:30:14.121  ⚠ FCH8106 slide 6: matched the sources on "Quarter"  [Why?] [Decide]
```
- Steps inside a reused project are indented under its widget, one level per call, with the call path in Developer
  detail.
- Every id is clickable (opens the Artifacts view); a filter shows only the steps that used a chosen artifact; Developer
  detail adds hashes, operation keys and sizes. Replay shows the same lines from the catalog, with Confidential previews
  still masked.

## 11. Security and privacy
- Paths are built from ids and sanitized slugs (`[a-z0-9-]`, 40 characters); user text never becomes a path; every
  catalog query and file read checks the workspace.
- An artifact's sensitivity is the highest of its inputs'; Confidential artifacts are previewed through the same
  redaction as run events (DEC-079), never sent to an external model or voice, and excluded from exports unless the
  admin allows it.
- Artifacts pass the secret-pattern scan before they are written; size caps per artifact and per run.
- Deleting artifacts and clearing caches are audited; Promote and Teach write only where the user has add rights.

## 12. Contracts (all additive; confirmed in the milestone that builds them)
- Core: `IArtifactStore` (`TryGetAsync(key)`, `PutAsync(draft) → ArtifactRef`, `OpenReadAsync(ref)`, `ListAsync(query)`),
  `ArtifactRef`, `ArtifactDraft`, `ArtifactKey` (canonical JSON hashing), `Inference` and `Override` records,
  `IWidgetContext.Artifacts` (scoped to the defining project, workflow and node, the run and the call path; records uses itself), an `Editors.Overrides`
  property kind.
- Engine: reads recorded per step; the step cache honours them (§4); uses written to `ArtifactUses`.
- Infrastructure: `FileArtifactStore` (layout §2, catalog §6, sweep §8); migration `AddArtifacts`.
- Web: `/api/v1/projects/{id}/artifacts` (list, get, content, uses, pin, delete), `/decisions` (list, apply an action).
- DEC-083 changes: the deck package lives in the artifact area (`packages/deck--package--<hash8>/`) and `DeckPackage`
  holds its `ArtifactRef`; the user's store gets only the deliverables, plus an optional **Export package** as a zip.

## 13. Reusing projects as widgets (later milestones; what this design already allows for)
The owner plans to use a project as a widget that takes inputs and gives outputs, reused in several places. Grouping and
reuse aren't planned yet; this section only makes sure today's layout won't have to move.

- **Ports already exist.** A project's Start inputs (M11.1, `RunInput`) become the widget's input ports, and its End
  results become its output ports. Nothing in the artifact design depends on how the widget is built.
- **Definition and instance.** Each artifact has a *definition path* (where it is stored: project, workflow, node) and is
  used along a *call path* (where it ran: the root project's node that calls the reused project, then the node inside,
  e.g. `board-pack/main/n7 › steering/main/n3`). The definition path picks the folder; the call path goes into
  `ArtifactUses`, the trace and the UI. Ten callers mean one folder and ten lineage trails, not ten copies.
- **Current pointers per call path.** `_widget.json` keeps "current" per call path, so the Steering deck called from the
  board pack and from the monthly pack each show their own latest result, while identical inputs still share one file.
- **Corrections at three levels, most specific wins:** (1) *instance*: made from the caller's Decisions view "for this use
  only", saved in the caller's workflow on the reused-project widget, keyed by the inner node and subject; (2)
  *definition*: made in the reused project itself, saved in its workflow, applies to every caller; (3) *workspace rules*
  from Teach. All that apply go into the operation key, so different callers with different corrections never collide.
  The Decisions view asks "Apply to: this use only · every use of Steering (edits Steering)", and the second needs edit
  rights on the reused project.
- **Versions.** The definition hash in the operation key keeps artifacts of an older version of a reused project apart
  from a newer one, whether a caller follows the latest or pins a version (to decide with reuse).
- **Deliverables.** A reused project should expose Store and Save as as Start inputs, so each caller decides where its
  files go and the family name follows the caller. Without that, the family numbering of §3 keeps two callers' files from
  overwriting each other.
- **Retention and deletion.** Lineage from any caller keeps a definition's artifacts alive. Deleting a project that other
  projects use shows where it is used first (as Variables do today) and asks to detach or cancel; its folder goes to
  `trash/` only when nothing refers to it.
- **Sensitivity.** A reused project's artifacts take the label of the inputs each caller passes, per artifact, so one
  folder can hold Confidential artifacts from one caller and Internal ones from another; previews are redacted per
  artifact.
- **Limits for the engine later:** a call depth cap (5) and cycle detection (a project can't call itself through others).

## 14. Delivery
M12.1, between the Live Terminal and Documents (owner, 2026-12-19), so M12.2 and M13.1 use it from their first line:
- **M12.1a Store and keys:** Core contracts; the file artifact store (layout, names, catalog, `_index.json`);
  fingerprints through a step-scoped store decorator; operation keys; the read-aware step cache; `ReportIssue`; sweep,
  quota and Settings → Storage. First adopters: Data Source, Data Table, Extract (one frozen extraction per document),
  Chart (its SVG).
- **M12.1b See and correct:** the Artifacts view; artifact lines in the Live Terminal; inference records (Extract's values
  first); the Decisions view with Confirm, Choose, Edit, Regenerate and Reject; `overrides` with staleness; canvas badges.
- Promote and Teach land with M13.1, where the first storyboard and ontology alias exist.
