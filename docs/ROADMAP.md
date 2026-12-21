# Roadmap

Candidate work grouped by theme. `/iteration-new` pulls items from here and marks them "→ Iteration N". The order is a suggestion; the owner decides.

## Suggested for Iteration 2
- Document formats: PDF (PdfPig, Apache-2.0) and Word (DocumentFormat.OpenXml, MIT) parsers. Proves "new format = new parser, no widget change". → Iteration 1 (M7, R1.56)
- Canvas productivity: undo/redo, copy/paste, multi-select, duplicate, auto-layout, minimap.
- Streaming LLM responses into the output panel.
- Templates gallery: starter workflows (hello world, summarize a document) importable in one click. → Iteration 1 (Marketplace, R1.42)
- Dynamic ports, e.g. one input per prompt-template variable. Run Tool used named inputs instead (Iteration 1 M7, DEC-059), so ports that follow a property, and per-variable ports, stay here.
- Tools (M7 security review, low): a memory limit and a cap on runs at once (cgroups or `prlimit` on Linux, Job Objects on Windows), killing detached processes with the run (a Job Object with kill-on-close, `unshare --pid --fork --kill-child`), a file-system sandbox, network isolation on Windows, and binding a tool's API keys to hosts through a proxy (Iteration 1 M7 refuses keys without hosts but doesn't limit where a tool sends them).
- OCR for scanned PDF pages through a user-installed Tesseract (`[Requires("ocr")]` already reports it, R1.54), and LibreOffice for older Office formats (.doc, .ppt, .xls).
- Store files: default file types that follow the parsers (stores made before M7 offer `.md` and `.txt` unless edited), and a cap on the files and bytes one uploaded-files store may hold, for uploads and Save to Store (M7 security review, low).
- Parsers (M7 security review, low): stream the Word body and XLSX shared strings with `OpenXmlReader`, a lower `MaxCharactersInPart`, a page cap and a time limit per parse, so a small, highly compressed file can't take gigabytes of memory.
- Step Inspector: the Timeline tab (cut from Iteration 1, R1.53). → Iteration 2 (M12, absorbed by the Live Terminal)
- Iteration 1 audit and close reviews (2026-12-14), for Iteration 2's revisit. The first four bullets → Iteration 2 (§7); the expression parser goes with M11 (Q8), and the last bullet stays here until a milestone touches its code:
  - Widget analyzer: also ban `System.IO.Pipes`, `HttpListener` and the System.Xml loaders that take a path or URL (`XmlReader.Create(string)`, `XDocument.Load(string)`, `XmlDocument.Load(string)`, `XslCompiledTransform.Load(string)`), and catch `[DllImport]` on local functions.
  - Credentials saved before the plain-http rule: run the same check in Test and before a run, so an old row can't send its secret over http to a public host; make the rule a non-virtual host check (`localhost` or an IP literal, not any `*.localhost`), and treat a public Ollama URL as external for FCH5009 and the badge.
  - HTTPS certificate: delete leftover `*.tmp` files on start and keep the original error when the clean-up fails.
  - Duplicate: a stored workflow over the new count limits fails with 422 instead of being dropped.
  - One parser for Expression checks instead of the editor's `ExpressionCheck` tokenizer (Core API, the owner's call); whether `IWidgetCatalog` stays.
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
| (was M14) | 3 (Creative): removed from Iteration 3 by the owner on 2026-12-20; a candidate again. Iteration 4 reuses the number | Developer speed and cost audit | `scripts/devspeed.cs` against the M12.1 baseline; every milestone of Iterations 1–3 reviewed for time, clicks, reruns and tokens; quick wins fixed (DEC-090) | the demo workflows' warm runs and drafts compared with the baseline |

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
- Projects as widgets: a project's Start inputs and End results become ports, reusable in other projects. The artifact workspace already stores by definition and traces by call path, with corrections per use (`docs/superpowers/specs/2026-12-19-artifact-workspace-design.md` §13).
- Agent and Tool widgets.
- The Switch, Parallel, On Error and Wait shapes.
- Image Generator.
- Cloud rendering.
- SharePoint, Azure Blob and S3 store kinds.
- An out-of-process sandbox and signed packages for community widgets.
- A community marketplace.
- Review and approval by several users (no built-in review step for now, DEC-087).
- Teams and roles.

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
- SQL Server redirects blocked before the login (iteration 2 audit): a local forwarder that dials only the pinned address, so a TDS routing reply never reaches another host. Today the redirect is refused after SqlClient has logged in there (SECURITY.md residual risk).
- Spreadsheet Writer keeps Confidential values when its store is labelled Confidential (iteration 2 audit): needs `IDocumentStores` to tell a widget a store's label; today it always masks them.
- QueryGuard in the editor as you type: the SQLite dialect already runs in the browser; SQL Server's diagnostics come from the server's Check.
- Query parameters from other properties than `{{…}}` and `$var:` fills, such as a typed parameter list on Data Table.
- Structured extraction: LLM → JSON schema → table.

## AI
- Embeddings and a local vector store; retrieval (RAG) chains. → Iteration 2 (M10)
- A chat interface for a workflow, with opt-in memory (P12): view and delete memories. → Iteration 2 (M10, M10.1)
- The Embedding Model widget (Expert view): a workflow that searches a store with another embedding model than the store's. A question's vector only matches vectors from the same model, so this needs one index per store and model. Moved from Iteration 2, M10.1 (owner, 2026-12-15).
- Agents and tools, only with allowlists, approvals and sandboxing (`SECURITY.md` §4).
- More providers through `ICredentialKind`: Azure OpenAI (Entra ID), Anthropic, Google, AWS Bedrock.

## From the owner's screenshots → Iteration 1 (Q11, R1.36–R1.42)
Assistants, Tools, Variables, API Keys, Document Stores, Executions, the Marketplace and Save as template are defined and planned in Iteration 1 (M6–M8). What stays here:
- Sharing templates between installs through an online marketplace.
- The workflow's `</>` panel: calling a workflow from outside, which needs the public API (see Platform).
- Agents that pick tools by themselves (see AI).

## Platform
- Community widget packages: load widget assemblies from NuGet packages or a plugins folder (admin-installed, signed). Guard plugin code first: widget constructors, property setters, `Validate()` and data converters, so a faulty plugin can't break an import or a run (DEC-020).
- Widget analyzer for outside authors (DEC-052, DEC-063): pack `NeuRail.Analyzers` as a NuGet package (or into the SDK package) so a widget project gets NR1001–NR1005 with one reference; later, out-of-process isolation for community widgets.
- Docker and hosting (from M9): a published image on a registry with a signed SBOM; `read_only: true` with a `/tmp` tmpfs in `compose.yaml`; forwarded headers from configured known proxies behind a TLS proxy; a test-run of the image on the owner's machine once Docker is installed.
- PostgreSQL provider; cloud deployment guides (Azure Container Apps, AWS ECS/App Runner); shared Data Protection key storage.
- Hosted version: one install per customer (owner, 2026-12-20), not one server shared by customers. A provisioning service outside the product creates, backs up and upgrades installs (`docs/architecture-review.md` §6, Phase 2).
- Widget migrations (`IWidgetMigration`, `docs/WIDGET_GUIDE.md` §7) and Check's upgrade offer: Check lists widgets saved at an older version since M8 but can't upgrade them (Q11 cut list, DEC-060). → Iteration 4 shows what an upgrade changes (R4.17). Upgrading by choice, and staying on an older version, wait for the owner's version rules (`docs/architecture-review.md`, D18).
- Executions: compare runs of different workflows, export a run, and a retention age besides the per-workspace cap (DEC-032).
- Marketplace: share templates between installs (import and export of template files, a catalogue).
- From the M8 security review (Could): let a template's Use through only the widget errors a template is expected to have (missing file or setting) rather than every validator error; shorten published results as a run streams rather than when it is stored; audit run and template deletions with a count.
- From the M12d security review (Could, logged in M12e): a server-wide cap on paused runs (today a per-user cap and the pause limit bound them), and rate limits on the run-control endpoints (`POST …/runs/{runId}/step|step-into|continue|stop`; only the run's starter reaches them). → Iteration 4 (the rate limits, R4.7).
- `PromptQuoting` as a public Core helper for community widgets (needs the owner's OK, Core API): Widgets and the document introspector share it today by a linked source file (M12e).
- Cost estimate in money: prices per model and provider (M8 counts calls and tokens only).
- Re-runs (run history itself → Iteration 1, Executions); parallel branches; scheduling; running a workflow through the API with an API key.
- Teams: multi-user workspaces, roles and invitations; passkeys and two-factor sign-in; OIDC.
- Codes by text message (owner decision Q17): verify the phone number in Profile and offer it next to email for password codes; it needs an SMS provider and the owner's choice of one.
- Export bundles that include uploaded files (`.flowchemy.zip`).
- Data export and delete-my-data.
- Observability: OpenTelemetry traces and metrics, with a local exporter by default.
- Documentation site generated from XML comments (DocFX).
- Internationalization; accessibility audit.
- MCP: expose workflows as MCP tools; an MCP client widget.
