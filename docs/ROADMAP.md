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
- Parsers (M7 security review, low): → Iteration 2 (§7) stream the Word body and XLSX shared strings with `OpenXmlReader`, a lower `MaxCharactersInPart`, a page cap and a time limit per parse, so a small, highly compressed file can't take gigabytes of memory.
- Step Inspector: the Timeline tab (cut from Iteration 1, R1.53). → M12 (Live Terminal)
- Iteration 1 audit and close reviews (2026-12-14), for Iteration 2's revisit: → Iteration 2 (§7, M10 revisit)
  - Widget analyzer: also ban `System.IO.Pipes`, `HttpListener` and the System.Xml loaders that take a path or URL (`XmlReader.Create(string)`, `XDocument.Load(string)`, `XmlDocument.Load(string)`, `XslCompiledTransform.Load(string)`), and catch `[DllImport]` on local functions.
  - Credentials saved before the plain-http rule: run the same check in Test and before a run, so an old row can't send its secret over http to a public host; make the rule a non-virtual host check (`localhost` or an IP literal, not any `*.localhost`), and treat a public Ollama URL as external for FCH5009 and the badge.
  - HTTPS certificate: delete leftover `*.tmp` files on start and keep the original error when the clean-up fails.
  - Duplicate: a stored workflow over the new count limits fails with 422 instead of being dropped.
  - One parser for Expression checks instead of the editor's `ExpressionCheck` tokenizer (Core API, the owner's call); whether `IWidgetCatalog` stays.
  - Split `DocumentStoreEndpoints`, `ToolEndpoints` and `AccountService`; OAuth `RedirectUri` required outside Development; the upload limit from options; byte caps per stream for zip and PDF; a SHA-256 pin for the health check; clean-up of old reset-code mail; certificate renewal while running; a descriptor snapshot test for widget versions; `--blame-hang-timeout` in CI; a read-only root file system; lockout counted only when a code was issued; redaction of non-text outputs; cloud drives registered instead of hard-coded in `CloudDriveConnector`.

## Iterations 2 and 3 from the widget catalog (owner, 2026-12-09)
M10–M12 → Iteration 2 (`docs/iteration/iteration_2_2026-12-17.md`).
The owner's `docs/WIDGET_CATALOG.md` (Q21 in Iteration 1) continues the milestone numbering of Iteration 1. Each milestone is one session and ends in a demo.

| M | Iteration | Goal | Adds | Demo |
|---|---|---|---|---|
| M10 | 2 (Data) | Data Source and Chat | Data Source (automatic parsing and chunking; the search index belongs to the store); Embedding Model; a SQLite vector index; Chat with sources; opt-in Memory; Confidential stores only to local assistants | The screenshot's CSV chat rebuilt on generic widgets; chat over a mixed folder, with citations |
| M11 | 2 (Data) | Data, numbers and Extract | Data Table (SQLite, SQL Server, CSV); Calculate; Extract; Chart; Spreadsheet Writer; the Start, End, If / Else and For Each shapes | Contracts turned into a table with Extract, totals joined with invoices, a chart and an .xlsx; If / Else flags a low margin |
| M11.1 | 2 (Data) | Ontology: describe your data and how it connects | `NeuRail.Core.Ontology` (LinkML subset, YAML and JSON, FCH7xxx validation in the browser and on the server); Ontologies workspace page and `$onto:` references; Data Map widget with a Simple map and an Advanced YAML/JSON editor; introspectors for SQLite, SQL Server, CSV/Excel and Document Stores; context pack in Chat and Assistant (DEC-065, design: `docs/superpowers/specs/2026-12-17-ontology-design.md`) | Invoices (Data Table) and contracts (Data Source) linked on a Data Map; Chat joins them on confirmed links; a typo in the YAML is underlined at once |
| M12 | 2 (Data) | Live Terminal: watch the workflow as it runs | A terminal panel fed by the `TraceRaised` events and checkpoints that M11.1 adds to the base widget: pretty-printed lines with colours, icons and indentation per step and nesting (inputs, outputs, decisions, queries, warnings, "needs you" prompts answered inline); Simple and Developer detail; breakpoints that pause, Continue, Step over and Step into inner checkpoints; replay of past runs from Executions; secrets redacted; absorbs the Step Inspector's cut Timeline tab | Contracts and invoices run with a breakpoint on Chat: the terminal shows each step in colour, pauses before the query, the user steps through and continues; the same run replays from Executions |
| M13 | 3 (Creative) | Storyboard, review and documents | Storyboard; Review with partial re-run; Repeat Until; Slide Builder on a template; Document Writer; Deliver to a read-and-add store | Documents become a storyboard behind a Proof Reader gate; one scene is tweaked and only it re-runs; a deck is saved to the store |
| M14 | 3 (Creative) | Media and the doodle video | Speech; Audio Mixer; a Doodle Renderer that traces PPTX shapes; Video Composer with a user-installed FFmpeg (DEC-053) and the readiness message | Use case 1: the architecture deck from a store becomes a narrated doodle video |

**Already decided:**
- Chunking is automatic inside Data Source. Document Loader keeps an optional Splitter port in Expert view.
- FFmpeg is never bundled (DEC-053).
- Live Terminal (owner, 2026-12-17): a new M12 in Iteration 2; the creative milestones move to M13 and M14. Trace and breakpoint plumbing comes first, in the base widget in M11.1.
- Ontology (owner, 2026-12-17): a new M11.1 after M11; structured data keeps the name Data Table; LinkML subset; shared edits in place with a warning (DEC-065).

**Open, for those iterations:**
- Is Storyboard the right single intermediate for all media, or does Slide Builder need a richer Outline type?
- Which local voice and image models are licensed for the sovereign-AI default (P11)?
- Does Human Review need approval by several users at first?

**Later (after M10):**
- Business mode: the Ask layer and the Planner.
- Recipes.
- Agent and Tool widgets.
- The Switch, Parallel, On Error and Wait shapes.
- Image Generator.
- Cloud rendering.
- SharePoint, Azure Blob and S3 store kinds.
- An out-of-process sandbox and signed packages for community widgets.
- A community marketplace.
- Review and approval by several users.
- Teams and roles.

## Outputs (the "desired outputs" goal)
- Markdown/HTML report output with a sanitized preview.
- Word document output (DocumentFormat.OpenXml).
- PowerPoint presentation output (DocumentFormat.OpenXml).
- Table output: CSV and Excel (ClosedXML or OpenXml) with a grid preview.
- Charts inside outputs.

## Analysis engine
- Tabular data loader (CSV, Excel) and filter, aggregate and join widgets.
- Read-only SQL query widget with parameterized queries.
- Structured extraction: LLM → JSON schema → table.

## AI
- Embeddings and a local vector store; retrieval (RAG) chains.
- A chat interface for a workflow, with opt-in memory (P12): view and delete memories.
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
- Widget migrations (`IWidgetMigration`, `docs/WIDGET_GUIDE.md` §7) and Check's upgrade offer: Check lists widgets saved at an older version since M8 but can't upgrade them (Q11 cut list, DEC-060).
- Executions: compare runs of different workflows, export a run, and a retention age besides the per-workspace cap (DEC-032).
- Marketplace: share templates between installs (import and export of template files, a catalogue).
- From the M8 security review (Could): let a template's Use through only the widget errors a template is expected to have (missing file or setting) rather than every validator error; shorten published results as a run streams rather than when it is stored; audit run and template deletions with a count.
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
