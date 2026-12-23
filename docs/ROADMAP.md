# Roadmap

Candidate work grouped by theme. `/iteration-new` pulls items from here and marks them "→ Iteration N". The order is a suggestion; the owner decides.

## Milestones from M14: the architecture review as milestones, demos first (draft, 2026-12-20; re-ordered 2026-12-21; the ontology graph editor added 2026-12-22)
`docs/architecture-review.md` §6 cut into 53 milestones, numbered on from M13.4. After Iteration 4 (M14–M17) the order is the owner's of 2026-12-21: what a demo can show comes first (M18–M35), then the foundations (M36–M48), then opening up (M49–M66). F*n* and D*n* are the review's findings and decisions (AR-F*n* in iteration documents). A number is firm once an iteration document takes it. Until then a change of order renumbers the rows and the "→ M*n* (planned)" marks below.

**The ontology graph editor (owner, 2026-12-21; DEC-124 to DEC-126).** The owner approved its design, `docs/superpowers/specs/2026-12-21-ontology-graph-editor-design.md`. It is M18.1 to M18.4, after M18 in Iteration 5, with dotted numbers as M11.2 was added, so no number below changes. M19 to M21 open Iteration 6 and the later suggested iterations moved one on. Iteration 5's document is `docs/iteration/iteration_5_2026-12-22.md`; each of the four milestones has its plan in `docs/superpowers/plans/`.

**Size of a milestone (owner, 2026-12-20):** what one session of Fable 5.2 at medium effort covers in five hours, with its full check, review, docs, demo and commit.
- The measure is Iteration 3's log and commits: each named session closed one milestone, about five hours after the one before. `it3-m13-4` (M13.4a–d) added about 2,600 lines of source and 2,500 of tests, mostly inside existing code. `it3-m13-1` (M13.1a–c) added about 6,300 and 3,500 of new code.
- Those were autonomy runs with Opus 5.5, so a row is cut to about two thirds of that: up to 1,800 new or changed source lines with their tests where existing code changes, about 4,000 where the code is new.
- M14 and M15 test the size. If both end inside three hours, take two rows a session. If one runs over, the later rows are cut smaller.
- An iteration's first milestone also carries the revisit, and its last one `/audit` and the close (about an hour and a half). Where that row is full, the close takes a short session of its own.

**Needs** names the rows a milestone builds on and what the owner settles first: a decision of the review's §5, a new package, or a `formatVersion` change. From M18 nearly every row changes a public type in `NeuRail.Core`; each iteration document lists those changes for the owner's OK (golden rule 1). The iterations (**It.**) are a suggestion; `/iteration-new` writes each document when its turn comes.

### Phase 0: quick wins (M14–M17)
Iteration 4, Hardening: **done 2026-12-21** (✔ below; merged and tagged `iteration-4`). Its document has the requirements (R4.*n*), the demo script and the Outcome; what it left is under Platform, "From Iteration 4".
| M | It. | Milestone | Adds | Demo | Review | Needs |
|---|---|---|---|---|---|---|
| M14 | 4 | Guards ✔ 2026-12-21 | Widget-service allow-list with the hostile-widget tests; columns tagged on every Data Table; safe database errors; secrets refused at export; a redacting widget logger; refresh rebuilds kept artifacts (R4.1–R4.6, R4.8) | A hostile widget gets nothing; `email` and `ssn` are masked with no ontology; reuse off rebuilds every step | F1, F2, F3, F4, F5 | Iteration 3 closed |
| M15 | 4 | Who did it; issues while editing ✔ 2026-12-21 | Actors and lifecycle events, shown in Projects and Executions; rate limits per user; the live check; server issues on cards, fields and the terminal (R4.7, R4.9–R4.14) | Executions shows who started a run; a cleared property shows the server's issue on its field within a second | F5, F12, F13 | M14 |
| M16 | 4 | Codes, loops, versions, search ✔ 2026-12-21 | Failure codes; the route a refused loop would close; upgrades shown, and a warning for a newer version; keywords, ranked search, order and audience from metadata (R4.15–R4.20) | A failed step shows a code; an old project lists what was upgraded; "sql" finds Data Table | F6, F7, F13, F25 | M15 |
| M17 | 4 | Docs shape; audit; close ✔ 2026-12-21 | One file per decision, the map and a note per project, the size report (R4.21–R4.23); `/audit`; the close | `docs/decisions/DEC-052.md` opens by itself; Iteration 4 is closed | F9 | M16 |

### Demo first (M18–M35)
Suggested iterations: 5 database engines and the ontology graph editor · 6 the ontology's layers · 7 assistants and guidance while editing · 8 runs that outlive the page · 9 reuse, parallel steps and the background ontology.
| M | It. | Milestone | Adds | Demo | Review | Needs |
|---|---|---|---|---|---|---|
| M18 | 5 | Database engines I | `IDatabaseEngine`: credential fields, open read-only, quoting, dialect, introspection, change token; SQLite and SQL Server move onto it; Excel sheets as a table source | Iteration 2's data demo runs unchanged; a Data Table reads a workbook | F15 | — |
| M18.1 | 5 | Ontology: the model says it | A thing made from a column (`neurail.values_of`); several things on one table in QueryGuard and the reads (`DataTableQuery.Thing`); a link's wording (`title`) and aliases on details and links; a thing linked to itself, and a self-join that needs a confirmed link; the context pack and the things a question touches follow | The Employees example as YAML has no problems, reports to checks at 100%, and Chat answers "who reports to Priya Shah?" | F21 | M18 |
| M18.2 | 5 | Ontology graph: see it | The ontology as circles, arrows and a box per source, beside the card map for this milestone; a layered first layout; pan, zoom, Fit, arrange, search and keyboard on the canvas code the workflow editor uses; the layout saved beside the document; a click on a circle, an arrow or empty space fills the panel: Details, YAML / JSON, Problems | Open an ontology: NeuRail's guess is drawn and the panel follows each click; arrange, reload, and it kept its shape | F21 | M18.1 |
| M18.3 | 5 | Ontology graph: reshape it | Editing in the panel; Add thing from a table or file, from a column, or blank; draw a link, also onto the same thing; confirm, reject, remove; undo and redo; the card map retired | The owner's Employees example built with no YAML, saved, and answered by Chat | F21 | M18.2 |
| M18.4 | 5 | Ontology graph: play | Suggestions from Check on data (the ID, a thing from a column, a link found by matching values) to accept or dismiss; Ask lights the path Chat would use; the new Tell sentences; the motion set with reduce motion; focus, collapsed boxes and a mini-map | A fresh table: accept three suggestions, ask the question and watch its path light | F21 | M18.3 |
| M19 | 6 | Ontology: generated layer | One generated description per source object, kept per source with a schema fingerprint and made on first use; every Data Table shows it; two tables on one source share their tags | A new Data Table shows its ontology with no setup; a schema change regenerates it | F21, F2 | M18 |
| M20 | 6 | Ontology: edit layer | The user's changes as a patch keyed by stable ids; a three-way compare flags conflicts; the YAML editor shows the merged document and saves the difference | Rename a column and lower a tag with a reason: a schema change keeps both and flags the one conflict | F21 | M19 |
| M21 | 6 | Data Map joins | Today's ontologies become maps over the generated layers; Data Map also outputs joined data on confirmed links | An employee row with its photo as a file link, joined with no model | F21 | M20 |
| M22 | 7 | Claude provider; tool calls | A Claude provider behind `IChatClient`, after the licence check on its package; tool calling for model widgets | LLM Chat answers through Claude, with tokens counted; Confidential data still needs a local model | F20 | package |
| M23 | 7 | Agent widget | A bounded tool loop: tools from an allow-list of the project's approved tools, a step budget and a token budget, approval before a side effect, every call in the terminal. For local installs; tools stay administrator-only | An agent answers after two tool calls, stops at its budget, and waits for approval before it writes | F20 | M22 |
| M24 | 7 | Lead and helpers | A lead agent with helpers as a frame the lead owns, so the canvas shows who did what; prompt-injection tests against the allow-list and the approvals | A document that tells the agent to use a tool outside its list, or to skip an approval, is refused | F20 | M23 |
| M25 | 7 | One issue record; shared rules | One issue record with a structured target, everywhere; the rules that need only descriptors (required, range, references, link types, loops) move to Core and run in the browser and on the server; one expression parser | A problem reads the same in the editor, in Check and in a run, and these rules need no round trip | F13 | M16 |
| M26 | 7 | Declarative widget rules; fixes | `RequiredUnless`, `OneOf`, `MaxLength` and `Extensions` in the descriptor replace most `Validate()` rules; a suggestion can carry a fix, offered as one click on the card and in the terminal | A widget's own rule shows while typing; one click applies its fix | F13 | M25 |
| M27 | 8 | Runner split; context design | `WorkflowRunner` split into `FrameRunner`, `StepExecutor`, `StepLabels` and `ArtifactUses`, with steps that return immutable results; the capability context and its brokers written up for the owner's OK | Every engine test passes unchanged; the design says what each of the 21 widget services becomes | F23, F10 | D2 |
| M28 | 8 | Workflow versions | An immutable version with a content hash at each save that matters; history, compare and restore; unreferenced drafts pruned; a run names its version | Save twice and restore the first; Executions shows the version each run used | F16 | M15 |
| M29 | 8 | Run service I: jobs | A run is a saved request (who, version, inputs, trigger, privileges), queued and executed by a worker; closing the page no longer cancels; stop is a command | Start a long render, close the tab, come back: it has finished | F17 | M27, M28 |
| M30 | 8 | Run service II: the run log | Events appended to a run log; the editor subscribes and reconnects where it left off; live and replay share one path; a run cut by a restart says so | Reload the page mid-run: the terminal catches up and goes on | F17 | M29 |
| M31 | 8 | Run service III: control and limits | Pause, step and continue as commands on the run; caps on running and paused runs per user, workspace and server; Executions shows queued and running runs | Pause in one tab and continue in another; a run over the cap waits its turn | F17 | M30 |
| M32 | 9 | Workflow widget | A widget that holds a pinned version of another workflow: an explicit interface proposed from its unconnected inputs, ports that follow it, one designated output, a bundle data type, a nested run on the run service, a depth cap and a loop check across workflows | A cleaning workflow used inside a report workflow, with its steps nested in the terminal | F22, F8 | M31, D8 |
| M33 | 9 | Reuse that travels | An export bundles the pinned version; a newer version is offered with what changed in the interface; the user's workflows in the widget panel | Export, import on another install and run; change the source and choose whether to take it | F22 | M32 |
| M34 | 9 | Parallel steps | Ready steps run together under resource classes: one slot for the local GPU, N for each cloud provider; steps for the loaded local model go first; a warning when a workflow's local models can't fit together | Two branches run side by side; with two local models, the steps of the loaded one run before the other loads | F20 | M31 |
| M35 | 9 | Ontology: background stages | Keys, relationships and suggested names found in the background on the run service: catalog reads only, rate-limited, samples only with consent; the user confirms or corrects, with M18.4's detectors (`OntologySuggestionFinder`) and its accept-or-dismiss screen | The table works at once; links arrive later as suggestions to confirm | F21 | M18.4, M19, M31 |

### Foundations (M36–M48)
Suggested iterations: 10 the capability context and labels · 11 reuse, cost and a second database engine · 12 upgrades by choice and the audit trail.
| M | It. | Milestone | Adds | Demo | Review | Needs |
|---|---|---|---|---|---|---|
| M36 | 10 | Brokers I: models | The broker interfaces in Core, beside `Services` for now; `[Uses]` on a widget, carried by its descriptor and shown on its card; a model broker that resolves the assistant, applies its settings and counts tokens; every widget that asks a model moves to it | LLM Chat and a judged Repeat Until run through `context.Models`; each card lists what its widget uses | F10, F20 | M27 |
| M37 | 10 | Brokers II: data, tools, HTTP | Stores, Tables, Tools and HTTP brokers that take the workspace and the run from the engine, never from the widget; a `$api:` key stays with the HTTP broker and goes to its bound host only; the widgets move | A test widget that holds `$api:Name` can't read the key or send it to another host | F10 | M36 |
| M38 | 10 | The context breaks once | Media and document engines behind brokers; `Services` removed in one change with its decision entry; TestKit and the widget guide follow | A widget has nothing left to ask for: the hostile-widget tests pass with no allow-list | F10, F1 | M37 |
| M39 | 10 | Label policy: models | One policy per workspace, applied by the model broker as it sends: as is, masked or refused, by label and by target; approving a cloud credential for Confidential data is audited and keeps a warning | A Confidential table reaches a local model as is and an approved cloud model masked; any other model is refused, and the message names the models that are allowed | F11 | M38, D4 |
| M40 | 10 | Label policy: every sink | The same policy on HTTP, tools and writes to a store with a lower label; a label raised by a database read, a search, a run input and a variable; the consumers' own masking calls removed | The masking scan passes with no consumer masking by itself | F11 | M39 |
| M41 | 11 | Memo I: one persistent store | One content-addressed memo per project in place of the in-memory step cache; a key of widget type, an automatic logic stamp, properties, inputs, what the brokers saw and the run mode; every data type declares a serializer and a size | After a restart a second run reuses every step; after a change to a widget's code none of its old results are served | F14 | M38 |
| M42 | 11 | Memo II: widgets and models; budgets | `context.Memo` in place of each widget's own keys; model calls memoized by model digest; budgets in tokens and calls for a run and for a workspace, enforced by the model broker; an optional price per model | A re-pulled model isn't served old answers; a run stops at its budget and says why | F14, F27 | M41 |
| M43 | 11 | Media base | `MediaWidgetBase` for store, file name, voice, music and storyboard; the declared floor applied by the engine; `Warn` and `Fail`; one helper for corrections; the media widgets on the memo | The M13 demos give the same files; the three media widgets lose their own keep-or-compute code | F24 | M42 |
| M44 | 11 | Database engines II | PostgreSQL, to prove the contract; a freshness rule per source (always, for N minutes, until the change token moves), so database steps can be reused | A Data Table over PostgreSQL; an unchanged table is reused and a changed one is read again | F15, F14 | M18, M41, package |
| M45 | 12 | Upgrade assistant | Declarative migration steps (rename a property or a port, set a default, drop a property); an upgrade becomes an action: a preview, conflicts with advice, nothing saved until accepted | Open an old workflow, read what each upgrade changes, then accept it or leave it | F25 | M38, D18 |
| M46 | 12 | Older versions stay runnable | The catalog keeps a widget's previous version beside the current one for the support window; a workflow left as it is runs as it was; past the window it must upgrade before it runs | Decline an upgrade: the workflow still runs on the older widget version, with a notice | F25 | M45 |
| M47 | 12 | Widget merges and metadata | Prompt Template with Brief, Text Output with End, Document Loader into Data Source, each with a migration; descriptor metadata and a result-viewer registry in place of widget ids in the client; category names | Old workflows open on the merged widgets; a test widget from outside gets the same viewers | F26, F6 | M45, D15 |
| M48 | 12 | Audit store and viewer | An append-only audit store behind an interface with no update or delete; a viewer per workspace, with export; its own retention; optional forwarding; run rows gain the models, hosts and labels the brokers saw | "Who created, edited and ran this workflow, and with what" is answered on one page and exported | F12 | M31, M38, D13 |

### Opening up (M49–M66)
Suggested iterations: 13 members, roles and the hosted install · 14 publishing · 15 sandbox, SDK, packages and names.
| M | It. | Milestone | Adds | Demo | Review | Needs |
|---|---|---|---|---|---|---|
| M49 | 13 | Members | Members of a workspace, with invitations; a workspace switcher; the install's operator set apart from a workspace's administrator | A second user accepts an invitation and sees the workspace's projects | F19 | D12 |
| M50 | 13 | Roles | Owner, Builder, Operator and Viewer checked on every endpoint; the editor hides what a role can't do; a test matrix of role by endpoint | A Viewer opens a workflow and can't save it; an Operator runs it and can't edit it | F19 | M49 |
| M51 | 13 | Separate rights | See unmasked data, lower a label, manage credentials, publish, install packages, write tools: each a right, off by default and audited; masking on screen decided per viewer; a rate limit per workspace | Two members open one table and only one sees the values | F19, F11, F5 | M50, M40 |
| M52 | 13 | Single sign-on | OIDC sign-in beside local accounts; a member's workspace and role set at first sign-in | Sign in through a test identity provider and land in the right role | F19 | M49, D16, package |
| M53 | 13 | Hosted mode | A hosted switch: built-in widgets only, tools off, no operator account inside the install; the key ring protected at rest; a read-only root and known proxies; backup and restore of one install; caps per install | An install comes back from its backup on a clean machine; a tool refuses to run when hosted | F27, D11 | M51, M42 |
| M54 | 13 | One install per customer | A published, signed image with an SBOM; a template that creates one install with its own volume and key ring; an upgrade that backs up first; the deployment guide | One command creates an install; another upgrades it and keeps its data | D11 | M53, the owner's cloud |
| M55 | 14 | Releases | A version promoted to a release that pins its widget versions; a service identity and a recorded grant of credentials, stores, tools and models; roll back; the publish right | Publish, change the draft, run the release: what was published runs | F16, F12 | M31, M46, M51 |
| M56 | 14 | API runs | Keys per release; start a run and read its state and result over the API; the `</>` panel; limits and budgets per key | One HTTP call runs a release and a second fetches the result | F16 | M55 |
| M57 | 14 | Schedules | Schedules per release on the run service; rules for missed and overlapping runs; mail when a run fails | A release runs every minute in the demo, and Executions marks each run as scheduled | F16 | M55 |
| M58 | 14 | Release bundle | A signed bundle of the version, its pinned widget packages and its grant; a design server exports it and another server verifies it, air-gapped ones included | A release moves to a second server; a bundle changed on the way is refused | F16 | M55 |
| M59 | 14 | Lean runtime | A headless host built from the same worker that runs signed bundles only, with its own image | The bundle runs on a server that has no editor | F16 | M58 |
| M60 | 15 | Broker protocol | The brokers as a serializable protocol over a pipe; a worker process hosts a widget; a built-in widget runs out of process with no change to its code | One demo runs with a widget in a worker process and gives the same output | F18, F10 | M38, D5 |
| M61 | 15 | Sandbox | The worker in an operating-system sandbox on Linux: no network, a read-only root, a scratch folder, its own account, limits on CPU, memory, processes and time, a hard kill; server and hosted mode fail closed | The two escapes M14 leaves open, the timeout and reflection, fail inside the sandbox | F18 | M60 |
| M62 | 15 | Tools in the sandbox | Python tools run in the sandbox, with files passed in one by one and keys left with the HTTP broker; the "tool author" right; PowerShell as D6 settles it | A tool author's tool can't reach the network or another workspace's files | F18 | M61, M51, D6 |
| M63 | 15 | SDK split | `NeuRail.Sdk` with what a widget author needs; contract packs for Media and Ontology; the analyzer packed with it; the SDK reference generated from the XML docs | A widget project builds against the SDK package alone | F28, F9 | M60 |
| M64 | 15 | Packages I: install | Signed widget packages: a signature check and a scan at install; the capabilities shown and granted; loaded in the sandbox; the Packages page and the install right | Install a sample package, grant what it uses, and run its widget in the sandbox | F18 | M61, M63 |
| M65 | 15 | Packages II: trust tiers | Signed, reviewed packages in process where an administrator allows it, never when hosted; guards around plugin code; a template and a guide for authors | One package runs in process on a laptop and in the sandbox on a server | F18 | M64 |
| M66 | 15 | Names; `formatVersion` 2 | Both names read; the new one written at `formatVersion` 2: type ids, setting keys, file names | A version 1 file opens, saves as version 2 and opens again; old setting keys still work | F29 | D17, `formatVersion` |

**Notes on the order**
- **Demos first (owner, 2026-12-21).** Data and ontology, assistants, guidance while editing, then runs and reuse come first. Brokers, labels, the memo, upgrades, the audit trail, members, roles, single sign-on, publishing, the sandbox and the SDK follow. The rows are the review's; only M22–M24 changed. The review's own order is in its §6.
- **M22–M24 come before the label policy (M39–M40), budgets (M42) and the sandbox (M61–M62).** Until those land, Confidential data still needs a local model (today's guard), an agent's tools are the project's approved tools and stay administrator-only, and agents are for local installs, not a hosted one. M40 adds the label policy's prompt-injection tests for agents; M62 moves their tools into the sandbox.
- **What the order costs.** Every widget built before M38 is migrated when the context breaks there, the Agent widget included. The runner split and versions (M27, M28) sit in the demo block because the run service (M29–M31) needs them, and M32–M35 need the run service.
- **Open decisions.** M18–M26 wait on none; M22 needs the package's licence check. D2 comes before M27, D8 before M32 and D4 before M39.
- The shortest path to a hosted install, by the conditions the review's D1 lists, is M14–M17, M27, M36–M42, M49–M51 and M53–M54: 17 milestones. It moves forward as a block if hosting becomes urgent.
- Hosting before community widgets (M53–M54 before M60–M65) is the review's recommendation on D1. The other answer swaps them.
- The provisioning service that creates, backs up, upgrades and bills installs is outside this repository and has no milestone. It needs the owner's choice of cloud and billing provider, and a plan of its own.
- **No new widget family is in the plan** (review D14, the owner's call). The widget work here is Excel as a table source (M18), the Agent widget (M23), the Workflow widget (M32), the media base (M43) and the merges (M47). A new family gets its rows after M26 once the owner names it. Candidates below without a mark stay candidates; so do a graph source (F15) and more kinds of source (F21).
- M66 moves earlier if another row needs `formatVersion` 2 first. M33's bundled export is the likely one.
- Rows from M18 are sized from the review, not from a design. Each iteration's own plan may split or merge them. M18.1 to M18.4 are the exception: they are sized from their design.
- **The graph editor comes before the ontology's layers (owner, 2026-12-21; DEC-126).** M19 to M21 land on it: a Data Table's own ontology is drawn by the same component, M20 changes how its save is stored, and M21's maps are its documents (the spec's §5.10). The other answer was after M21: the picture four milestones later, and screens added to a card map that is leaving.

**Every finding has a row:** F1 M14, M38 · F2 M14, M19 · F3 M14 · F4 M14 · F5 M14, M15, M51 · F6 M16, M47 · F7 M16 · F8 M32 · F9 M17, M63 · F10 M27, M36–M38, M60 · F11 M39, M40, M51 · F12 M15, M48, M55 · F13 M15, M16, M25, M26 · F14 M41, M42, M44 · F15 M18, M44 · F16 M28, M55–M59 · F17 M29–M31 · F18 M60–M62, M64, M65 · F19 M49–M52 · F20 M22–M24, M34, M36 · F21 M18.1–M18.4, M19–M21, M35 · F22 M32, M33 · F23 M27 · F24 M43 · F25 M16, M45, M46 · F26 M47 · F27 M42, M53 · F28 M63 · F29 M66

## Suggested for Iteration 2
- Document formats: PDF (PdfPig, Apache-2.0) and Word (DocumentFormat.OpenXml, MIT) parsers. Proves "new format = new parser, no widget change". → Iteration 1 (M7, R1.56)
- Canvas productivity: undo/redo, copy/paste, multi-select, duplicate, auto-layout, minimap.
- Streaming LLM responses into the output panel.
- Templates gallery: starter workflows (hello world, summarize a document) importable in one click. → Iteration 1 (Marketplace, R1.42)
- Dynamic ports, e.g. one input per prompt-template variable. Run Tool used named inputs instead (Iteration 1 M7, DEC-059), so ports that follow a property, and per-variable ports, stay here. Ports that follow an interface → M32 (planned).
- Tools (M7 security review, low): a memory limit and a cap on runs at once (cgroups or `prlimit` on Linux, Job Objects on Windows), killing detached processes with the run (a Job Object with kill-on-close, `unshare --pid --fork --kill-child`), a file-system sandbox, network isolation on Windows, and binding a tool's API keys to hosts through a proxy (Iteration 1 M7 refuses keys without hosts but doesn't limit where a tool sends them). → M61, M62 (planned).
- OCR for scanned PDF pages through a user-installed Tesseract (`[Requires("ocr")]` already reports it, R1.54), and LibreOffice for older Office formats (.doc, .ppt, .xls).
- Store files: default file types that follow the parsers (stores made before M7 offer `.md` and `.txt` unless edited), and a cap on the files and bytes one uploaded-files store may hold, for uploads and Save to Store (M7 security review, low).
- Parsers (M7 security review, low): stream the Word body and XLSX shared strings with `OpenXmlReader`, a lower `MaxCharactersInPart`, a page cap and a time limit per parse, so a small, highly compressed file can't take gigabytes of memory.
- Step Inspector: the Timeline tab (cut from Iteration 1, R1.53). → Iteration 2 (M12, absorbed by the Live Terminal)
- Iteration 1 audit and close reviews (2026-12-14), for Iteration 2's revisit. The first four bullets → Iteration 2 (§7); the expression parser goes with M11 (Q8), and the last bullet stays here until a milestone touches its code:
  - Widget analyzer: also ban `System.IO.Pipes`, `HttpListener` and the System.Xml loaders that take a path or URL (`XmlReader.Create(string)`, `XDocument.Load(string)`, `XmlDocument.Load(string)`, `XslCompiledTransform.Load(string)`), and catch `[DllImport]` on local functions.
  - Credentials saved before the plain-http rule: run the same check in Test and before a run, so an old row can't send its secret over http to a public host; make the rule a non-virtual host check (`localhost` or an IP literal, not any `*.localhost`), and treat a public Ollama URL as external for FCH5009 and the badge.
  - HTTPS certificate: delete leftover `*.tmp` files on start and keep the original error when the clean-up fails.
  - Duplicate: a stored workflow over the new count limits fails with 422 instead of being dropped.
  - One parser for Expression checks instead of the editor's `ExpressionCheck` tokenizer (Core API, the owner's call); whether `IWidgetCatalog` stays. The parser → M25 (planned).
  - Split `DocumentStoreEndpoints`, `ToolEndpoints` and `AccountService`; OAuth `RedirectUri` required outside Development; the upload limit from options; byte caps per stream for zip and PDF; a SHA-256 pin for the health check; clean-up of old reset-code mail; certificate renewal while running; a descriptor snapshot test for widget versions; `--blame-hang-timeout` in CI; a read-only root file system; lockout counted only when a code was issued; redaction of non-text outputs; cloud drives registered instead of hard-coded in `CloudDriveConnector`.

## Iterations 2 and 3 from the widget catalog (owner, 2026-12-09) → Iteration 3 for M12–M13.3
The owner's `docs/WIDGET_CATALOG.md` (Q21 in Iteration 1) continues the milestone numbering of Iteration 1. On 2026-12-17 the owner added M11.2 (Ontology) and M12 (Live Terminal) to Iteration 2, so Storyboard and Media became M13 and M14. On 2026-12-19 the owner dropped the Storyboard widget (DEC-084, superseding DEC-083) and replaced M13 and M14 with three media widgets, M13.1–M13.3, from the media widgets spec; the catalog's "Review and documents" became M12.2 Documents without Review (DEC-087), after a new M12.1 Artifact workspace (DEC-088). Iteration 3 is planned in `docs/iteration/iteration_3_2026-12-19.md` and ends with M14, an audit of development speed and cost (the number freed by the old M14 Media; DEC-090). Each milestone is one session and ends in a demo.

| M | Iteration | Goal | Adds | Demo |
|---|---|---|---|---|
| M10 | 2 (Data) → Iteration 2 | Data Source and Chat | Data Source (automatic parsing and chunking; the search index belongs to the store); Embedding Model; a search index in SQLite (vectors searched in process, no extension); Chat with sources; opt-in Memory; Confidential stores only to local assistants | The screenshot's CSV chat rebuilt on generic widgets; chat over a mixed folder, with citations |
| M11 | 2 (Data) → Iteration 2 (M11 and M11.1) | Data, numbers and Extract | Data Table (SQLite, SQL Server, CSV); Calculate; Extract; Chart; Spreadsheet Writer; the Start, End, If / Else and For Each shapes | Contracts turned into a table with Extract, totals joined with invoices, a chart and an .xlsx; If / Else flags a low margin |
| M11.2 | 2 (Data) → Iteration 2 | Ontology | Ontology in Core (LinkML subset, YAML and JSON, `$onto:`); the Ontologies page; the Data Map widget and editor; discovery and sample checks; QueryGuard; sensitivity per detail with SARIF export; trace and breakpoint plumbing in the base widget | Data Table and Data Source drafted into a Data Map; Chat joins both on confirmed links only |
| M12 | 2 (Data) → Iteration 3 (moved at the Iteration 2 close, owner 2026-12-18; R3.1 built as M12a–d, R3.24 remaining) | Live Terminal | coloured trace, Simple and Developer detail; pause, step over and into; replay with redaction; absorbs the Timeline tab | a run paused at a breakpoint, stepped and replayed masked |
| M12.1 | 3 (Creative) → Iteration 3 | Artifact workspace | working artifacts kept by workspace, project, workflow and widget, content-hashed and found again by operation keys, across sessions; fingerprints and a read-aware step cache; Artifacts and Decisions views; artifact lines in the Live Terminal; corrections as widget overrides (DEC-088) | a second run reuses everything; one changed file rebuilds only its dependants; a corrected Extract value applies on the next run |
| M12.2 | 3 (Creative) → Iteration 3 | Documents | Repeat Until (expression or model-judged); Document Writer (.docx with native charts, .pdf, .md); the shared rendering model M13.1 reuses; Deliver is Save to Store; no Review (DEC-087); draft and final runs with sampling (DEC-089) | a report written behind a judged Repeat Until, saved as .docx, .pdf and .md |
| M13.1 | 3 (Creative) → Iteration 3 | Storyboard parser and Presentation widget | shared storyboard parser; Presentation: workbook reading (multi-row headers, cached formulas, joins on MATCH ON), native charts and pivot tables, template layouts, Keep and Redraw images, simplified diagrams, speaker notes with beats as click animations; deck package hand-off (DEC-086); validation codes in the Step Inspector | two workbooks and a storyboard become a 10-slide steering committee deck with notes and a deck package; a wrong column name stops the run with the real headers listed |
| M13.2 | 3 (Creative) → Iteration 3 | Doodle Video widget | reads the deck package; optional video storyboard; scene and beat planning; audio-first timing with word timings; SVG line-art drawing of text, charts, diagrams and Keep images; voice, music ducking and captions; render plan; user-installed FFmpeg (DEC-053) with the readiness message | the M13.1 deck becomes a 4-minute 16:9 doodle video with captions; the video storyboard skips one slide and adds an intro |
| M13.3 | 3 (Creative) → Iteration 3 | Audio Narration widget | deck package or any document (PDF, DOCX, PPTX, TXT, MD, HTML); As written, Narrated and Summary; clean-up and spoken tables, charts and code; chapters and ID3 tags; optional narration notes and transcript | the same deck becomes an MP3 with a chapter per slide; a PDF report becomes a 6-minute spoken summary |

**Already decided:**
- Chunking is automatic inside Data Source. Document Loader keeps an optional Splitter port in Expert view.
- FFmpeg is never bundled (DEC-053).
- The Ontology (owner, 2026-12-17; `docs/superpowers/specs/2026-12-17-ontology-design.md`, DEC-069): a LinkML-subset document in `NeuRail.Core`, shared per workspace and referenced as `$onto:`; the Data Map widget is a view onto it; only confirmed links reach Chat or Assistant; generated queries pass QueryGuard. Versioned ontologies and OWL, SHACL and JSON-LD exports stay later.
- The media widgets (owner, 2026-12-19; `docs/superpowers/specs/2026-12-19-media-widgets-design.md`, DEC-084–DEC-087, Proposed): no Storyboard widget; users write storyboards outside NeuRail with an AI assistant, in one grammar read by one parser; Presentation hands a deck package (`deck` data type) to Doodle Video and Audio Narration; no built-in review step. Slide Builder is replaced by Presentation; Document Writer keeps to .docx, .pdf and .md. User guide: `docs/help/media-widgets.md`. DEC-083's Storyboard design is superseded.
- The Live Terminal (owner, 2026-12-17; DEC-070): trace entries and breakpoints live in `WidgetBase`, so every widget gets them; the plumbing lands in M11.2 and the terminal in M12.

**Open, for those iterations:**
- Which local voice and image models are licensed for the sovereign-AI default (P11)?
- The media spec's open questions (edited decks, DATA lines naming Data Tables or ontologies, local voice and vision models for Confidential runs, template as Word only or also an assistant skill, storyboard and video in different languages): defaults in `docs/superpowers/plans/2026-12-19-m13.1-plan.md` §12.
- Expert-view engine widgets for media (Speech, Audio Mixer, Doodle Renderer, Video Composer), SVG images in decks, cinematic video and Image Generator.

**Cut from M12.1b, for later (DEC-093):**
- Tidy names (readable artifact file names after a rename), the Windows long-path opt-in, drive ETags for OneDrive/SharePoint fingerprints, per-call-path pointers and artifact-to-artifact lineage edges; `scripts/devspeed.cs` moves to M14 with the audit it serves.
- Previews for PDF, audio and video artifacts (they download), and Regenerate and Choose for widgets other than Extract (the media widgets adopt inferences in M13.1–M13.3).

**Cut from M12.2, for later (DEC-094):**
- `.dotx` styles for Document Writer, image blocks in `DocumentPlan` (with M13.1's `DeckPlan`), and an embedded Unicode font for PDFs so accents and other scripts print (needs an OFL font: the owner's call).
- Draft profiles in workspace and project settings, the share and strategy pickers in the editor (with M13.1's first sampling widget), Render final in the background, a Draft/Final filter in the Artifacts view, and a zero-token or cheaper-model draft.

**Cut from M13.1, for later (DEC-096, plan §14):**
- Redraw and SIMPLIFY: reading a diagram with a vision model and rebuilding it from PowerPoint shapes (`box1…`, `arrow1…` elements with bounds); Redraw pictures stay pictures with FCH8208, and ON `box › label` reveals the picture.
- Build-by-category chart animations (a beat on `chart › Q3` reveals the whole chart), spelled numbers in the notes check, and the LibreOffice converter (a higher-fidelity handout and slide images; the handout uses the PDF writer).
- A store's sensitivity label carried to the widgets that read it (needs a Core change to `IDocumentStores`, the owner's call); Presentation's Sensitivity floor stands in until then.
- A deck preview in the Step Inspector and Artifacts view (slide list and thumbnails), and the Environment page naming Presentation for LibreOffice.

**Cut from M13.2, for later (DEC-097, plan §14):**
- Waiting for the owner: an OFL font in the Docker image so a minimal server has one (FCH8310 otherwise). (SkiaSharp frames with traced letters shipped in M13.4c.)
- Voice characters in the Check estimate per mode (the run terminal shows characters sent and reused; the estimate needs counts kept per run), sidechain ducking of the music (a constant −18 dB with fades for now) and a 30-minute check on music length, the system voice (Windows SAPI, macOS `say`), Redraw images as line drawings and diagrams drawn box by box (pictures fade in, D8), a plain .pptx as input (D5), panning to fresh space (D6), burned-in captions (D7), an icon library for SHOW (D4), a draft badge with the sample share ("DRAFT · 20 %").

**Cut from M13.3, for later (DEC-098, plan §5):**
- Corrections (Overrides) of Audio Narration's summary choices and chapter titles in the Decisions tab; the assistant's answers are frozen and rerun only when a chapter changes.
- A plain .pptx converted to a deck package (slides rendered to pictures) for Doodle Video and Audio Narration; Narration reads it as a document for now.
- Describing pictures without alt text and explaining code without an assistant (both need a model); Narration says a picture's caption or description, and a code example's language and length.

**Later (after M10):**
- Business mode: the Ask layer and the Planner.
- Recipes.
- Projects as widgets: a project's Start inputs and End results become ports, reusable in other projects. The artifact workspace already stores by definition and traces by call path, with corrections per use (`docs/superpowers/specs/2026-12-19-artifact-workspace-design.md` §13). → M32, M33 (planned).
- Agent and Tool widgets. → M23, M24 (planned).
- The Switch, Parallel, On Error and Wait shapes.
- Image Generator.
- Cloud rendering.
- SharePoint, Azure Blob and S3 store kinds.
- An out-of-process sandbox and signed packages for community widgets. → M60–M65 (planned).
- A community marketplace.
- Review and approval by several users (no built-in review step for now, DEC-087).
- Teams and roles. → M49–M52 (planned).

## Outputs (the "desired outputs" goal)
- Markdown/HTML report output with a sanitized preview.
- Word document output (DocumentFormat.OpenXml).
- PowerPoint presentation output (DocumentFormat.OpenXml).
- Table output: CSV and Excel (ClosedXML or OpenXml) with a grid preview.
- Charts inside outputs.

## Analysis engine
- Tabular data loader (CSV, Excel) and filter, aggregate and join widgets.
- Read-only SQL query widget with parameterized queries. *(Data Table, It 2 · M11; `{{item}}` and `$var:` bound as parameters in M11.2a.)*
- Cypher dialect for QueryGuard, with the first graph source (C2 of the M11.2 plan): `IQueryDialect` takes it without a Core change.
- Ontology, after the graph editor (its spec's non-goals, DEC-125): **the data view**, one circle per record as a graph database shows results, beside the model view; **kinds of a thing**, a second circle for a role such as Manager (`is_a` with a rule that picks its rows); keys made of several columns; details on a link; a route planner behind "Try a question"; the layout carried by an export.
- SQL Server redirects blocked before the login (iteration 2 audit): a local forwarder that dials only the pinned address, so a TDS routing reply never reaches another host. Today the redirect is refused after SqlClient has logged in there (SECURITY.md residual risk).
- Spreadsheet Writer keeps Confidential values when its store is labelled Confidential (iteration 2 audit): needs `IDocumentStores` to tell a widget a store's label; today it always masks them.
- QueryGuard in the editor as you type: the SQLite dialect already runs in the browser; SQL Server's diagnostics come from the server's Check.
- Query parameters from other properties than `{{…}}` and `$var:` fills, such as a typed parameter list on Data Table.
- Structured extraction: LLM → JSON schema → table.

## AI
- Embeddings and a local vector store; retrieval (RAG) chains. → Iteration 2 (M10)
- A chat interface for a workflow, with opt-in memory (P12): view and delete memories. → Iteration 2 (M10, M10.1)
- The Embedding Model widget (Expert view): a workflow that searches a store with another embedding model than the store's. A question's vector only matches vectors from the same model, so this needs one index per store and model. Moved from Iteration 2, M10.1 (owner, 2026-12-15).
- Agents and tools, only with allowlists, approvals and sandboxing (`SECURITY.md` §4). → M23, M24 (planned).
- More providers through `ICredentialKind`: Azure OpenAI (Entra ID), Anthropic, Google, AWS Bedrock. Anthropic → M22 (planned).

## From the owner's screenshots → Iteration 1 (Q11, R1.36–R1.42)
Assistants, Tools, Variables, API Keys, Document Stores, Executions, the Marketplace and Save as template are defined and planned in Iteration 1 (M6–M8). What stays here:
- Sharing templates between installs through an online marketplace.
- The workflow's `</>` panel: calling a workflow from outside, which needs the public API (see Platform). → M56 (planned).
- Agents that pick tools by themselves (see AI).

## Platform
- Community widget packages: load widget assemblies from NuGet packages or a plugins folder (admin-installed, signed). Guard plugin code first: widget constructors, property setters, `Validate()` and data converters, so a faulty plugin can't break an import or a run (DEC-020). → M64, M65 (planned).
- Widget analyzer for outside authors (DEC-052, DEC-063): pack `NeuRail.Analyzers` as a NuGet package (or into the SDK package) so a widget project gets NR1001–NR1005 with one reference; later, out-of-process isolation for community widgets. → M63 (planned).
- Docker and hosting (from M9): a published image on a registry with a signed SBOM; `read_only: true` with a `/tmp` tmpfs in `compose.yaml`; forwarded headers from configured known proxies behind a TLS proxy; a test-run of the image on the owner's machine once Docker is installed. → M53, M54 (planned).
- PostgreSQL provider; cloud deployment guides (Azure Container Apps, AWS ECS/App Runner); shared Data Protection key storage. The key storage and the guide → M53, M54 (planned); the provider stays here (review D11).
- Hosted version: one install per customer (owner, 2026-12-20), not one server shared by customers. A provisioning service outside the product creates, backs up and upgrades installs (`docs/architecture-review.md` §6, Phase 2). → M53, M54 (planned); the provisioning service has no milestone yet.
- Widget migrations (`IWidgetMigration`, `docs/WIDGET_GUIDE.md` §7) and Check's upgrade offer: Check lists widgets saved at an older version since M8 but can't upgrade them (Q11 cut list, DEC-060). → Iteration 4 shows what an upgrade changes (R4.17). Upgrading by choice, and staying on an older version, wait for the owner's version rules (`docs/architecture-review.md`, D18). → M45, M46 (planned). Shown since It 4 · M16 (DEC-120): opening and Check list each upgrade and what changed; declining one waits for review D18.
- Executions: compare runs of different workflows, export a run, and a retention age besides the per-workspace cap (DEC-032).
- Marketplace: share templates between installs (import and export of template files, a catalogue).
- From the M8 security review (Could): let a template's Use through only the widget errors a template is expected to have (missing file or setting) rather than every validator error; shorten published results as a run streams rather than when it is stored; audit run and template deletions with a count.
- From the M12d security review (Could, logged in M12e): a server-wide cap on paused runs (today a per-user cap and the pause limit bound them), and rate limits on the run-control endpoints (`POST …/runs/{runId}/step|step-into|continue|stop`; only the run's starter reaches them). The rate limits: done in Iteration 4 · M15 (R4.7, DEC-113). The cap on paused runs → M31 (planned).
- From the security review at the close of Iteration 3 (2026-12-21): require the workflow row (or cap per project) when a pin is stored; count trash in the artifact quota or purge the oldest first; compare the full hash before a file is reused or overwritten; mask the question, the evidence source and JSON property names of a Confidential artifact's preview; cap a tool's output file at the artifact limit, or stream it.
- From the M15 security review (2026-12-21, Should and Could left open): audit retention or a cap per workspace, since lifecycle rows are never pruned (saves are rate-limited meanwhile) → M48; a smaller request-size limit for Check than for a save; "Updated by" and "Started by" show the user name, which is the email address for accounts from setup: pick a display name before workspaces have members → M51; an administrator's path to audit rows without a workspace (sign-in events), which the workspace filter hides from every workspace → M48. Decided 2026-12-22: no audit row keeps the client address (DEC-127). For the owner: whether `project.exported`, `project.imported` and the other name-keyed events should switch to ids.
- From Iteration 4 (follow-ups at its close, 2026-12-21): a pinned table is always hinted, even where an ontology lowered a column, and a read of fewer than three values is never tagged by values; `DataTableQuery.TagByHints` sits on the widget-facing query (move it behind Infrastructure with AR-F10, M27); a Put declined during a refresh leaves the older artifact current without saying so; a project's description, labels and names aren't scanned for secrets at export; Check's offer to apply upgrades by choice (M45, M46); `scripts/devspeed.cs` (DEC-090's rebuild-against-reuse measure) was never written; `ArtifactViewsTests.NodeCard_ArtifactsAndCorrections_ShowABadgeThatOpensThem` fails now and then under the loaded full check and passes alone, cause not found (six other bUnit flakes were fixed at the close: they asserted before an async click or key handler finished; the pattern is common in `NeuRail.Web.Client.Tests`, so a pass that waits for each result, or a `ClickAndWait` helper, would end the flakes); the 34 code files over 400 lines in the size report, split when next changed.
- The ontology check still shares the runs' rate limit; move it to the editing budget if the ontology editor gets a live check. → Iteration 5 (R5.25).
- From Iteration 5 (follow-ups, 2026-12-22):
  - **First, from the audit:** SQLite itself as the second wall at run time: its authorizer, set on the connection a query runs on, refuses a column the ontology hasn't confirmed, whatever the check missed. Three rounds of review each found new forms, so the check alone isn't the last word (DEC-130). For SQL Server the same priority: check the names ScriptDom's tree holds, with the level each is looked for in (a join's `ON` sees only its own tables).
  - **Next, from the audit:** one function that writes a source, a path and a sheet one way, for every key a sensitivity label is found by (`OntologyLabels`, `OntologySampleChecker`, the save's lowering check); the known gap in `docs/SECURITY.md`.
  - **Refused without need, from the audit:** a collation's name after `COLLATE` and `AT TIME ZONE` on SQL Server, a named window (`OVER w … WINDOW w AS (…)`), and `GROUP BY` an output name on SQLite.
  - **From the audit:** leaving the ontology's text ends a run of typing, so Undo takes back one run (`OntologyEditorModel.EndTyping` has no caller in the text field); the widget guide's Data Map line, and "Pick a card on the map" in Check on data, still speak of cards; one `SelfLinkName`, `Snake` and column lookup in Core's `OntologyNames`; one time limit and one size budget for a whole Check on data.
  - **Speed:** opening an ontology of 150 things takes about 1.95 s, most of it reading its YAML in the browser (an ahead-of-time compiled client, or the read in slices); a box of 30 things drags at 43 frames a second.
  - **One rule for a column's strictest label:** `DataTableSource`, `OntologyLabels`, Check on data's `ColumnLabels` and `QuestionPreview` each work it out, with the table-name rule; move it to Core's `OntologySensitivity`, with a security review.
  - **Files:** a workbook's shared strings are streamed but have no limit of their own; a column whose header has no letters or digits is named by its position; a CSV cut at 2,000,000 characters isn't reported as cut.
  - **Graph:** Esc in the panel doesn't end a tried question or the focus; proposals keep their accent while a question is tried; with the "in use" warning the page scrolls slightly.
- `PromptQuoting` as a public Core helper for community widgets (needs the owner's OK, Core API): Widgets and the document introspector share it today by a linked source file (M12e).
- Cost estimate in money: prices per model and provider (M8 counts calls and tokens only). → M42 (planned).
- Re-runs (run history itself → Iteration 1, Executions); parallel branches; scheduling; running a workflow through the API with an API key. → M34, M57 and M56 (planned).
- Teams: multi-user workspaces, roles and invitations; passkeys and two-factor sign-in; OIDC. → M49–M52 (planned); passkeys and two-factor sign-in stay here.
- Codes by text message (owner decision Q17): verify the phone number in Profile and offer it next to email for password codes; it needs an SMS provider and the owner's choice of one.
- Export bundles that include uploaded files (`.flowchemy.zip`).
- Data export and delete-my-data.
- Observability: OpenTelemetry traces and metrics, with a local exporter by default.
- Documentation site generated from XML comments (DocFX). The SDK reference → M63 (planned).
- Internationalization; accessibility audit.
- MCP: expose workflows as MCP tools; an MCP client widget.
