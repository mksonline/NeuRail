# Architecture

> Living document describing the current design; every iteration keeps it current. Rationale: `docs/DECISIONS.md` is the index, one file per decision in `docs/decisions/`.
>
> This file is the map: what the parts are and where each is described. The detail is in `docs/architecture/` (linked from §4, §6, §7 and §8), and each project has a short note beside its code (`src/NeuRail.*/README.md`: purpose, entry points, invariants, tests to run). Section numbers are stable: code comments cite them.

## 1. Big picture
```mermaid
flowchart LR
  subgraph Browser["Browser · Blazor WebAssembly"]
    UI["NeuRail.Web.Client<br/>shell · canvas · widget panel · editors"]
  end
  subgraph Host["Server · ASP.NET Core"]
    WEB["NeuRail.Web<br/>API · Identity · composition root"]
    ENG["NeuRail.Engine<br/>runs workflows"]
    WID["NeuRail.Widgets<br/>built-in widgets"]
    INF["NeuRail.Infrastructure<br/>EF Core · vault · files · LLM providers"]
  end
  CORE["NeuRail.Core<br/>SDK: model · contracts · serialization · validation"]
  UI -->|"HTTPS JSON · SSE run events"| WEB
  UI --> CORE
  WEB --> ENG & WID & INF
  ENG & WID & INF --> CORE
  INF -->|"Ollama · OpenAI-compatible · Claude"| LLM[("LLM")]
  INF --> DATA[("SQLite · data directory")]
```
- The **browser** runs the editor. Canvas, widget panel and property editing happen locally, so dragging and linking never wait on the network.
- The **server** owns everything that needs trust: identity, storage, credentials and **execution**. LLM calls need secrets, so workflows never run in the browser.
- **NeuRail.Core** is shared: the same model, descriptors, serializer and validation run in the browser and on the server.

## 2. Projects and dependency rules
| Project | Contains | May reference | Must not reference |
|---|---|---|---|
| `NeuRail.Core` | workflow model, widget SDK (base class, attributes, ports, descriptors), data types and the documents → text converter, serializer, validation, service contracts, run event records (DEC-020), the built-in `EchoChatClient` (DEC-005) and `PlainTextDocumentParser` (DEC-021) | BCL, `Microsoft.Extensions.*.Abstractions`, `Microsoft.Extensions.AI.Abstractions` | ASP.NET Core, EF Core, UI libraries, provider SDKs |
| `NeuRail.Engine` | graph validation, ordering, execution, run events | Core | ASP.NET Core, EF Core, UI |
| `NeuRail.Widgets` | built-in widgets, one folder per kind; built with the widget analyzer | Core | Engine, Infrastructure, ASP.NET Core, EF Core |
| `NeuRail.Analyzers` | the widget analyzer (`WidgetIsolationAnalyzer`, NR1001–NR1005, DEC-052): build-time only, `netstandard2.0`, loaded by the compiler of every widget assembly | Microsoft.CodeAnalysis.CSharp | every NeuRail project (it runs in the compiler, not the app) |
| `NeuRail.Infrastructure` | DbContext and migrations, workspace scoping, the secret vaults (`SecretVault` with `CredentialVault`, `ApiKeyVault` and `DocumentStoreVault`, one Data Protection purpose each), document store access (roots, path rules, local, network and OneDrive providers), file store, credential kinds and the chat client provider, outbound guard, audit log, mail sender and account code store | Core, EF Core with SQLite, Identity stores, Data Protection, `Microsoft.Extensions.*`, provider SDKs | Engine, Web, UI, ASP.NET Core HTTP |
| `NeuRail.Web` | host and composition root (`NeuRailHost`), API endpoints, Identity and the static account pages, security middleware | all of the above | n/a |
| `NeuRail.Web.Client` | Blazor WebAssembly UI: layout, pages, the typed API client and the API request and response types (`NeuRail.Web.Client.Api`, DEC-023) | Core, Blazor (`Microsoft.AspNetCore.Components*`, `Microsoft.JSInterop`), MudBlazor, the canvas library (M4) | Web, Engine, Widgets, Infrastructure, EF Core, Identity, Data Protection, provider SDKs |
| `tests/NeuRail.TestKit` | widget test harness, fakes (an Echo chat client provider using Core's `EchoChatClient`, a scripted chat client, an in-memory file store, fake widgets), fixtures | Core, Engine | n/a |

Each project is created in the milestone that first gives it code: Iteration 1 · M1 created Core, TestKit and Core.Tests; M2 created Engine, Widgets and their test projects; M3 created Infrastructure, Web and Web.Client (moved forward from M4, DEC-023) and their test projects. Architecture tests in `tests/NeuRail.Core.Tests` (`DependencyRulesTests`, DEC-018) fail when these rules are broken; each new project adds its rule there. They check both the compiled references and the `ProjectReference` items, because the compiler drops a reference until it is used. Web, the composition root, has no reference rule, but its public classes follow the sealed rule like everyone else's.

## 3. Concepts
| Concept | Meaning |
|---|---|
| Workspace | Owns projects, credentials and files. One per user in Iteration 1; teams later. |
| Project | Named container of workflows and files; the unit of import and export. |
| Workflow | Directed acyclic graph of widget instances and links. |
| Widget | A .NET class: ports + properties + behaviour. |
| Widget descriptor | JSON metadata generated from a widget class; the UI renders from it. |
| Port | Typed input or output (`text`, `documents`…). Links go from an output to a compatible input. |
| Data type, converter | Named payload type; a converter makes two types linkable (documents → text, answer → text). `knowledge` names a store folder to search; `answer` is a reply with numbered citations. |
| Search index | A store's passages with their embeddings, built on demand; Chat searches it (R2.1). |
| Property | User-configurable value with an editor hint; stored in the workflow JSON. |
| Credential | A secret of the vault: a name, an encrypted value, the hosts it may go to and its limits (DEC-162, DEC-171). A database connection is still a row of its own until M46. |
| Assistant | The AI: a provider, its address, its models and the name of its credential; widgets reference it by name. |
| Run | One execution of a workflow; streams run events to the browser. |

## 4. Widget SDK
Detail: [architecture/widget-sdk.md](architecture/widget-sdk.md). How to write a widget: `docs/WIDGET_GUIDE.md`. Code: `src/NeuRail.Core/Widgets`, `Descriptors`, `Catalog`.
- A widget derives from `WidgetBase`, declares itself with `[Widget]`, `[Input]`, `[Output]` and `[Property]`, and puts its behaviour in `ExecuteCoreAsync`. `RunAsync` is the one sealed lifecycle: checks, logging, timing, cancellation, error wrapping, disposal (DEC-044).
- `IWidgetContext` is all a widget sees of a run: its inputs and outputs, published results, `Services` (only the types the host listed, DEC-106), a redacting logger, the run's ids, its artifact store and its sensitivity label.
- Descriptors are built once per widget type by reflection and sent to the browser as JSON; the UI renders from them, so a widget has no UI or serialization code (DEC-007).
- `AddNeuRailWidgets(assembly)` fills the catalog. Search metadata (keywords, audience, category order) sits on the widget (DEC-121).
- Expected failures are `WidgetException(message, recommendation)`, with an optional code (DEC-118).

## 5. Workflow model and storage
- `ProjectDocument` → `WorkflowDocument[]` → `WidgetNode[]` + `Link[]` + optional `Frame[]` (a frame widget's box and the widgets inside, R2.17) + viewport. Property values stay as JSON in the model, so the browser can edit any widget generically.
- `ProjectSerializer.Write` produces the canonical file (2-space indent, LF, fields in format order, relaxed escaping per DEC-019); `ProjectSerializer.Read` never throws for bad input: it checks syntax, size and depth, then structure, and returns the issues (FCH1xxx, FCH2xxx) with the project when there are no errors. A source-generated JSON context keeps it trim-safe for the WebAssembly client.
- **The stored workflow is the export format.** One serializer handles database storage, export and import, so they can't drift apart. Format: `docs/WORKFLOW_FORMAT.md`. `WorkflowSerializer` writes and reads one workflow with the same canonical form and checks; storage keeps each workflow as its text (DEC-006, DEC-054).
- Saving sends the whole workflow document with its version; the server validates it and rejects stale versions (optimistic concurrency).
- **Versions (DEC-153).** A save whose content differs from the latest version makes the next one in `WorkflowVersions`: the document, its number, who and when, and a content hash that leaves the view out. The project's History lists them, compares two and restores one as a new version. A run names its version; a run of unsaved changes names a draft, kept while a run names it. History isn't exported.
- **Runs are the server's (DEC-154, DEC-155, DEC-156).** A run is a request saved before anything runs: who asked (read from the signed-in caller), the version, the options and inputs. A worker runs it in a scope of its own with the request's workspace, so closing the page stops nothing; stop is a command for the run's starter. Every event has a position: the log is on disk while the run runs and folded into the run's record when it ends, and one reader gives a live run's events (to its starter) and a finished one's (to its workspace) from any position, which is how the editor reconnects and finds its run after a reload. A run the server stops with is marked Interrupted. One queue keeps every live run: a run over a cap (per person, workspace and server) waits its turn and says what it waits for, and pause, step, continue and stop are commands its starter sends from any tab. Detail: [architecture/server.md](architecture/server.md); for people: [help/runs-and-history.md](help/runs-and-history.md).

## 6. Execution (NeuRail.Engine)
Detail: [architecture/execution.md](architecture/execution.md). Code: `src/NeuRail.Engine`; the run event records are in `NeuRail.Core.Runs`. What a widget may ask of the host from M49 on is a design the owner accepted as the plan (DEC-152), not built yet: [architecture/capability-context.md](architecture/capability-context.md) (DEC-152).
1. **Check** with `WorkflowValidator`: the same checks for import, Check and runs (FCH3xxx properties and versions, FCH4xxx graph).
2. **Order** the widgets topologically, ties in workflow order; a frame is one block.
3. **Run** with `WorkflowRunner.RunAsync`, which returns `IAsyncEnumerable<RunEvent>`. Each widget is a new instance with its properties bound and its references (`$var:`, `$api:`, `$store:`) filled in. The step cache, kept artifacts, pins, branches, frames, requirements, the time limit per widget, token counts and sensitivity labels are all handled here, once, for every widget.
4. **Events** are the contract with the browser: `RunStarted`, then per widget `WidgetStarted` and `WidgetSucceeded`, `WidgetFailed` (with a code, and the property when it is about one) or `WidgetSkipped`, then `RunCompleted`. In between come what a widget traces, the calls its model makes (`ToolCallReported`) and its questions (`ApprovalRequested`, `ApprovalAnswered`, DEC-141). Previews are redacted for secret shapes. Pause, step, edit and continue, replay and the Live Terminal read the same events.
5. **Limits** come from `EngineOptions` (the configuration keys in §7). Widgets run one at a time; the run stops at the first failure unless an input says to continue.

## 7. Server
Detail: [architecture/server.md](architecture/server.md): composition, every API endpoint, identity, persistence, the data directory, artifacts, credentials, search, tables, QueryGuard, ontologies, media, the outbound guard and the configuration keys. Code: `src/NeuRail.Web` (host and API) and `src/NeuRail.Infrastructure` (storage and providers).
- **Composition:** `Program.cs` calls `builder.AddNeuRail()`, `InitializeNeuRailStorageAsync()` and `app.UseNeuRail()` (`Hosting/NeuRailHost.cs`). Widget services are listed in `Hosting/WidgetServices.cs`.
- **API:** under `/api/v1`, JSON, authenticated, scoped to the caller's workspace (another workspace's id is 404), rate-limited per user. One file per area in `src/NeuRail.Web/Api`.
- **Identity:** ASP.NET Core Identity with cookies; antiforgery on every changing request; security headers and a strict CSP.
- **Persistence:** EF Core with SQLite in the data directory (`Flowchemy:DataDirectory`); every table filtered by workspace; secrets encrypted by the vaults; the audit log records who did what by id.
- **Configuration:** `Flowchemy:*` keys, all with defaults; the table is at the end of the detail file.
- **Descriptions:** every table, view, file or sheet a widget reads has one generated description, whose Confidential tags hold in every read (`Descriptions/` in Infrastructure, DEC-132).
- **Maps:** a named ontology is laid over what people said on its sources (`OntologyLayers` in Core, DEC-134); Data Map joins its confirmed links in memory over ordinary reads (`JoinPlan`, `JoinedRows` in Widgets).

## 8. Client (NeuRail.Web.Client)
Detail: [architecture/client.md](architecture/client.md). Code: `src/NeuRail.Web.Client`; UI conventions: `docs/CONVENTIONS.md` § UI.
- **Shell and pages:** `MainLayout` with the sections of `AppSections`; list pages share `ListPage` and `PagedListPageBase`; pages that call the API derive from `ApiPageBase`.
- **API client:** `INeuRailApi` and `IEditorApi`, implemented by `NeuRailApi`; request and response types end in `Dto` (`NeuRail.Web.Client.Api`).
- **Editor:** `EditorModel` holds the workflow in the browser; `WorkflowCanvas` with `js/canvas.js` is the canvas adapter (DEC-004); `WidgetPanel` and `WidgetSearch` find widgets; `NodeCard` and the property editors render from descriptors.
- **Ontologies:** `OntologyPage` edits an ontology as a graph of circles, arrows and a box per source with a side panel (`OntologyGraphView` on the same `canvas.js`; DEC-125); its layout is stored beside the document on `OntologyRecord`. A widget's Ontology button shows what is known of its source on the same graph and panel, and edits it (`SourceOntologyDialog`, DEC-132, DEC-133).
- **Runs:** `RunMonitor` reads the run events for the Step Inspector, the Live Terminal, the timeline and replay.
- **Issues:** one list (`EditorSession` with `EditorIssues.Merge`, fed by the browser's checks and `LiveCheck`) for the card, the field and the terminal (DEC-114, DEC-115).

## 9. Extension points
| To add… | Implement and register | Core change? |
|---|---|---|
| A widget | `WidgetBase` subclass with `[Widget]`; `AddNeuRailWidgets(assembly)` | No |
| A frame whose owner calls the widgets inside it, or a widget it can call | `ICallingFrameWidget` on the owner, `IFrameHelperWidget` on the helper (DEC-145) | No |
| A data type or conversion | data type + `IDataConverter` | No |
| An LLM or other provider | `ICredentialKind` (fields, local or external, Test, chat client; derive from `HttpCredentialKind` for HTTP servers); `services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, MyKind>())` | No |
| A document format | `IDocumentParser`; `services.AddSingleton<IDocumentParser, MyParser>()` | No |
| A document output format | a writer for `DocumentPlan` behind `IDocumentWriter` (Infrastructure `DocumentWriter`); a new format needs a member on the contract | Yes (additive) |
| A property editor (UI) | a component derived from `PropertyEditorBase`, registered with `PropertyEditorRegistry.Register<T>(key)` | No |
| A custom node look (UI) | node renderer for a widget type | No |
| An output viewer (UI) | output renderer for a data type | No |
| A database engine to read tables from | a `DatabaseEngine` (Infrastructure `Tables/Engines`, internal) with its `IQueryDialect` and its `FirstUnconfirmed` (DEC-131); `services.TryAddEnumerable(ServiceDescriptor.Singleton<DatabaseEngine, MyEngine>())` (DEC-128) | No |
| A database provider for NeuRail's own data | EF Core provider + migrations project, chosen by configuration | No |
| A widget upgrade (its stored properties change) | `IWidgetMigration`, with a fixture of the old version (`docs/WIDGET_GUIDE.md`) | No |
| A file-format version | not built: `formatVersion` 1 is the only one; a version 2 brings the reader's migration and its fixture test | Yes |

## 10. Hosting
- **Local:** `dotnet run --project src/NeuRail.Web`, then https://localhost:7080 with the .NET development certificate (`dotnet dev-certs https --trust` once per machine); http://localhost:5080 only redirects (DEC-027); zero configuration; the first visit opens the setup page; data in `src/NeuRail.Web/App_Data` (git-ignored).
- **Docker (M9):** one non-root image based on the ASP.NET Core runtime; `docker compose up`; volume at `/data`; HTTPS with a self-signed certificate created in `/data` on first start unless one is supplied (a trusted certificate or a TLS proxy in shared deployments). Ollama on the host is reachable at `http://host.docker.internal:11434`; the compose file maps `host-gateway` so this also works on Linux.
- **Cloud (later iterations):** the same image on Azure Container Apps or AWS ECS/App Runner; PostgreSQL; Data Protection keys in shared storage protected by Key Vault or KMS; forwarded headers; `AllowPrivateNetworks=false`.
- **Cross-platform:** paths via `Path.Join`; case-sensitive file names; LF line endings; no Windows-only APIs (analyzer CA1416 stays on).

## 11. Quality
- One test project per source project; `NeuRail.TestKit` for shared fakes, fixtures and the widget harness.
- Architecture tests for the dependency rules; security tests for every endpoint (401 when unauthenticated, 404 across workspaces). `NeuRail.Web.Tests` runs the real server in memory (`WebApplicationFactory`, Production environment over HTTPS); `NeuRail.Web.Client.Tests` renders the pages with bUnit over a fake API.
- `scripts/check.cs` runs build, tests and coverage gates locally. CI (GitHub Actions) builds and tests on Ubuntu and Windows, and enforces the coverage gates on Ubuntu.

## 12. Approved, not built yet
What the owner has approved and no code has yet. The milestone that builds a line moves it into the sections above and removes it here. The design of all of it: `docs/superpowers/specs/2026-12-25-widgets-and-hub-design.md`.
| What | Decision | To be built in |
|---|---|---|
| A data connection says where a database is, with a credential, a typed login or none | DEC-162 | M46 |
| The Hub does the joins and totals, and Chart, Document, Spreadsheet, Presentation and Audio take a Hub. Built so far: agents (M36, DEC-172) and the Hub with the Conversation (M37, DEC-173: the `hub` data type names what is linked, `OutputWidgetBase` asks the Hub's agent, `AgentLinks` follows an agent along links; `docs/architecture/widget-sdk.md`, `execution.md`, `server.md`, `client.md`), the outputs that take a Hub (M38, DEC-174) and the Hub's joins and totals with one read per run (M39, DEC-175) | DEC-163 | M41 |
| The model is chosen by rules from a quality level | DEC-164 | M40 |
| An ontology holds no source; the match lives with the table's description | DEC-165 | M42, M43 |
| Image and video models behind an assistant | design §7 | M44, M45 |

```mermaid
flowchart LR
  subgraph App["Workspace"]
    CR["Credentials<br/>the vault"] --> AS["Assistants<br/>the AI"]
    CR --> DC["Data connections"]
    BP["Blueprints<br/>what data means, no source"]
  end
  AS --> AG["Agent<br/>of the project"]
  DC --> DT["Data Table<br/>says which thing it holds"]
  AG & DT & BP & BR["Brief"] --> HUB["Hub<br/>joins, totals, access"]
  HUB --> OUT["Outputs<br/>each with a quality"]
  DT -->|"ready data, no AI"| OUT
```
