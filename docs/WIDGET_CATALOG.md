# NeuRail Widget Catalog: Reusable Widgets for Creative Workflows

Dec 9, 2026 · @Manish Singh

## How to use this document

This document is the owner's brief for widget development in NeuRail (repo `mksonline/NeuRail`); the **Updated delivery plan** section replaces the open milestone rows (M4–M9) in `docs/iteration/iteration_1_2026-11-15.md`.

**For a new Claude Code session**

1. Read the repo first (`CLAUDE.md`, `docs/iteration/README.md`, the iteration file, `docs/ARCHITECTURE.md`, `docs/WIDGET_GUIDE.md`, `docs/SECURITY.md`, `docs/DECISIONS.md`). Where this document and the repo disagree on names or syntax, the repo wins (for example `CredentialRef`, `LLM Chat`, `$var:`); where they disagree on scope, this document wins.
2. As of 7 December 2026, milestones M1–M3.6 of Iteration 1 are done, including the Variables, API Keys and Document Stores pages (M3.4–M3.6, DEC-041 to DEC-043). Keep them; this document only adds to them.
3. Replace the open rows M4–M9 of the iteration file's milestone table with the **Updated delivery plan** (M4–M13), and record the new decisions in `docs/DECISIONS.md` as Proposed.
4. Fold the widget contract into `docs/WIDGET_GUIDE.md` and `docs/ARCHITECTURE.md`, and the security rules into `docs/SECURITY.md`, in the milestone that builds them.
5. Keep the principles' conflict order: security, privacy and legal first; then correctness and round-trip; extensibility; minimalism; UX; token cost.

> **Media update (owner, 2026-12-19; DEC-084–DEC-087, Proposed).** NeuRail has no Storyboard widget and no built-in review step. Wherever this catalog shows Storyboard, Storyboard Writer, the `Storyboard` port type, Human Review, the review loop, Slide Builder, Speech, Audio Mixer, Doodle Renderer or Video Composer as palette widgets, the **media widgets spec** (`docs/superpowers/specs/2026-12-19-media-widgets-design.md`) wins: users write storyboards outside NeuRail with an AI assistant, and the Presentation, Doodle Video and Audio Narration widgets build from them, chained by a deck package. Those sections stay as background for the engine design.

> **Workflow as widget update (owner, 2026-12-24; DEC-135).** A workflow used as a widget inside another is out of the plan. Wherever this catalog shows Subflow (Tier 4, the Composite row of the patterns table, "Defaults that remove wiring"), no milestone builds it, and the owner comes back to it if it is needed. Those lines stay as background.

> **Widgets, agents and the Hub (owner, 2026-12-25; DEC-159 to DEC-166).** The palette is now 26 widgets in four groups: Gather, Think, Shape, Steer. Wherever this catalog names other palette widgets or groups (Ask AI, Role, Create, Deliver, Start, End, Text Input, Prompt Template) or a price, the design `docs/superpowers/specs/2026-12-25-widgets-and-hub-design.md` holds. Those lines stay as background.

**Notation.** For readability this document writes placeholders as `{{...}}` in prose and examples. In the product they are the repo's reserved signs: `$var:Name` for static and runtime variables, `$api:Name` for API keys (only in properties that send the value to a server), and `$store:Name` for document stores (with the path in a separate field). Math and conditions live in Expression fields (see **Variables and expressions**).

## Two views: Designer and Expert

Workflow designers see fourteen smart widgets and nine flowchart shapes that describe business intent; the 40-plus engine widgets in the rest of this doc sit underneath and appear only in Expert view.

![Data Source widget: eight engine steps hidden behind one box](images/widget-catalog/data-source.png)

The designer connects a document store and gets Knowledge out; file types, parsers, OCR, transcription and chunking are decided inside the box.

|  | Designer view | Expert view |
| --- | --- | --- |
| Who | business analysts, trainers, content owners | developers, solution architects |
| Thinks about | sources, variables, math, prompts and skills, storyboard, outputs | parsers, splitters, embeddings, providers, encoders |
| Sees | 14 smart widgets and 9 flowchart shapes, plain-language questions, Auto chips | every engine widget, port and property |
| Switching | any workflow opens in either view; "Open inside" on a smart widget expands it into its engine widgets | "Group as smart widget" turns a chain into a reusable designer widget |

## Designer palette in plain language

A non-technical designer builds every workflow in this doc from fourteen smart widgets and nine flowchart shapes, grouped by what they think about: data, numbers, AI, storytelling, outputs and flow.

| Group | Widget | The user decides | Handled automatically | Engine widgets inside |
| --- | --- | --- | --- | --- |
| Data | Data Source | which document store, folder or file; optional filter such as "only slides" | detects each file type, reads text, notes and slide shapes, OCR for scans, transcripts for audio and video, tables from sheets, chunking, indexing, re-indexing when files change | File Source, Connector Source, Document Loader, Text Splitter, Embedding Model, Vector Store, Vision Analyzer, Speech to Text |
| Data | Data Table | which database, sheet or API, and which table or plain-language question ("orders this year") | connection, query, paging, type detection | Connector Source, Table Query |
| Data | Extract | the fields wanted, by example, description or an existing table | output schema, validation, source citation per value | Extractor, LLM Call (JSON mode) |
| Numbers | Variables | names, types, defaults, and which ones to ask at run time | scoping, validation, live values on the canvas | run inputs, constants, Set Variable |
| Numbers | Calculate | spreadsheet-style formulas, "match Orders.SKU to Costs.SKU", group by month | join type, type conversion, safe evaluation | Join Tables, Compute, Aggregate, Filter and Sort, Pivot |
| AI | Brief | what to do, in plain words, with `{{variables}}` and @-mentions of inputs | versions, comparison of runs, prompt assembly | Prompt Template |
| AI | Role | pick a role card (Data Analyst, Creative Artist, Proof Reader…) and two or three dials | the role's hidden skill pack: instructions, references, checks | Skill files |
| AI | Ask AI | which Brief and Role to use; answer as text, list, table or JSON | model choice, output schema, retries | LLM Call, Summarizer, Classifier |
| AI | Chat | which knowledge to chat over; whether to show sources | retrieval, memory, tools, follow-up questions | Chat with Data, Memory, Agent, Tool widgets |
| Story | Storyboard | format, audience, length, tone, speakers; a Brief and a Role | scene schema, timing, source citations | Storyboard Writer |
| Story | Review | who looks, and what they may tweak (Brief, Role, story scenes) | pausing, side-by-side compare, re-running only what changed | Human Review |
| Outputs | Chart | the question or the columns to show | chart type, theme, native chart spec | Chart Builder |
| Outputs | Create | output type (podcast, doodle video, slides, document, spreadsheet), template, voice, style | rendering, timing, encoding, file format | Speech, Audio Mixer, Image Generator, Doodle Renderer, Video Composer, Slide Builder, Document Writer, Spreadsheet Writer |
| Outputs | Deliver | where results go: back to the store, email, download, another system as JSON | file naming, versioning | Output |
| Flow | Flowchart shapes | Start, End, If / Else, Switch, For Each, Repeat Until, Parallel, On Error, Wait | see Flowchart widgets below | Map, Merge, Router, Trigger |

**Design rules for the designer view**

- **Plain questions, not parameters.** Properties read "How long should the video be?" and "Who is watching?", never "chunk size" or "top K".
- **Auto by default, visible on request.** Technical settings show as an **Auto** chip; clicking it reveals the chosen value and why, and switching to Expert view shows the engine widgets.
- **One AI choice.** The user picks their AI once in workspace settings; every widget shows "Uses: GPT-4o (workspace default)" and may override it.
- **Ports by meaning.** Port names are Knowledge, Table, Story, Text and File, coloured consistently; a wrong link snaps to the nearest valid one or explains why it does not fit.
- **Show, don't describe.** Every widget previews its last result in place: files found, a table's first rows, the storyboard scenes, the first slide.

## Requirements and readiness

Users never configure FFmpeg, OCR engines, drivers or models themselves; widgets declare what they need, NeuRail detects it, and a missing item becomes a plain-language warning that never blocks designing.

**How it works**

1. Each engine widget declares its requirements in code, for example `[Requires("ffmpeg", MinVersion = "6.0", Purpose = "video and audio files", Alternative = "cloud-render")]`.
2. A designer widget collects only the requirements of the options chosen: Create set to Slides needs nothing extra; set to Doodle video it needs FFmpeg.
3. A detector checks the machine (PATH, known install folders, driver registry, model folder) when the workspace opens and when a requirement changes.
4. A missing item shows as an amber badge on the widget, "1 thing to set up", and the Run button lists it in a readiness checklist.
5. Design always continues. Only the branch that needs the missing item is blocked at run time; other branches still run.

**What the user sees**

> **Video creation needs FFmpeg.** FFmpeg is a free tool that turns images and sound into video files. It is not installed on this computer. \[Show me how to install\] · \[Use cloud rendering instead\] · \[Check again\]

File-level readiness appears on Data Source: "12 of 14 files ready. 2 scanned PDFs need text recognition (OCR). \[Install OCR\] · \[Use AI vision instead\] · \[Skip these files\]".

**Common requirements**

| Needed for | Component | Kind | If missing |
| --- | --- | --- | --- |
| Video and podcast files | FFmpeg | external tool, installed by the user | install guide, or cloud rendering |
| Scanned PDFs and photos of text | Tesseract OCR | external tool | vision-capable AI model, or skip those files |
| Old .ppt, .doc and .xls files | LibreOffice, headless | external tool | skip with a note, or ask for the modern format |
| Transcribing audio and video | Whisper model | local model download | cloud speech service |
| Offline voices | Piper voice files | local model download | cloud voice service |
| Oracle, DB2 and similar databases | vendor driver | driver | admin-installed driver |
| Local image generation | GPU and an image model | hardware and model | cloud image service, or line-art-only doodles |
| Any AI step | a model and its credential | workspace setting | admin chooses a model once for the workspace |

An **Environment** page for admins lists every component with its detected version and which workflows depend on it. NeuRail does not bundle tools whose licences the dependency policy forbids (FFmpeg is LGPL or GPL); the user installs them, and NeuRail only calls them as external programs.

## Variables, API Keys and Document Stores

The three pages built in M3.4–M3.6 are the right foundation: widgets refer to them only by reserved signs, so nothing sensitive sits in a widget, an export or a template. The widget design keeps everything they do and adds the rules below.

| Section | Reference | Already built (M3.4–M3.6) | Added by this design |
| --- | --- | --- | --- |
| Variables | `$var:Name` | static and runtime kinds; type inferred (Text, Number, Yes/no); values up to 4000 characters that can't contain `$var:` or `$api:`; usage shown before delete | Expression fields that read variables; Start inputs and Set Variable write runtime variables; key-like values refused with "store this under API Keys"; values inserted into prompts as quoted data; never a delivery destination unless the admin allow-lists it; per-run caps on sends, loop rounds and list size |
| API Keys | `$api:Name` | value encrypted by `ApiKeyVault`, replaced but never read back; allowed only in properties a widget marks as sending the value to a server; filled in on the server after validation | **host binding:** each key lists the hosts it may go to, the send-to-server mark names the property's target host, and the engine fills the key only when they match; usage limits per key (spend or tokens per month, requests per minute); audit entries for refused attempts |
| Document Stores | `$store:Name` plus a path field | local folder, network share and OneDrive; administrator roots and the path guard; read, or read and add (never overwrite or delete); file types and size limit; Browse and Test | the search index belongs to the store, built once and shared by every workflow; a **sensitivity label** (Public, Internal, Confidential): Confidential content may only go to local credentials and assistants; readiness status (OCR, LibreOffice) on the store page; database stores later |

**Rules that stay as the repo has them**

- Credentials (whole model servers) and Assistants stay separate from API Keys (R1.39). The workspace's default AI is an Assistant name, never a key.
- Missing references are reported on import and before a run the way the repo already does for variables and keys; new widget fields reuse that check.
- A widget's store field holds `$store:Name` and a separate field holds the path (DEC-043), so the path guard checks every path.

## Design goals and the widget contract

Underneath the designer palette, about 45 generic engine widgets cover chat-with-data, multi-source analytics with charts, podcasts, doodle videos and template-based decks, because every workflow shares one front half (ingest, understand) and differs only in its back half (render). The screenshot's seven provider-specific nodes collapse into five generic ones.

**Design rules**

- **One widget per job, provider as a property.** `Chat Model` with Provider = OpenAI, Azure OpenAI, Ollama or Echo, not a `ChatOpenAI` widget. This maps directly onto `IChatClient` and keeps the palette small (P10).
- **One loader for every format.** `Document Loader` picks a parser by MIME type (PDF, DOCX, PPTX, XLSX, CSV, HTML, MD, audio via transcription), instead of `Csv File`, `Pdf File` and so on.
- **Two widget kinds.** *Provider widgets* output a configured object passed by reference (Chat Model, Embedding Model, Splitter, Memory, Retriever). *Data widgets* run and output data (Documents, Table, Storyboard, Assets). The screenshot already mixes both: the splitter feeds the CSV node as an object, while the CSV node emits documents.
- **A shared creative intermediate.** Every media workflow goes through a `Storyboard` (ordered scenes). Podcast, video and deck renderers all consume it, so new outputs are new renderers, not new pipelines.
- **Typed ports, coloured by type.** The canvas only allows a link when the types match or a registered adapter exists.

**Every widget declares**

| Part | What it holds | Notes |
| --- | --- | --- |
| Identity | type key, display name, category, icon, version | version drives JSON migration (P8) |
| Input ports | name, port type, required, single or many | required ports show `*`, as in the screenshot |
| Output ports | name, port type | a widget may expose several (e.g. Answer and Sources) |
| Properties | typed fields: text, number, slider, select, toggle, file, template, JSON, credential reference | rarely used fields go in the collapsed **Additional Parameters** group |
| Run behaviour | validate, execute (streaming progress), emit outputs | base class adds caching by input hash, cancellation and token or cost estimate |

Credentials are never a widget or a port: a property holds a reference into the credential vault, as `mks-openai-key` does today.

```csharp
[Widget("chat-model", Category = "Models", Name = "Chat Model")]
public sealed class ChatModelWidget : ProviderWidget<IChatClient>
{
    [Input("cache", PortType.Cache)] public ICache? Cache { get; set; }
    [Property("provider", PropKind.Select, Options = "openai,azure-openai,ollama,echo")] public string Provider { get; set; } = "ollama";
    [Property("credential", PropKind.Credential)] public string? Credential { get; set; }
    [Property("model", PropKind.Select)] public string Model { get; set; } = "llama3.1";
    [Property("temperature", PropKind.Slider, Min = 0, Max = 2, Advanced = true)] public double Temperature { get; set; } = 0.7;
    [Output("model", PortType.ChatModel)] public override IChatClient Build() => ChatClientFactory.Create(this);
}
```

## Widget SDK: base class, security and patterns

Every widget, core or community, derives from one abstract `WidgetBase` that owns the run lifecycle, security, secrets, memory, validation and rendering metadata, so a widget author writes only declarations and one `ExecuteCoreAsync` method.

**Class layers**

| Layer | Type | Responsibility |
| --- | --- | --- |
| Contract | `IWidget`, `IPortProvider`, `IPropertyProvider`, `IRequirementProvider` | stable interfaces the engine and the community code against; versioned with semantic versioning |
| Abstract base | `WidgetBase` | sealed `RunAsync` lifecycle, input resolution, output validation, caching, metering, cancellation, disposal |
| Family bases | `SourceWidgetBase`, `TransformWidgetBase`, `LlmWidgetBase`, `RendererWidgetBase`, `ControlWidgetBase`, `ProviderWidgetBase<T>` | family behaviour: paging for sources, prompt and role assembly for LLM widgets, temp-file handling for renderers, branching for control widgets |
| Concrete widget | e.g. `ProofReaderWidget` | attributes plus `ExecuteCoreAsync`; nothing else |

**Run lifecycle (sealed in the base)**

1. Check requirements and capabilities; stop with a plain-language message if one is missing.
2. Resolve inputs: apply fan-in merge rules and adapters, pass immutable copies.
3. Validate properties and expressions; resolve variables.
4. Look up the cache by a hash of inputs and properties; return the cached result on a hit.
5. Call `ExecuteCoreAsync` inside the sandbox with quotas for time, memory, tokens and output size.
6. Validate outputs against their port types and schemas; redact secret patterns.
7. Emit outputs, progress events and a run record; dispose resources and delete run-scoped temp files, even on failure or cancellation.

**Security rules enforced by the base and the host**

- **No raw I/O.** Widgets get services only through `IWidgetContext`: a brokered HTTP client limited to the hosts the widget declares, a file store scoped to the run's folder, and a process runner limited to declared executables such as `ffmpeg`. Direct `HttpClient`, `File`, `Process`, reflection emit and environment access are banned.
- **Compile-time checks.** A Roslyn analyzer package fails the build of any widget assembly that uses a banned API, and the marketplace re-runs it before listing.
- **Runtime isolation.** .NET has no in-process security sandbox (an `AssemblyLoadContext` isolates loading, not permissions), so community widgets run in a separate low-privilege worker process or container and talk to the host over a narrow message channel. Core widgets run in-process.
- **Declared capabilities.** A widget's manifest lists network hosts, executables, GPU use and data scopes. The user sees them on install, as on a phone app, and the host refuses anything undeclared.
- **Secrets only as handles.** Properties hold a `CredentialRef`, `StoreRef` or `VariableRef` (names only), never a value. The value is resolved at the last moment inside the brokered client (for example an HTTP handler adds the API key header), so widget code never sees it. Secrets are never serialised to workflow JSON, logs, previews or outputs, and outputs are scanned for secret patterns.
- **Keys stay with their hosts; Confidential stays local.** The brokered client attaches a key only for the hosts that key allows, and the engine refuses to send content from a Confidential store to a key marked external (see Variables, API Keys and Document Stores).
- **No sniffing.** Widgets cannot read other widgets' state, the run graph, other runs or the credential vault; inputs arrive as read-only copies; event payloads are filtered.
- **Signed packages.** Community packages are signed and checksummed; the workspace admin sets which trust levels may install (Core, Verified, Community).

**Memory and cleanup**

- Large data (files, audio, video, big tables) flows as handles to a run-scoped blob store, not as in-memory arrays; widgets stream through them.
- The base implements `IAsyncDisposable` and tracks everything a widget opens, so cleanup runs even when the author forgets.
- Quotas per widget run (memory, time, output size) and per workflow (tokens, cost) stop runaway widgets.

**Rendering on the project page**

Widgets ship no UI code. The canvas renders the node card, ports, property editors, Auto chips, badges and previews from the widget's metadata (attributes and JSON schema). Custom previews use declared preview kinds (text, table, chart, audio, video, slides, JSON tree), which keeps the UI consistent and removes a whole class of script-injection risk.

**GoF patterns in the SDK**

| Pattern | Where | Why |
| --- | --- | --- |
| Template Method | `WidgetBase.RunAsync` calls `ExecuteCoreAsync` | one fixed, secure lifecycle; authors fill one step |
| Strategy | parsers, splitters, providers, merge modes, chart types | swap behaviour by property without new widgets |
| Abstract Factory | `ChatClientFactory`, `SpeechFactory`, `StoreFactory` | one provider setting creates a matching family of clients |
| Chain of Responsibility | file-type detection in Data Source | each parser claims the files it handles; the next one gets the rest |
| Decorator | caching, retry, metering, redaction around `ExecuteCoreAsync` | cross-cutting behaviour added without touching widgets |
| Composite | smart designer widgets and Subflows built from engine widgets | a group behaves as one widget with ports |
| Adapter | port-type adapters; wrappers over vendor SDKs | widgets see one interface whatever the vendor |
| Proxy | brokered HTTP, file and process services; secret handles | access control and secret injection at one choke point |
| Observer | progress, log and preview events to the canvas | live UI without widgets knowing about Blazor |
| Command and Memento | canvas edits with undo; run checkpoints for Review and resume | reversible edits; resume a paused run |
| State | run state machine (queued, running, paused for review, failed, done) | clear, testable transitions |
| Builder | prompt assembly from brief, role, skill, variables and context | readable, testable prompts |
| Visitor | validation, serialisation and cost estimation over the workflow graph | new graph-wide checks without changing widgets |

**Low-code authoring**

A typical widget is under 20 lines; the base, the analyzer and the test kit enforce the rest.

```csharp
[Widget("proof-reader", Category = "AI", Name = "Proof Reader")]
public sealed class ProofReaderWidget : LlmWidgetBase
{
    [Input("text", PortType.Text, Required = true)] public string Text { get; init; } = "";
    [Property("strictness", PropKind.Choice, Options = "gentle,normal,strict")] public string Strictness { get; init; } = "normal";
    [Output("text", PortType.Text)] public string Result { get; private set; } = "";

    protected override async Task ExecuteCoreAsync(IWidgetContext ctx, CancellationToken ct)
        => Result = await ctx.Llm.CompleteAsync(Roles.ProofReader, Brief.From(Text, ("strictness", Strictness)), ct);
}
```

There is also a no-code route: a **declarative widget** is a YAML file with a brief, a role, input and output ports and an output schema, packaged and shared like a skill. A `WidgetTestHost` lets authors unit-test a widget with fake inputs, secrets and services, and the marketplace requires those tests to pass.

## Port data types

Twelve port types are enough for every workflow in this catalog; keep the list closed and add adapters rather than new types.

| Port type | Kind | Carries | Typical producer | Typical consumer |
| --- | --- | --- | --- | --- |
| Text | data | a string, streamed when possible | Text Input, LLM Call | Prompt Template, Speech |
| Documents | data | list of chunks: text, metadata, source reference | Document Loader | Vector Store, Summarizer, Storyboard Writer |
| Table | data | rows plus a typed schema | Connector Source, Table Query, Extractor | Data Analyst, Slide Builder (charts) |
| Json | data | a structured object with an optional JSON schema | LLM Call (JSON mode), Transform | Router, Transform |
| Storyboard | data | ordered scenes: title, narration, speaker, bullets, visual prompt, duration hint, source refs | Storyboard Writer | Speech, Image Generator, Doodle Renderer, Slide Builder |
| Assets | data | list of files: MIME type, URI, duration, size | File Source, Speech, Image Generator | Document Loader, Audio Mixer, Video Composer |
| Answer | data | text plus cited source documents | Chat with Data | Output, Speech |
| ChatModel | provider | configured `IChatClient` | Chat Model | any widget that calls an LLM |
| EmbeddingModel | provider | configured `IEmbeddingGenerator` | Embedding Model | Vector Store |
| Splitter | provider | chunking strategy | Text Splitter | Document Loader |
| Retriever | provider | search over a store (vector, keyword or hybrid) | Vector Store | Chat with Data, Agent (as a tool) |
| Memory / Tool | provider | chat history store; callable function for agents | Memory; Tool widgets | Chat with Data; Agent |

**Compatibility rules**

- Same type links directly. A port marked *many* accepts several links (Tools into an Agent, Assets into a Mixer).
- Registered adapters convert silently and show a small badge on the link: Documents → Text (join), Table → Documents (row per chunk), Answer → Text, single item → list of one.
- Any list port can feed a **Map** widget, which runs a sub-chain per item (per scene, per file, per row).
- Ports are coloured by type on the canvas so users see at a glance what fits where.

## Wiring: many inputs, many outputs

Any input port can take links from several widgets, and any output port can feed as many widgets as needed; the base widget handles the merging and sharing.

| Case | Example | Rule |
| --- | --- | --- |
| Fan-in to one port | three Data Sources into one Chat | the port collects every linked value; its **Combine** property decides how: as a list (default), concatenated, merged by name, or zipped by position |
| Named inputs | Calculate with Orders, Costs and FX Rates | ports can be added on the card ("+ input"); each link becomes a named input usable in formulas, e.g. `Orders.Total` |
| Fan-out from one port | one Storyboard into Speech, Slides and Doodle | the output is computed once and shared read-only; each consumer gets the same value, no re-run |
| Mixed types into one port | a Table and Documents into Ask AI | allowed when an adapter exists; the link shows a small adapter badge |
| Ordering | which of two inputs comes first | links carry an order number shown on the card; drag to reorder |

**How the graph runs**

- A widget runs when all its required inputs are ready; independent branches run in parallel.
- Fan-out branches share one cached result, so adding a new output (for example Slides next to an existing Podcast) never re-runs the upstream steps.
- If one fan-in source fails, the widget either waits, continues with the rest (shown as a warning), or stops, set by an **If a source fails** property.
- Cycles are allowed only through Loop widgets, so a workflow never runs forever by accident.

## Tier 1: basic widgets

Eleven widgets reproduce the screenshot's RAG chat and any single-prompt workflow; build these first.

| Widget | Inputs | Output | Key properties |
| --- | --- | --- | --- |
| Text Input | none | Text | value, multiline, expose as run parameter |
| File Source | none | Assets | upload, folder path or URL; accepted types; recursive; watch for changes |
| Connector Source | none | Table or Documents | kind (SQL Server, PostgreSQL, SQLite, REST API, SharePoint, Azure Blob, S3); credential; query or path; read-only enforced |
| Text Splitter | none | Splitter | strategy (recursive, token, markdown headings, semantic); chunk size; chunk overlap |
| Document Loader | Assets\*, Splitter | Documents; Tables (from spreadsheets and CSV) | parser auto by MIME or forced; single column extraction (CSV/XLSX); OCR toggle; PPTX shapes and speaker notes; metadata fields to keep |
| Chat Model | Cache | ChatModel | provider; credential; model; temperature; max tokens; streaming |
| Embedding Model | none | EmbeddingModel | provider; credential; model; dimensions |
| Vector Store | Documents, EmbeddingModel\* | Retriever | backend (in-memory, SQLite, pgvector, Qdrant); collection; persist; top K; search type (similarity, MMR, hybrid) |
| Prompt Template | Text, Json (variables, many) | Text | template with `{{variables}}`; system message; few-shot examples |
| LLM Call | ChatModel\*, Text\* | Text or Json | output mode (text, JSON with schema); skill; retries; stop sequences |
| Output | any (many) | none | render as (text, markdown, table, chart, audio, video, file); save to workspace or back to the source store; download |

`*` marks a required input. Document Loader replaces Csv File, PDF File and every other format-specific loader; adding a format means registering a parser, not a widget.

## Tier 2: intelligence widgets

These widgets turn documents and tables into answers, facts and summaries; together they cover "analyze and chat with your data" for both structured and unstructured sources.

| Widget | Inputs | Output | Key properties |
| --- | --- | --- | --- |
| Chat with Data | ChatModel\*, Retriever\* (many), Memory | Answer | return sources; rewrite follow-up questions; answer style; refuse when no source found |
| Memory | none | Memory | window size or summary; per-user session; persist (opt-in, P12) |
| Table Query | ChatModel\*, Table or Connector\* | Table | natural language to SQL; read-only guard; row limit; show generated SQL |
| Data Analyst | ChatModel\*, Table\* | Json and Assets | tasks (profile, aggregate, compare, trend); chart spec out; sandboxed calculation |
| Extractor | ChatModel\*, Documents\* | Table | field schema (name, type, description); one row per document or per entity |
| Summarizer | ChatModel\*, Documents\* | Text | strategy (stuff, map-reduce, refine); length; audience; keep citations |
| Vision Analyzer | ChatModel\* (vision-capable), Assets\* (images) | Documents | what to extract (diagram parts, chart values, text); skill |
| Classifier | ChatModel, Text or Documents\* | Json | labels; multi-label; rules first, LLM fallback |
| Transform | any\* | any | expression (JSONPath, Scriban template or C# script); rename, filter, flatten |
| Agent (built as `flowchemy.agent`, It 7 · M23, DEC-140; since It 10 · M36 the loop is `flowchemy.ask-agent` and the settings are the project's agent, DEC-172) | Question, Context (many) | Answer | model settings; a list of tools; most steps; most tokens; ask before |
| Lead Agent (built as `flowchemy.lead-agent`, It 7 · M24, DEC-145) | Task, Context (many), From helpers (many) | Answer, To helpers | model settings; most steps and most tokens for all; its frame of Agents |
| Tool widgets | provider inputs | Tool | Retriever, Table Query, Chart Builder, Slide Builder and Document Writer as tools; Web Search; HTTP Request; Calculator |

Chat with Data accepts several retrievers, so one chat can search PDFs in a vector store and rows from a database through a Table Query tool at the same time.

## Tier 3: creative and media widgets

One writer widget produces a Storyboard, and small renderer widgets turn it into audio, images, video, slides or documents.

| Widget | Inputs | Output | Key properties |
| --- | --- | --- | --- |
| Storyboard Writer | ChatModel\*, Documents or Text\*, Assets (template or style guide) | Storyboard | format (podcast, lesson, explainer, deck, report); scene count or target duration; audience; tone; speakers and personas; language |
| Speech | Storyboard or Text\* | Assets (audio) | provider (local Piper, Azure Speech, OpenAI); voice per speaker; speed; one file per scene |
| Speech to Text | Assets\* (audio, video) | Documents | provider (local Whisper, Azure); timestamps; speaker labels |
| Image Generator | Storyboard or Text\* | Assets (images) | provider; style preset; size; seed; negative prompt |
| Doodle Renderer | Storyboard\*, Assets (line art) | Assets (clips) | style (whiteboard, chalkboard, sketchbook); draw speed; hand cursor on or off; reveal order |
| Slide Builder | Storyboard\*, Assets (.pptx or .potx template), Table | Assets (.pptx) | layout mapping (auto or by scene type); narration to speaker notes; charts from Table; max bullets per slide |
| Document Writer | Storyboard or Text\* | Assets (.docx, .pdf, .md) | template; heading style; include citations |
| Audio Mixer | Assets\* (audio, many) | Assets (audio) | intro and outro music; gap between scenes; loudness normalisation; fades |
| Video Composer | Assets\* (visuals), Assets\* (audio), Storyboard | Assets (.mp4) | resolution; frame rate; timing from audio length; subtitles burned or .srt; transitions |

**How the Doodle Renderer can work.** Ask the LLM (or a vectoriser) for simple line-art SVG per scene, then animate each path's stroke so it draws itself in time with that scene's narration. This stays local, needs no video model and looks like hand drawing.

**How the Slide Builder honours a user template.** Read the template's slide layouts and placeholders with the Open XML SDK (MIT), map each scene type (title, bullets, chart, quote) to the closest layout, and fill placeholders, so the deck keeps the client's fonts, colours and master slides.

## Tier 4: flow control and orchestration

These widgets make chains reusable and safe to run on expensive media steps; Map and Human Review matter most for creative workflows.

| Widget | Inputs | Output | Key properties |
| --- | --- | --- | --- |
| Map (For Each) | any list\* | list | inner sub-chain; max parallel runs; continue on item error; current item as `{{item}}` |
| Merge | any (many) | list or Text | mode (concatenate, zip by index, join by key); separator |
| Router | any\* | one output per branch | conditions (expression) or LLM classification; default branch |
| Set Variable | Json or Table\* | Json | variable name; expression, e.g. `{{ sum(steps.aggregate.Revenue) }}` |
| Human Review | any\* | same type | pause the run; editable preview (edit a storyboard, approve slides); timeout; approver |
| Subflow | ports the saved flow exposes | ports the saved flow exposes | pick a saved workflow; it appears as one widget with its own ports |
| Trigger | none | Json | manual, schedule, file watch, webhook or chat message |
| Budget Guard | any\* | same type | estimated tokens or cost before running downstream; stop or ask when over limit (P13) |

Two things should live in the base widget rather than as widgets: **result caching** (re-running a flow reuses unchanged steps, so editing one scene does not re-voice the whole podcast) and **per-step preview** (click any port to see what it produced).

## Flowchart widgets

Nine control widgets let a designer draw a workflow like a flowchart; each uses the familiar flowchart shape and a plain-language condition.

| Widget | Shape | The user sets | Behaviour |
| --- | --- | --- | --- |
| Start | rounded pill | how the flow starts (manual, schedule, new file, chat message); run inputs | the single entry point; replaces Trigger in Designer view |
| End | rounded pill | what counts as the result | marks finished outputs; a flow may have several Ends |
| If / Else | diamond | a condition, e.g. `{{margin}} < 0.10` or "the summary mentions a risk" | two exits, Yes and No; plain-English conditions are judged by the LLM, formulas exactly |
| Switch | diamond with several exits | the value to test and one exit per case, plus Otherwise | routes to the matching case |
| For Each | loop frame around its widgets | the list to walk (scenes, files, rows, languages); how many at once | runs the framed widgets per item; collects results into a list |
| Repeat Until | loop frame | a stop condition and a maximum number of rounds (default 3) | repeats until the condition is true, e.g. "Proof Reader score ≥ 8" |
| Parallel and Wait for All | split bar and join bar | branches to run together | joins when every branch is done, or the first, or a set number |
| On Error | dashed frame | what to do: retry, skip, use a fallback branch, or stop and notify | wraps risky steps such as an external API |
| Wait | hourglass | a delay, or wait for an approval or a file | pauses without holding resources |

**Rules that keep flowcharts safe**

- Every loop has a maximum number of rounds and a budget limit, so a loop cannot run forever or spend without bound.
- The current item and round are available as `{{item}}`, `{{index}}` and `{{round}}`.
- Loop and branch frames collapse into one box with a label, keeping large flowcharts readable.

These replace Map, Router and Trigger in Designer view; the engine widgets remain for Expert view.

## Tier 5: data shaping, joins and math

Seven deterministic widgets join, calculate and chart data without an LLM, so numbers in charts are computed, never generated.

| Widget | Inputs | Output | Key properties |
| --- | --- | --- | --- |
| Join Tables | Table\* (left), Table\* (right) | Table | join type (inner, left, full, cross); key columns; type coercion (text to date, number); suffix for clashing names |
| Filter and Sort | Table\* | Table | row conditions as expressions; sort columns; top N; distinct |
| Compute | Table\* | Table | new columns from formulas, e.g. `Margin = (Revenue - Cost) / Revenue`; window functions (running total, rank, % change vs previous) |
| Aggregate | Table\* | Table | group-by columns; measures (sum, avg, min, max, count, median, stddev); time bucket (day, week, month, quarter) |
| Pivot | Table\* | Table | row keys; column key; value and aggregation; unpivot mode |
| Chart Builder | Table\*, ChatModel (optional) | Assets (PNG and SVG) and Json (chart spec) | chart type (auto, line, bar, stacked, scatter, pie, waterfall, map); x, y, series; title; theme from template; LLM suggests the chart type only |
| Spreadsheet Writer | Table\* (many) | Assets (.xlsx, .csv) | one sheet per table; keep formulas; header style; native Excel charts from chart specs |

Charts reach every document type through one route: Chart Builder emits both an image and a chart spec. Slide Builder and Spreadsheet Writer use the spec to make native, editable charts; Document Writer and Video Composer use the image.

The engine for Join, Compute and Aggregate can be an in-process query engine over Arrow or SQLite, so large tables never pass through the LLM (P13).

## Structured output from documents

An **Extract** designer widget turns text documents into JSON or a table that analytical widgets can join and total; the LLM reads and labels, and Calculate does every sum.

**How the user defines the structure (no schema language)**

- **By example:** paste one sample record, and NeuRail infers the field names and types.
- **By description:** write "for each contract: client, value in CAD, start date, end date, renewal yes or no", and NeuRail proposes the fields for the user to confirm.
- **From a table:** link an existing Table, and the extracted rows take its columns, ready to join.

```json
{
  "client": "Northwind Ltd",
  "valueCad": 125000,
  "startDate": "2026-01-01",
  "endDate": "2027-12-31",
  "autoRenews": true
}
```

**What Extract guarantees**

- Output matches the confirmed shape; values that fail validation are retried once, then flagged.
- Every value carries its source (document and passage), shown on hover, so a reviewer can check it.
- Missing values stay empty; Extract never guesses a number.
- One row per document or per item found ("one row per invoice line"), set by a property.

**Typical analytical chain**

1. Data Source (contracts as PDF and Word) → Extract (one row per contract).
2. Data Table (invoices from the finance database).
3. Calculate: match `Contracts.client` to `Invoices.client`; `Billed = sum(Invoices.amount)`; `Remaining = valueCad - Billed`; group by client.
4. Summarise as data: an **Ask AI** step with output set to JSON returns a structured summary such as `{ "totalValueCad": …, "topClients": […], "risks": […] }`, where the totals come from Calculate and only `risks` is written by the LLM.
5. Chart and Create (deck, report or spreadsheet), or Deliver the JSON to another system.

Extract works on text, including text recognised from scans; reading values from charts or photos stays with Vision Analyzer in Expert view.

## Variables and expressions

Text properties use the repo's references (`$var:Name`, `$api:Name`, `$store:Name`); math and conditions go in **Expression fields**, a separate property type, so formulas never mix with free text and the reference parser stays simple.

| Value | Referenced as | Example |
| --- | --- | --- |
| Static variable | `$var:Name` | `$var:Audience` = "new hires" |
| Runtime variable | `$var:Name`, written by Start inputs or Set Variable | `$var:TotalCost` |
| Step result | `steps.<widget label>.<field>`, in Expression fields only | `steps.Aggregate.Revenue` |
| Loop values | `item`, `index`, `round`, in Expression fields inside a loop | `item.audioSeconds` |

**Expression examples**

```text
round($var:MaxMinutes * 60 / steps.Storyboard.sceneCount)
if(steps.Calculate.Margin < 0.10, "review", "ok")
sum(steps.Aggregate.Revenue) / count(steps.Aggregate.Revenue)
```

- One expression language serves Calculate formulas, Filter conditions, If / Else, Switch, Repeat Until and Set Variable.
- Functions for dates, text, lists and statistics: `now()`, `format(date, 'yyyy-MM')`, `sum()`, `avg()`, `round()`, `if()`.
- Evaluated by a sandboxed evaluator such as NCalc (MIT) with an allow-listed function set, no file, network or reflection access, and time and length limits (P2).
- An expression can read variables and step results, never `$api:` values or store paths.
- After a run the canvas shows each expression's value beside its field, and the Step Inspector lists them per step.

## Skills: reusable prompts and references

A Skill is a versioned pack of instructions, reference files, an output schema and examples; any LLM widget takes one through a **Skill** property, so prompt know-how is reused instead of retyped.

**What a skill contains**

- **Instructions:** the system prompt, with `{{variables}}`.
- **References:** files the widget may read, such as a style guide, a glossary, brand rules or a sample good output. They are retrieved on demand, not pasted whole (P13).
- **Output schema:** the JSON shape the widget must return (for example the Storyboard schema), validated, with one automatic repair retry.
- **Examples:** two or three input and output pairs for few-shot prompting.
- **Checks:** rules run on the output, such as "every scene under 60 words" or "every number cites a source".

```yaml
skill: architecture-doodle-lesson
version: 1.2
for: [Storyboard Writer]
variables: [audience, maxMinutes, tone]
references: [refs/doodle-style-guide.md, refs/glossary.md]
output_schema: schemas/storyboard.json
instructions: |
  You turn an architecture deck into a hand-drawn whiteboard lesson for {{audience}}.
  Total narration must fit {{maxMinutes}} minutes at 150 words per minute.
  One scene per idea, in this order: the problem, the big picture, each component, one request end to end, trade-offs, recap.
  For each scene write: title, narration (spoken, plain words, no acronym without expansion),
  visualPrompt (simple shapes and arrows a person could draw in 20 seconds; reuse the slide's boxes and labels),
  sourceSlide (the slide number you used).
  Never invent components that are not in the deck. Tone: {{tone}}.
checks:
  - every scene has sourceSlide
  - narration words per scene <= 120
```

**Starter skill library**

| Skill | Used by | Core instruction |
| --- | --- | --- |
| Architecture explainer | Storyboard Writer | explain components, data flow and trade-offs in teaching order; cite slides |
| Two-host podcast | Storyboard Writer | host asks, expert answers; one analogy per topic; 30-second recap at the end |
| Executive summary | Summarizer | decision first, three supporting facts with numbers, risks, asks; under 200 words |
| Deck from template | Storyboard Writer, Slide Builder | one message per slide as the title; max 5 bullets; map each scene to a named layout of the template |
| Chart picker | Chart Builder | choose the chart from the question (trend, comparison, share, distribution); one finding as the title |
| Data analyst | Data Analyst, Table Query | state the method, show the calculation, never estimate a number the table can compute |
| Field extractor | Extractor | extract only the listed fields; null when absent; quote the source line |
| Diagram reader | Vision Analyzer | list every box, label and arrow with direction; describe the diagram's purpose in one sentence |

Skills live in the workspace as files, export and import with the workflow JSON (P8), and the community can publish skill packs the same way it publishes widgets (P1).

In Designer view, people meet skills only as Roles with a few dials (see Briefs, roles and the review loop); skill files stay in Expert view for builders.

## Briefs, roles and the review loop

The designer says *what* to do in a **Brief**, picks *who* should do it as a **Role**, links both to any action widget, and improves results by tweaking those two and the story rather than the plumbing.

**Brief widget**

- A plain text box: "Explain our payments architecture to new hires in under 6 minutes; friendly, no jargon."
- Uses `{{variables}}` and @-mentions of inputs ("use @Sales table for numbers").
- Keeps versions; any two runs can be compared side by side.
- One Brief can feed several widgets (fan-out), so tone and audience stay consistent across the podcast, deck and video.
- An **Improve my brief** button asks two or three clarifying questions and suggests a sharper version.

**Role widget**

A role is a simple card with a name, one sentence and two or three dials; behind it sits a skill pack (instructions, references, checks) the user never has to open.

| Role | Good at | Dials |
| --- | --- | --- |
| Data Analyst | finding patterns, checking numbers, choosing charts | depth (quick look to thorough); caution (bold to careful) |
| Creative Artist | visual ideas, metaphors, doodle scenes | imagination (grounded to wild); style (clean to playful) |
| Storyteller | narration, hooks, pacing | tone (formal to friendly); length |
| Proof Reader | grammar, clarity, consistency, checking facts against sources; gives a 1 to 10 score | strictness (gentle to strict) |
| Teacher | step-by-step explanations | level (beginner to expert) |
| Researcher | summaries with citations | depth |
| Brand Guardian | tone of voice, terminology, template rules | strictness |
| Critic | finding weak spots before others do | harshness |

A **custom role** starts from one sentence, such as "a cautious CFO who wants every number sourced"; NeuRail turns it into a card with sensible dials.

**Roles and Assistants.** Roles build on the planned Assistants (R1.36, DEC-030): an Assistant is a credential, a model and a system prompt; a Role is a ready-made system prompt and skill pack with dials. An Assistant can pick a Role, and an action widget can override the Role its Assistant uses.

**Linking.** Brief and Role ports appear on Ask AI, Extract, Storyboard, Chart, Create (for visual and voice style) and Chat. Roles chain through the flow itself: a Creative Artist writes, then a Proof Reader checks.

**The review loop**

![Review loop: Brief and Role feed Storyboard; Proof Reader gate; a person reviews and tweaks](images/widget-catalog/review-loop.png)

A Proof Reader gate catches weak drafts automatically; a person then reviews, and any tweak re-runs only the steps after it.

1. Run the workflow and open the result in Review.
2. Review shows the output next to what produced it: the Brief version, the Role and dials, and the story scenes.
3. Tweak any of those in place (reword the brief, slide a dial, edit a scene).
4. Re-run: cached steps before the change are reused, so a scene edit re-voices one scene, not the whole video.
5. Compare with the previous run, then approve; the approved Brief and Role become the defaults for the next run.

## Step Inspector: review every step while building

A dockable window at the bottom of the editor shows, for every step of every run, what came in, what went out, how long it took, what went wrong and what to try next, so designers improve a workflow by looking, not guessing.

**Four tabs**

| Tab | Shows | Typical use |
| --- | --- | --- |
| Console | a live, terminal-style stream of run events; filter by widget or level (info, warning, error); search; pause auto-scroll | watch a run as it happens |
| Step | for the selected widget: inputs received (with source widget, type, size, preview), outputs emitted, resolved variables, the Brief, Role and model used, cache hit or miss, tokens and cost | understand one step |
| Timeline | a bar per step from start to finish, parallel branches side by side, waiting time shown separately | find the slow step |
| Issues | every warning and error with its code, the step, a plain-language message and one-click fixes | fix problems in order |

**What the Console looks like**

```text
14:21:03.112  ▶ run 42 started  · inputs: audience="new hires", maxMinutes=6
14:21:03.140  Data Source "Architecture library"   in: store (read-only, Internal)
14:21:05.870  Data Source                          out: 24 slides, 2 images · 2.7 s · cache miss
14:21:05.871  ⚠ FCH4102  1 image needs OCR; used vision AI instead. Fix: install OCR to keep it local
14:21:05.902  Storyboard (Role: Creative Artist)   in: 24 documents · Brief v3
14:21:19.455  Storyboard                           out: 8 scenes · 13.6 s · 4,812 tokens · $0.02
14:21:19.460  Proof Reader                         out: score 6/10 · "scene 5 too long"
14:21:19.461  ↺ Repeat Until round 2 of 3
14:21:31.020  Proof Reader                         out: score 8/10 · 11.6 s
14:21:31.021  ⏸ Review waiting for approval
```

**Recommendations**

Rule-based checks run after each step and suggest a next action, with a button where possible:

- "Storyboard took 48% of run time and its inputs have not changed. Turn on caching."
- "The prompt was cut to fit the model's context. Add a Summarizer before this step."
- "Extract left 14% of `endDate` empty. Describe the field, or give an example."
- "Proof Reader needed 3 rounds twice in a row. Make the Brief more specific about length."
- "This branch sends Confidential content to an external key. Pick a local key."

**Design-time features**

- **Validate** fills the Issues tab before any run: missing inputs, unknown key, store or variable names, unmet requirements, estimated cost.
- **Run to here** and **Run this step only** reuse cached upstream results, so one change can be tested in seconds.
- **Pin sample data** on a port to design downstream steps without re-running the expensive ones.
- **Compare runs:** any two runs side by side per step, with changed outputs highlighted.
- Clicking a step in any tab selects its widget on the canvas, and the reverse.

**Safety rules for the inspector**

- It shows names of keys and stores, never secret values; previews pass through the same redaction as outputs.
- Previews from Confidential stores are truncated and shown only to users allowed to see that store.
- Run logs follow a retention setting (default 30 days) and can be exported as a file with no secrets.
- The inspector is fed by the engine's run events (Observer pattern): `RunEvent { runId, stepId, kind, time, data }` over Server-Sent Events, the same stream the run panel already uses.

## Business mode: hiding complexity from end users

End users state a goal, their sources and the output they want; NeuRail builds, runs and shows the workflow, and the canvas stays available but optional.

**Three layers, one engine**

| Layer | Who | What they see |
| --- | --- | --- |
| Ask | business user | a goal box, source pickers and an output picker; result previews and a chat |
| Recipes | business user, power user | saved workflows shown as forms: only run inputs (`{{input.*}}`) appear, everything else is hidden |
| Canvas | builder, developer | every widget, port, property, skill and expression |

**How a goal becomes a workflow**

1. The user writes a goal, for example "Turn our payments architecture deck into a 6-minute whiteboard video for new hires", and picks sources and an output.
2. A **Planner** (an LLM with the widget catalog, recipes and skills as tools) picks the closest recipe or composes a new chain, and fills properties from the goal: audience, length, tone, template.
3. A validator checks port types, required inputs, credentials and an estimated cost before anything runs.
4. The user sees a plain-language plan ("Read 24 slides, write 8 scenes, you review, then draw and narrate") and a cost estimate, and approves.
5. The run pauses at Human Review steps with friendly editors (a scene list, slide thumbnails), never raw JSON.
6. The user can save the result as a recipe; a builder can open it on the canvas to fine-tune.

**Defaults that remove wiring**

- A workspace-level default Chat Model and Embedding Model are used by every widget unless one is linked, so the user's chosen LLM applies everywhere with one setting.
- Splitter, vector store and memory get sensible defaults inside Document Loader and Chat with Data; their ports appear only in the canvas.
- Sources are picked by name ("Architecture library on SharePoint"), not by connection string; credentials stay admin-managed.
- Subflows collapse a chain into one box with a business name, for example "Make whiteboard video".

## Example workflows built from the catalog

The four workflows you named reuse the same ingest widgets and differ only after the Vector Store or the Storyboard.

![Four workflows: one shared ingest path; Storyboard fans out to media](images/widget-catalog/four-workflows.png)

Everything left of the Storyboard Writer is built once; each new output format is one more renderer on the right.

**The screenshot's flow on generic widgets**

| Screenshot node | Generic widget | Properties that replace it |
| --- | --- | --- |
| Recursive Character Text Splitter | Text Splitter | strategy recursive, chunk 1000, overlap 100 |
| Csv File | File Source + Document Loader | file canada\_fuel\_price\_fmt.csv, parser auto |
| ChatOpenAI | Chat Model | provider OpenAI, model gpt-3.5-turbo, temperature 0.7 |
| OpenAI Embeddings | Embedding Model | provider OpenAI, model text-embedding-3-small |
| In-Memory Vector Store | Vector Store | backend in-memory, top K 10 |
| Conversational Retrieval QA Chain | Chat with Data | return sources off |

**The four requested workflows**

- **Analyze and chat with your data:** File Source → Document Loader → Vector Store → Chat with Data. For databases add Connector Source → Table Query (as a Tool) into an Agent, and Data Analyst → Output for charts.
- **Podcast from documents:** File Source → Document Loader → Storyboard Writer (format podcast, two speakers, 10 minutes) → Human Review → Speech (voice per speaker) → Audio Mixer (intro music) → Output.
- **Doodle tutorial video:** File Source → Document Loader → Storyboard Writer (format lesson) → Human Review → Map over scenes \[Doodle Renderer + Speech\] → Video Composer (subtitles on) → Output.
- **Presentation from a template:** File Source (source documents) and File Source (.potx template) → Document Loader → Storyboard Writer (format deck, template layouts as hints) → Human Review → Slide Builder (same template) → Output. Feed an Extractor's Table into Slide Builder for charts.

**More creative workflows from the same parts**

- **Weekly briefing podcast:** Trigger (schedule) + Connector Source → Summarizer → Storyboard Writer → Speech → Output.
- **One podcast per language:** Map over a list of languages around Storyboard Writer and Speech.
- **Meeting recording to deck:** File Source (video) → Speech to Text → Summarizer → Storyboard Writer → Slide Builder.
- **Data story video:** Table Query → Data Analyst (chart images) → Storyboard Writer → Speech → Video Composer.
- **Study pack:** Storyboard Writer (format quiz) → Document Writer for flashcards and a printable quiz.

## Worked use cases

Three end-to-end workflows show the widgets, settings and skills together; each can be saved as a recipe so a business user only fills the run inputs.

### 1. Architecture PowerPoint in a document store to a doodle tutorial video

The key move is reading the deck's own shapes: PowerPoint stores boxes, connectors and labels as geometry, so the video redraws the real architecture diagram instead of an AI guess.

| Step | Widget | Key settings | Skill |
| --- | --- | --- | --- |
| 1 | Connector Source | SharePoint or Azure Blob; path `{{input.deckPath}}` | none |
| 2 | Document Loader | PPTX parser: one document per slide with text, speaker notes, slide image and shape geometry | none |
| 3 | Vision Analyzer | only slides whose diagrams are pictures, not shapes | Diagram reader |
| 4 | Storyboard Writer | format lesson; `{{input.audience}}`; `{{input.maxMinutes}}`; one scene per idea | Architecture explainer |
| 5 | Human Review | scene list editor with slide thumbnails | none |
| 6 | Map over scenes → Speech | voice per speaker; one audio file per scene | none |
| 7 | Map over scenes → Doodle Renderer | trace the source slide's shapes when present, else draw the visual prompt; draw time = `{{item.audio.duration}}` | none |
| 8 | Video Composer | 1080p; subtitles; title card from the deck title | none |
| 9 | Output | save the MP4 back next to the deck | none |

### 2. A set of documents to summaries, search, analysis and new outputs

One ingest feeds both a searchable store and an Agent whose tools create outputs on request, using the LLM the user picked in workspace settings.

| Step | Widget | Key settings | Skill |
| --- | --- | --- | --- |
| 1 | File Source or Connector Source | folders of PPTX, DOCX, XLSX, PDF and images | none |
| 2 | Document Loader | all parsers; spreadsheets also emit Tables on a second output port | none |
| 3 | Vision Analyzer | images and scanned pages | Diagram reader |
| 4 | Map over documents → Summarizer | one summary per document, stored as metadata; then one collection summary | Executive summary |
| 5 | Vector Store | hybrid search; persist on | none |
| 6 | Agent | model `{{ws.defaultModel}}`; tools: Retriever, Table Query, Chart Builder, Slide Builder, Document Writer | Data analyst |
| 7 | Output | chat with cited answers; generated decks, charts and documents appear as files | none |

Asking "compare Q3 cost by region and give me two slides" makes the Agent query the tables, build a chart and call Slide Builder, all inside one chat.

### 3. Data from several sources joined into charts for several document types

All numbers are computed by Tier 5 widgets; the LLM only chooses chart types and writes the narrative from aggregated results.

| Step | Widget | Key settings | Skill |
| --- | --- | --- | --- |
| 1 | Connector Source × 3 | orders (SQL Server), product costs (CSV), FX rates (REST API) | none |
| 2 | Join Tables | orders left join costs on SKU; then join FX on currency and date | none |
| 3 | Compute | `RevenueCAD = Revenue * Rate`; `Margin = (RevenueCAD - Cost) / RevenueCAD` | none |
| 4 | Filter and Sort | `Region == {{input.region}}`; last `{{input.months}}` months | none |
| 5 | Aggregate | by month and region; sum revenue, average margin | none |
| 6 | Chart Builder × 2 | revenue trend (line); margin by region (bar) | Chart picker |
| 7 | Summarizer | reads only the aggregated table; three findings with numbers | Executive summary |
| 8 | Slide Builder, Document Writer, Spreadsheet Writer | brand template; PDF report; workbook with native charts | Deck from template |

## Updated delivery plan

M1–M3.6 are done on `iteration/1-foundation` (as of 7 December 2026). Ten more milestones, numbered M4–M13 to continue the iteration file, each sized for one Claude Code session and ending in a demo: M4–M9 finish Iteration 1 with its original scope plus the widget foundations, and M10–M13 add the widget catalog.

| M | Goal | Iteration 1 scope it carries | Added by this design | Demo |
| --- | --- | --- | --- | --- |
| M4 | Editor | old M4: spike S1; the editor in the M3.2 shell; canvas adapter; widget panel; node cards; linking; property editors; save and load; Settings page | pickers for `$var:`, `$api:` and `$store:` fields; Expression field editor; inputs that take several links, with "+ input" named ports; Designer and Expert toggle in the panel; Auto chips | build Hello World visually with `$var:Audience` and three inputs into one Prompt Template; save, reload |
| M5 | Runs and Step Inspector | old M5: runs over SSE; the run panel; import and export with the issue report; JSON Schema; Duplicate | sealed `RunAsync` lifecycle; fan-in Combine and shared fan-out; cache by input hash; quotas; `RunEvent`; the Step Inspector (Console, Step, Issues) as the run panel; Run this step | demo steps 9–11; the inspector shows each step's inputs, outputs, time and one recommendation |
| M6 | Assistants, roles and references | old M7: Assistants; the engine filling `$var:` and `$api:`; Set Variable; category suggestions; Configuration | API key host binding and usage limits; Roles with dials on Assistants (8 starter roles); Brief (Prompt Template's successor, with versions); the expression sandbox | demo steps 13–14; switching a role from Data Analyst to Critic changes the answer; a key bound to `api.openai.com` is refused for another host |
| M7 | Stores, parsers and tools | old M8: Tools and Run Tool; Document Loader reading from `$store:`; Save to Store; the uploaded-files and Google Drive stores | parsers for PDF, DOCX, PPTX (text, notes, shapes), XLSX and CSV; `[Requires]` and the Environment page (OCR, LibreOffice); store sensitivity labels | demo steps 15–16; a folder of mixed files loads; a scanned PDF shows the OCR message |
| M8 | Executions, Marketplace and Check | old M9 without the Definition of Done: Executions; Marketplace and Save as template; the Check button | Executions open in the Step Inspector, with two runs compared step by step; Check runs Validate with a cost estimate | demo steps 17–18; compare two runs |
| M9 | Ship Iteration 1 | old M6 and M9's Definition of Done: Docker with HTTPS; CI; docs; `CONTRIBUTING.md` | Roslyn analyzer banning raw I/O in widget assemblies; `WIDGET_GUIDE.md` updated with the SDK rules | the whole demo script from `docker compose up`; a test widget calling `File.ReadAllText` fails the build |
| M10 | Data Source and Chat | none | Data Source (automatic parsing and chunking, index owned by the store); Embedding Model; SQLite vector index; Chat with sources; opt-in Memory; Confidential stores only to local assistants | the screenshot's CSV chat rebuilt on generic widgets; chat over a mixed folder with citations |
| M11 | Data, numbers and Extract | none | Data Table (SQLite, SQL Server, CSV); Calculate; Extract; Chart; Spreadsheet Writer; Start, End, If / Else and For Each | contracts to a table with Extract, totals joined with invoices, a chart and an .xlsx; If / Else flags low margin |
| M11.2 | Ontology | none | Ontology in Core (LinkML subset, YAML and JSON, `$onto:`); the Ontologies page; the Data Map widget and editor (Simple and Advanced views); discovery from SQLite, SQL Server, CSV/Excel and Document Stores; QueryGuard; sensitivity per detail with SARIF export; trace and breakpoints in the base widget | Data Table and Data Source drafted into a Data Map; links confirmed; Chat joins both sources on confirmed links only and Explain shows the query |
| M12 | Live Terminal (R3.1 built as M12a–d, 2026-12-19; R3.24 remaining) | none | the Live Terminal: coloured trace with Simple and Developer detail; pause at breakpoints, step over and into; replay from Executions with redaction; absorbs the Timeline tab; the faster loop (R3.24, DEC-090): live time and tokens per step, *Why did this run?*, edit and continue, *Run to here*, *Pin sample data* | a run paused on Chat, stepped, continued and replayed with Confidential values masked |
| M12.1 | Artifact workspace | none | generated artifacts, cache and inferences kept per workspace, project, workflow and widget, content-hashed, reused across sessions; Artifacts and Decisions views; artifact lines in the Live Terminal; corrections saved with the workflow (DEC-088) | a second run reuses everything; a corrected Extract value applies on the next run |
| M12.2 | Documents (built 2026-12-20, DEC-094) | none | Repeat Until; Document Writer (.docx, .pdf, .md); Deliver to a read-and-add store is Save to Store. No Review step (DEC-087); Storyboard is dropped (DEC-084); Slide Builder is replaced by the Presentation widget in M13.1 | a report written behind a judged Repeat Until, saved as .docx, .pdf and .md |
| M13.1 | Storyboard parser and Presentation widget | none | shared storyboard parser; Presentation widget: workbook reading (multi-row headers, cached formulas, joins on MATCH ON), native charts and pivot tables, template layouts, Keep and Redraw images, simplified diagrams, speaker notes with beats as click animations; deck package hand-off; validation codes in the Step Inspector | two workbooks and a storyboard become a 10-slide steering committee deck with speaker notes and a deck package; a wrong column name stops the run with the real headers listed |
| M13.2 | Doodle Video widget | none | reads the deck package; optional video storyboard; scene and beat planning; audio-first timing with word timings; SVG line-art drawing of text, charts, diagrams and Keep images; voice, music ducking and captions; render plan; user-installed FFmpeg with the readiness message | the M13.1 deck becomes a 4-minute 16:9 doodle video with captions; the video storyboard skips one slide and adds an intro |
| M13.3 | Audio Narration widget | none | deck package or any document (PDF, DOCX, PPTX, TXT, MD, HTML); As written, Narrated and Summary modes; clean-up and spoken tables, charts and code; chapters and ID3 tags; optional narration notes and transcript | the same deck becomes an MP3 with a chapter per slide; a PDF report becomes a 6-minute spoken summary |
| M14 | Developer speed and cost audit | none | measure cold and warm runs, drafts, tokens and render time of the demo workflows; review every milestone for speed and cost; fix quick wins (DEC-090). Drafts and sampling (DEC-089) arrive in M12.2 and the media milestones | warm runs and drafts compared with the M12.1 baseline |

M13.1–M13.3 implement the media widgets spec: `docs/superpowers/specs/2026-12-19-media-widgets-design.md` (user guide: `docs/help/media-widgets.md`).

**Suggested iteration split:** Iteration 1 (Foundation) = M4–M9; Iteration 2 (Data) = M10–M11.2 (with M10.1 and M11.1); Iteration 3 (Creative) = M12–M14 (`docs/iteration/iteration_3_2026-12-19.md`); M14 is now the speed and cost audit (DEC-090). The owner added M11.2 (Ontology) and M12 (Live Terminal) on 2026-12-17 and moved M12 to Iteration 3 on 2026-12-18. On 2026-12-19 the owner dropped the Storyboard widget and replaced the old M13 (Storyboard and documents) and M14 (Media) with M12.2 and M13.1–M13.3 (DEC-084–DEC-087), and added M12.1 Artifact workspace (DEC-088); DEC-083's Storyboard design is superseded.

**Rules for every milestone**

- One milestone per session; finish with its demo, tests green and the living docs updated.
- Apply the rule of two: when a second widget needs the same code, move it into the base or a family base in that milestone.
- Every new package gets a licence check and a row in `DECISIONS.md`; nothing GPL, LGPL or AGPL is bundled.
- Cut list if a milestone runs long, in order: Timeline tab, dark mode, docked panel mode, run comparison.

**Later (after M10)**

Business mode's Ask layer and Planner; Recipes; Agent and Tool widgets; Switch, Parallel, On Error and Wait; Image Generator; cloud rendering; SharePoint, Azure Blob and S3 store kinds; out-of-process sandbox and signed packages for community widgets; marketplace; multi-user review and approvals; teams and roles.

## Open questions

**Open questions**

- Decided: chunking is automatic inside Data Source. Document Loader keeps an optional Splitter port in Expert view; when nothing is linked, the built-in Auto settings apply.
- Decided (DEC-084, DEC-086): no Storyboard intermediate. Storyboards are written outside NeuRail; Presentation hands a deck package to the other media widgets.
- Decided: FFmpeg is not bundled. Video Composer calls a user-installed copy as an external program and offers cloud rendering when it is missing (see Requirements and readiness). Record this as a DEC entry.
- Which local voice and image models are licensed for the sovereign-AI default (P11)? Check each model's licence before it becomes a default.
- Decided (DEC-087): no built-in review step for now; review by several users stays in ROADMAP.
