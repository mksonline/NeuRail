# Architecture

> Living document describing the current design. Items marked *(proposed)* are confirmed or revised in Iteration 1; after that, every iteration keeps this file current. Rationale lives in `docs/DECISIONS.md`.

## 1. Big picture
```mermaid
flowchart LR
  subgraph Browser["Browser · Blazor WebAssembly"]
    UI["Flowchemy.Web.Client<br/>shell · canvas · widget panel · editors"]
  end
  subgraph Host["Server · ASP.NET Core"]
    WEB["Flowchemy.Web<br/>API · Identity · composition root"]
    ENG["Flowchemy.Engine<br/>runs workflows"]
    WID["Flowchemy.Widgets<br/>built-in widgets"]
    INF["Flowchemy.Infrastructure<br/>EF Core · vault · files · LLM providers"]
  end
  CORE["Flowchemy.Core<br/>SDK: model · contracts · serialization · validation"]
  UI -->|"HTTPS JSON · SSE run events"| WEB
  UI --> CORE
  WEB --> ENG & WID & INF
  ENG & WID & INF --> CORE
  INF -->|"Ollama · OpenAI-compatible"| LLM[("LLM")]
  INF --> DATA[("SQLite · data directory")]
```
- The **browser** runs the editor. Canvas, widget panel and property editing happen locally, so dragging and linking never wait on the network.
- The **server** owns everything that needs trust: identity, storage, credentials and **execution**. LLM calls need secrets, so workflows never run in the browser.
- **Flowchemy.Core** is shared: the same model, descriptors, serializer and validation run in the browser and on the server.

## 2. Projects and dependency rules
| Project | Contains | May reference | Must not reference |
|---|---|---|---|
| `Flowchemy.Core` | workflow model, widget SDK (base class, attributes, ports, descriptors), data types and the documents → text converter, serializer, validation, service contracts, run event records (DEC-020), the built-in `EchoChatClient` (DEC-005) and `PlainTextDocumentParser` (DEC-021) | BCL, `Microsoft.Extensions.*.Abstractions`, `Microsoft.Extensions.AI.Abstractions` | ASP.NET Core, EF Core, UI libraries, provider SDKs |
| `Flowchemy.Engine` | graph validation, ordering, execution, run events | Core | ASP.NET Core, EF Core, UI |
| `Flowchemy.Widgets` | built-in widgets, one folder per category | Core | Engine, Infrastructure, ASP.NET Core, EF Core |
| `Flowchemy.Infrastructure` | DbContext and migrations, workspace scoping, the secret vaults (`SecretVault` with `CredentialVault`, `ApiKeyVault` and `DocumentStoreVault`, one Data Protection purpose each), document store access (roots, path rules, local, network and OneDrive providers), file store, credential kinds and the chat client provider, outbound guard, audit log, mail sender and account code store | Core, EF Core with SQLite, Identity stores, Data Protection, `Microsoft.Extensions.*`, provider SDKs | Engine, Web, UI, ASP.NET Core HTTP |
| `Flowchemy.Web` | host and composition root (`FlowchemyHost`), API endpoints, Identity and the static account pages, security middleware | all of the above | n/a |
| `Flowchemy.Web.Client` | Blazor WebAssembly UI: layout, pages, the typed API client and the API request and response types (`Flowchemy.Web.Client.Api`, DEC-023) | Core, Blazor (`Microsoft.AspNetCore.Components*`, `Microsoft.JSInterop`), MudBlazor, the canvas library (M4) | Web, Engine, Widgets, Infrastructure, EF Core, Identity, Data Protection, provider SDKs |
| `tests/Flowchemy.TestKit` | widget test harness, fakes (an Echo chat client provider using Core's `EchoChatClient`, an in-memory file store, fake widgets), fixtures | Core, Engine | n/a |

Each project is created in the milestone that first gives it code: Iteration 1 · M1 created Core, TestKit and Core.Tests; M2 created Engine, Widgets and their test projects; M3 created Infrastructure, Web and Web.Client (moved forward from M4, DEC-023) and their test projects. Architecture tests in `tests/Flowchemy.Core.Tests` (`DependencyRulesTests`, DEC-018) fail when these rules are broken; each new project adds its rule there. They check both the compiled references and the `ProjectReference` items, because the compiler drops a reference until it is used. Web, the composition root, has no reference rule, but its public classes follow the sealed rule like everyone else's.

## 3. Concepts
| Concept | Meaning |
|---|---|
| Workspace | Owns projects, credentials and files. One per user in Iteration 1; teams later. |
| Project | Named container of workflows and files; the unit of import and export. |
| Workflow | Directed acyclic graph of widget instances and links. |
| Widget | A .NET class: ports + properties + behaviour. |
| Widget descriptor | JSON metadata generated from a widget class; the UI renders from it. |
| Port | Typed input or output (`text`, `documents`…). Links go from an output to a compatible input. |
| Data type, converter | Named payload type; a converter makes two types linkable (documents → text). |
| Property | User-configurable value with an editor hint; stored in the workflow JSON. |
| Credential | Named connection settings plus an encrypted secret; widgets reference it by name. |
| Run | One execution of a workflow; streams run events to the browser. |

## 4. Widget SDK
Built in Iteration 1 · M1; names recorded in DEC-007. Namespaces under `Flowchemy.Core`: `Widgets` (base class, attributes, ports, context, `CredentialRef`, `FileRef`, `Editors`, `WidgetPropertyBinder`, `WidgetValidator`), `Descriptors`, `Catalog`, `Data`, `Services`, `Model`, `Runs`, `Serialization`, `Validation`, `References` (the shared parser of the reserved signs `$var:`, `$api:` and `$store:` and their name rule, M3.5 and M3.6, DEC-042, DEC-043), `Variables` (the type inference, M3.4, DEC-041), `Roles` (the starter roles and the system-prompt assembly, M6, DEC-049) and `Expressions` (the parser and sandboxed evaluator of Expression fields, M6, DEC-046). M6 also adds `AssistantRef` to `Widgets` and `IAssistantProvider` and `IWidgetHttp` to `Services` (DEC-058).
```csharp
public abstract class WidgetBase
{
    // Sealed lifecycle (DEC-044, DEC-056): required-input and property checks, logging scope, timing,
    // cancellation, error wrapping and disposal happen here once, for every widget.
    public Task RunAsync(IWidgetContext context, CancellationToken cancellationToken);
    protected abstract Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken);
    public virtual IEnumerable<ValidationIssue> Validate();   // checks beyond what attributes express
}

public interface IWidgetContext
{
    T? Get<T>(Input<T> port);                          // first linked value, or default
    IReadOnlyList<T> GetAll<T>(Input<T> port);         // every linked value (Multiple = true), as the input's Combine says
    IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port); // named links' values, joined per name
    void Set<T>(Output<T> port, T value);
    void Publish<T>(T value, string? title = null);    // a result shown in the run's output panel
    void SetVariable(string name, string value);       // a runtime variable for later widgets (default: not supported)
    IServiceProvider Services { get; }                 // IChatClientProvider, IAssistantProvider, IWidgetHttp, IFileStore, parsers…
    ILogger Logger { get; }
    RunInfo Run { get; }                               // run id, workspace id, widget id
}
```
- **Declared with attributes:** `[Widget]` on the class (type id, name, category, icon, description, version); `[Input]` and `[Output]` on `Input<T>` and `Output<T>` properties; `[Property]` on settable properties. The editor is inferred from the property type (string → text, number → number, bool → toggle, enum → select, `CredentialRef` → credential picker, `FileRef` → file picker, `Dictionary<string, string>` → key/value table); `Editor =` only overrides it.
- **Descriptors:** built once per widget type by reflection and cached: ports, properties, defaults, groups. The browser receives descriptors as JSON and never loads widget assemblies, so a back-end-only widget shows up in the UI with no front-end code (P3, P4).
- **Plain objects:** widgets have parameterless constructors and get services from the context, so the serializer can create and populate them and tests can simply `new` them (DEC-007).
- **Catalog:** `services.AddFlowchemyWidgets(assembly)` scans an assembly; duplicate type ids fail at startup. Plugin folders and packages come later (ROADMAP).
- **Data types:** a port's CLR type maps to a data type id (`string` → `text`, `IReadOnlyList<Document>` → `documents`). An `IDataConverter` makes two types linkable, at most one per pair. The built-in `BuiltInDataTypes.DocumentsToText` joins the documents' contents with a blank line and is part of `DataTypeRegistry.Default`. The compatibility table goes to the browser with the descriptors, so the canvas refuses bad links instantly.
- **Errors:** `WidgetException(message, recommendation)` for expected failures. `WidgetBase` wraps anything else in a generic error for the user; the details go to the server log only.
- **Cleanup:** a widget that holds something to release implements `IAsyncDisposable` or `IDisposable`; `RunAsync` disposes it after every run, failed or cancelled ones too, and logs a failing dispose instead of hiding the run's outcome.
- **Widget classes are checked once** (attribute, type id, ports, property types, unique ids, a public parameterless constructor) and the result is cached; a broken widget fails at startup with a message naming the class and the rule.
- **Property values** move between node JSON and widgets through `WidgetPropertyBinder` (FCH3002, which suggests a close property name; FCH3003); `WidgetValidator` checks required values and ranges (FCH3004, FCH3003) plus each widget's `Validate()`. `Suggestions.Closest` finds "Did you mean …?" candidates.
- **Service contracts used by widgets** (in Core): `IChatClientProvider` (credential → `IChatClient`; the provider owns the clients), `IFileStore`, and `IDocumentParser` with `DocumentParserRegistry`, which finds a parser by file extension. Core's built-in `PlainTextDocumentParser` reads `.md` and `.txt` (DEC-021); Infrastructure adds PDF (PdfPig: text per page, a note for a scanned page), DOCX, PPTX (slides with shapes, their geometry and speaker notes) and XLSX (sheets as Markdown tables) through DocumentFormat.OpenXml, and CSV/TSV, each within `ParserLimits` (characters, zip entries and unzipped size). Also `IToolRunner` (a named tool with named inputs → its outputs, DEC-033) and `IDocumentStores` (list, read and add files of a `$store:` by name, scoped to the run's workspace), and `[Requires]` with `WidgetDescriptor.Requirements` (DEC-051).

## 5. Workflow model and storage
- `ProjectDocument` → `WorkflowDocument[]` → `WidgetNode[]` + `Link[]` + viewport. Property values stay as JSON in the model, so the browser can edit any widget generically.
- `ProjectSerializer.Write` produces the canonical file (2-space indent, LF, fields in format order, relaxed escaping per DEC-019); `ProjectSerializer.Read` never throws for bad input: it checks syntax, size and depth, then structure, and returns the issues (FCH1xxx, FCH2xxx) with the project when there are no errors. A source-generated JSON context keeps it trim-safe for the WebAssembly client.
- **The stored workflow is the export format.** One serializer handles database storage, export and import, so they can't drift apart. Format: `docs/WORKFLOW_FORMAT.md`. `WorkflowSerializer` writes and reads one workflow with the same canonical form and checks; storage keeps each workflow as its text (DEC-006, DEC-054).
- Saving sends the whole workflow document with its version; the server validates it and rejects stale versions (optimistic concurrency).

## 6. Execution (Flowchemy.Engine)
Built in Iteration 1 · M2 (DEC-020). `services.AddFlowchemyEngine(options)` registers `WorkflowValidator` (singleton) and `WorkflowRunner` (scoped, so widgets get the services of the request that started the run).
1. **Check** with `WorkflowValidator`, the same checks import, the Validate button and runs use:
   - widget types (FCH3001, with "Did you mean …?");
   - properties through the binder and `WidgetValidator` (FCH3002–FCH3006), located under `widgets[i].properties.<id>`;
   - the graph (FCH4001–FCH4006);
   - the structural checks a run depends on.

   Paths are relative to the workflow; import adds the `workflows[i].` prefix.
2. **Order** the widgets topologically, ties in workflow order. A cycle is FCH4005 with its route (`a → b → a`), reported one at a time.
3. **Run** with `WorkflowRunner.RunAsync(workflow, workspaceId, options, ct)`, which returns `IAsyncEnumerable<RunEvent>`. `RunOptions` says whether cached steps may be reused (`UseCache`) and, for Run this step, which widget to run (`TargetWidgetId`): then only it and the widgets it depends on run.
   - The run stops before any widget starts if it has more than `MaxWidgetsPerRun` widgets (FCH4007) or the checks find an error. On a run, FCH4006 counts as an error.
   - Each widget is a new instance with its properties bound.
   - **References** (DEC-031, DEC-058, `RunReferences`): before it runs, the widget's own copy of its properties gets `$var:` values (static variables, then runtime values set by Set Variable earlier in the run), Expression properties evaluated by `Flowchemy.Core.Expressions` (FCH3007 when one fails), and last `$api:` values in `SendsToServer` properties, asked of `IWorkspaceReferences` with the host of the property's `TargetHostProperty`; a refused key fails the step with FCH5006. A missing variable or key, or an assistant, credential or store the project's Configuration doesn't allow, stops the run before it starts (FCH5003–FCH5007). Key values are redacted from everything the run reports, and a step that used a key is never cached.
   - Its inputs come from upstream outputs in link order, converted when the data types differ; a null output counts as no value. Several links into one input are combined as its settings say (list, concatenate, merge by name, zip; DEC-045); named links also reach the widget through `GetNamed`. An output feeding several widgets is computed once.
   - The step cache (`StepCache`, DEC-057) keys a step by its workspace, type, version, properties, a stamp of the assistants and credentials they name (`IWorkspaceReferences.GetSettingsStampAsync`, so editing one isn't answered from the cache), input settings and input values. A step found there isn't run again; the selected widget of Run this step always runs.
   - **Requirements** (R1.54, DEC-051): before it runs, each component a widget's `[Requires]` marks as required is asked of the host's `IRequirementChecker` (optional; the Web host's checks the Environment page's detector). A missing one fails that step with FCH5008 and the detector's advice; optional components never stop it. A step with a Tool or Store property is never reused from the step cache, like a step that used a key.
   - It runs with a timeout of `WidgetTimeoutSeconds`, or the project's lower time per widget (`RunOptions.WidgetTimeoutSeconds`), measured through `TimeProvider`; an output longer than `MaxOutputCharacters` fails the step.
   - When a source fails, a widget whose input is set to **continue** runs without it (FCH4008); one that needs it otherwise is skipped, and the run fails.
4. **Events:** the records in `Flowchemy.Core.Runs` are the contract with the browser; their JSON has a `type` discriminator.
   - `RunStarted` comes first.
   - For each widget: `WidgetStarted`, then either `WidgetSucceeded` (a text preview of each input and output, cut to `MaxPreviewLength`, the elapsed time and whether it came from the cache) followed by its `ResultPublished` events and its recommendations as `IssueRaised` (FCH6001 slow, FCH6002 empty, FCH6003 repeats its input), or `WidgetFailed` (message, recommendation). A widget that can't run because a source failed gets `WidgetSkipped`.
   - Previews and published text are redacted for secret shapes (`SecretRedactor`); values passed between widgets are not.
   - `RunCompleted` comes last (status, the issues the checks found, elapsed time). Failures, timeouts and cancellation end the stream this way instead of throwing.
5. **Limits and scope:** the limits come from `EngineOptions` (§7 configuration keys). Widgets run one at a time and the run stops at the first failure, unless the failed widget feeds an input set to continue; parallel branches come later. Logs carry ids, counts and timings, never values. Widget classes, their checks and data converters are trusted like the engine itself; plugin loading must guard them (ROADMAP).

## 7. Server
**Composition:** `Program.cs` calls `builder.AddFlowchemy()` (every service, from `Flowchemy:*` configuration), `InitializeFlowchemyStorageAsync()` (creates the data folder and applies migrations) and `app.UseFlowchemy()`. The pipeline: HSTS outside Development, HTTPS redirection in every environment (DEC-027), security headers, status-code pages, the first-run redirect, authentication and authorization, the rate limiter, antiforgery, then static assets, `/healthz`, sign-out, the API and the Razor components.

**API** under `/api/v1`, JSON, authenticated (401 without a session), workspace-scoped (another workspace's id is 404). Endpoints return typed results and ProblemDetails or ValidationProblemDetails (problems keyed by field id); request bodies are limited to 1 MB unless an endpoint says otherwise; every request except GET and HEAD needs the antiforgery header (DEC-024). Built in M3: projects, files, credentials and limits; M3.1 added paging and preferences; M4 the workflow editor's endpoints; M5 runs, import, export and Duplicate. Validate (`POST …/validate`) comes with Check in M8.
| Area | Endpoints |
|---|---|
| Projects | `GET /projects?search=&page=&pageSize=` (the search matches the name, description or category, case-insensitive; newest change first; a page of up to 100, default 12, with the total; past the end it serves the last page; each project lists the widget types it uses, DEC-029), `POST /projects` (a name, an optional description and an optional category; with an empty `main` workflow), `GET/PUT/DELETE /projects/{id}` |
| Workflows | `GET /projects/{id}/workflows/{workflowId}` (the workflow and its version), `PUT /projects/{id}/workflows/{workflowId}` (`{ version, document }`: checked by `WorkflowSerializer.Read`, stored canonically; a stale version is 409, a body or canonical text over the import limit is refused; R1.14) |
| Widgets | `GET /widgets` (every widget's descriptor from `IWidgetCatalog`; the editor renders from these) |
| Files | `GET/POST /projects/{id}/files` (multipart field `file`), `DELETE /projects/{id}/files/{fileId}` |
| Credentials | `GET /credential-kinds`, `GET/POST /credentials`, `PUT/DELETE /credentials/{id}`, `POST /credentials/{id}/test` (rate-limited) |
| Variables | `GET /variables?search=&page=&pageSize=` (the search matches the name or the value, case-insensitive; by name; a page of up to 100, default 12, with the total; past the end it serves the last page), `POST /variables`, `GET/PUT/DELETE /variables/{id}` (a name, `static` or `runtime`, and a static variable's value; the answer adds the inferred `type`), `GET /variables/{id}/usage` (the projects whose saved workflows refer to it, for the delete confirmation) (R1.38, Q18, DEC-041) |
| API keys | `GET /api-keys?search=&page=&pageSize=` (the search matches the name or the description, never the value; by name; paged like variables), `POST /api-keys` (a name, an optional description and the value, stored encrypted), `GET/PUT/DELETE /api-keys/{id}` (an update changes the description and replaces the value only when one is given; the name can't change), `GET /api-keys/{id}/usage` (the projects whose saved workflows refer to the key). No answer ever carries a value (DEC-042) |
| Document stores | `GET /document-stores/setup` (the administrator's roots by name, whether OneDrive is set up, the file size limit), `GET /document-stores?search=&page=&pageSize=` (the search matches the name, description, root, folder or kind; by name; paged like variables), `POST /document-stores`, `GET/PUT/DELETE /document-stores/{id}` (a name, a kind that can't change, a root and a folder inside it, subfolders, adding files and file types), `GET /document-stores/{id}/usage`, `GET /document-stores/{id}/browse?path=` (a folder's files of the store's types and, when allowed, its subfolders), `POST /document-stores/{id}/test` and `GET /document-stores/{id}/connect` (a OneDrive sign-in; both rate-limited). Outside `/api/v1`: `GET /oauth/onedrive`, the OneDrive callback (anonymous: the one-time state says which store; DEC-043). No answer carries a server path or a token |
| Tools | `GET /tools`, `GET /tools/status` (whether tools are on, network isolation, the interpreters and whether the caller is the administrator), `GET /tools/{id}`, `GET /tools/{id}/usage`; administrator only: `POST /tools`, `PUT/DELETE /tools/{id}`, `POST /tools/{id}/test` (the saved tool with sample input, rate-limited); `POST /projects/{id}/tool-confirmations/pending` (the named tools the project hasn't confirmed as they are now) and `POST /projects/{id}/tool-confirmations` (tool ids with the hashes read; a changed tool is 400) |
| Environment | `GET /environment?refresh=` (administrator only: each component, found or not, its version and command, the widgets that need it and the workflows that use them, and the tools status) |
| Limits | `GET /limits` (upload size and readable file types, which the browser checks before sending) |
| Runs | `POST /projects/{id}/workflows/{workflowId}/runs` (`{ document, useCache, targetWidgetId }`: the canvas's document, checked like a save; answers `text/event-stream` with one `RunEvent` per event; a missing credential or file ends the stream at once with FCH5001 or FCH5002 as errors; rate-limited; DEC-050) |
| Import, export, Duplicate | `GET /projects/{id}/export` (the canonical project file with `$schema`, `exportedAt` and `exportedBy`, as a download named after the project), `POST /projects/import` (`{ text, importAnyway }`: always 200 with the issue report, each issue with its line and column; errors block, warnings block until `importAnyway`; the new project when imported; rate-limited and audited), `POST /projects/{id}/duplicate` ("Name (copy)", its workflows and a copy of each file under a new id) |
| Preferences | `GET/PUT /preferences` (the signed-in user's theme and Projects view, DEC-028; the widget panel mode joins in M4) |
| Account | `GET /account`; `PUT /account/profile`; `POST /account/email/code` (to confirm the email, or to move to another one with the current password), `POST /account/email` (with the code), `PUT /account/email` (without a code, only on a server without email); `PUT /account/username`; `PUT /account/password`; `POST /account/password/code`, `POST /account/password/reset`; `POST /account/sign-out` (Q17, DEC-037). A wrong password or code answers 400 with the field, a locked account 423, a server without email 409, a code asked for too soon 429, a failed send 503 |

**Identity:** ASP.NET Core Identity with local accounts and cookie authentication (DEC-013). `WorkspaceClaimsPrincipalFactory` adds the user's workspace as the claim `flowchemy:workspace`, which `HttpWorkspaceContext` reads for the query filters. The account pages are static server-rendered pages (`Components/Account`, DEC-025): `/setup` (only while there are no accounts; `FirstRunMiddleware` sends every page there until then), `/account/login` (with the email or the username), `/account/forgot-password` (two steps: the email or username, then the code and a new password), `/account/lockout`, `/account/access-denied`, and `POST /account/logout`; their paths and input limits live in `AccountPages`. `AccountService` makes every account change for the API and these pages, with the rules in `AccountRules` and the email texts in `AccountMessages`; `AccountMailWorker` sends the queued account email (`AccountMailQueue`): reset codes from the sign-in page and change notices. Codes come from `AccountCodeStore` through `EmailCodeTokenProvider` (DEC-037); the security stamp is checked every minute. The fallback authorization policy requires an authenticated user.

**Persistence:** EF Core with SQLite by default. Tables: Identity (the user row also keeps the user's preferences as JSON, DEC-028, and the profile: full name and date of birth, DEC-038), `AccountCodes` (one encrypted code per account and purpose, DEC-037), `Workspaces`, `Projects` (name, description, category), `Workflows` (document JSON + version), `Credentials` (settings JSON + protected secret), `StoredFiles`, `AuditEvents`. A global query filter scopes every workspace-owned table to the current user's workspace, and saving stamps it on new rows.

**Data directory** (`Flowchemy:DataDirectory`; default `App_Data` under the content root, `/data` in Docker):
```
<data>/flowchemy.db                    SQLite database
<data>/keys/                           Data Protection key ring (protects credentials and cookies)
<data>/files/<workspaceId>/<fileId>    uploaded files under random names
<data>/store-files/<storeId>/          the files of an uploaded-files store
<data>/mail/                           Development only, without an SMTP server: account email as .eml files
```

**Credentials:** a credential kind (`ICredentialKind`) declares its fields: non-secret (base URL) and secret (API key). It also says whether it is local, tests connectivity through the outbound guard and builds an `IChatClient`: Echo (offline), Ollama (OllamaSharp), OpenAI-compatible (`Microsoft.Extensions.AI.OpenAI`); the HTTP kinds share `HttpCredentialKind`. `CredentialService` validates and stores credentials, `CredentialChatClientProvider` (the `IChatClientProvider` widgets use) finds them by name and turns provider failures into widget errors with a recommendation. Secrets are encrypted with Data Protection, never returned to the browser (`hasSecret: true` only) and never exported.

**Outbound request guard:** every server-side call to a user-supplied URL is checked. Only http and https; cloud metadata addresses are always blocked; private and loopback addresses are allowed only when `Flowchemy:Network:AllowPrivateNetworks` is true (default for local installs, so Ollama works; set false for shared cloud deployments). Details in `docs/SECURITY.md`.

**Configuration** (appsettings or environment variables, e.g. `Flowchemy__DataDirectory=/data`):
| Key | Default | Purpose |
|---|---|---|
| `Flowchemy:DataDirectory` | `App_Data` | database, keys, files |
| `Flowchemy:Network:AllowPrivateNetworks` | `true` | SSRF guard for user-supplied URLs |
| `Flowchemy:Mail:Host`, `Port`, `EnableSsl`, `UserName`, `Password`, `From` | none, 587, `true` | the SMTP server for account email (DEC-036); without a host, email is off outside Development |
| `Flowchemy:Mail:PickupDirectory` | `<data>/mail` in Development | write mail as `.eml` files instead of sending it |
| `Flowchemy:Limits:ImportBytes` | 5 MB | max import size |
| `Flowchemy:Limits:UploadBytes` | 20 MB | max upload size |
| `Flowchemy:Limits:WidgetTimeoutSeconds` | 120 | per-widget timeout |
| `Flowchemy:Limits:MaxWidgetsPerRun` | 200 | run size limit |
| `Flowchemy:Limits:MaxPreviewLength` | 1000 | characters of each output shown in run previews |
| `Flowchemy:Limits:MaxOutputCharacters` | 1,000,000 | characters a step may send on one output |
| `Flowchemy:Limits:StepCacheSize` | 500 | steps the step cache keeps |
| `Flowchemy:Limits:StepCacheMinutes` | 30 | how long a cached step lasts |
| `Flowchemy:Limits:SlowStepSeconds` | 30 | a step at least this long gets FCH6001 |
| `Flowchemy:Limits:JsonBytes` | 1 MB | max JSON request body |
| `Flowchemy:Tools:Enabled` | `false` | turn tools (Run Tool, Test run) on |
| `Flowchemy:Tools:AllowWithoutNetworkIsolation` | `false` | run tools without network permission where the server can't cut them off (Windows) |
| `Flowchemy:Tools:MaxOutputBytes` | 1 MB | output a tool may print before it is stopped |
| `Flowchemy:Tools:WorkFolder` | the system temp folder | where each run's working folder is made |
| `Flowchemy:DocumentStores:GoogleDrive:ClientId`, `ClientSecret`, `RedirectUri` | none | the Google Cloud app for Google Drive stores (DEC-043's pattern, Q15) |
| `Flowchemy:DocumentStores:UploadsFolder` | `store-files` | the folder of uploaded-files stores, under the data directory |
| `Flowchemy:Limits:SensitiveRequestsPerMinute` | 20 | rate limit per client address for sign-in, setup, credential tests, imports and runs |

## 8. Client (Flowchemy.Web.Client)
- **Shell (the owner's Figma design, Q10 and Q11):** `MainLayout` with the left navigation of every section in `AppSections` (Projects, Executions, Assistants, Marketplace, Tools, Credentials, Variables, API Keys, Document Stores) that the menu button collapses, and a top bar with the light/dark switch and the settings menu (the signed-in account, Security, Profile and Sign out, Q17; Settings joins in M4). Sections a later milestone builds show `ComingSoon`, which says what they will do and in which milestone. The project page uses `EditorLayout` instead: the whole window, no navigation. Both layouts get the theme and the MudBlazor hosts from `FlowchemyProviders`. `FlowchemyTheme` has Flowchemy's own light and dark palettes and the system font stack (DEC-026). Account pages are static server-rendered pages styled to match.
- **Preferences (DEC-028):** `App.razor` reads the signed-in user's preferences on the server and passes them to `Routes` as a parameter; Blazor hands the same value to WebAssembly, where `Routes` sets `UserPreferencesState`. So the prerendered page and the app start in the user's theme, with no extra request. The preferences are the theme, the list pages' view (tiles or list), the widget panel mode (floating or docked) and the editor view (Designer or Expert); a stored document without the last two gets their defaults. The theme switch, the list pages, the widget panel and the Settings page change them through `UserPreferencesState.SaveAsync`, which shows the change at once and saves it with `PUT /api/v1/preferences`.
- **Pages:** Projects (the landing page at `/projects`, where `/` leads, so the navigation marks it as current: coloured tiles or a list with categories, search over name, description and category with Ctrl+F, Add New, rename and delete, six to a page), Project (the editor shell: its top bar with the way back, the rename pencil, the save state, Save and the project settings menu with Files and Delete; the dotted canvas with the +, Check and run buttons and the canvas controls, which say when their milestone brings them), Credentials, and the settings pages Security (the username and the password, with the current password or a code from the email) and Profile (full name, phone, date of birth, and the email with `EmailDialog`). They (and `ProjectFilesDialog`, `EmailDialog` and the Security cards) derive from `ApiPageBase`, which loads data only once the page runs in the browser (the server prerenders a loading state), turns failed calls into the page's error message, disables buttons while a call runs, shows a form's problems on their fields (`RunFormAsync`), loads the sign-in page when the session expired (401) and cancels pending calls when the page goes away. Logic lives in code-behind (`*.razor.cs`), so bUnit tests cover it.
- **Variables page (R1.38, Q18, DEC-041):** `/variables`, laid out like Projects through `ListPage`, with the same tiles-or-list choice (the owner wants the same look and use on every list page): tiles (teal for static, orange for runtime) or a list, six to a page, search over name and value with Ctrl+F, Add New, edit and delete. Each variable shows its kind, its inferred type (Text, Number or Yes/no; "Set by a run" for a runtime variable), its value and the reference to write in a widget's text, `$var:Name`. `VariableDialog` saves through the API itself, so a name in use shows on its field; the delete confirmation names the projects that still use the variable.
- **API Keys page (R1.39, Q19, DEC-042):** `/api-keys`, laid out like Variables through `ListPage`: tiles or a list, six to a page, search over name and description with Ctrl+F, Add New, edit and delete. Each key shows a fixed mask with a lock instead of its value, its description, when the value was set and the reference to write in a widget property, `$api:Name`. `ApiKeyDialog` creates a key (name, description, value in a password field) or edits one (the name stays; the description changes; a value typed replaces the stored one, an empty field keeps it).
- **Document Stores page (R1.40, Q20, DEC-043):** `/document-stores`, laid out like API Keys through `ListPage`: tiles coloured by kind (local, network, uploaded files, OneDrive, Google Drive) with a sensitivity chip (R1.55), or a list, six to a page, search over name, description and location with Ctrl+F, Add New, edit, Browse and delete. Each store shows its kind, read only or read and add, subfolders, where it is (a root's name and a folder, or OneDrive and the account) and `$store:Name`; a OneDrive store that isn't connected offers **Connect**, a full-page navigation to `/api/v1/document-stores/{id}/connect`, and the callback comes back with `?onedrive=` and the outcome, shown in a snackbar. `DocumentStoreDialog` edits the settings (the kind is fixed once created; kinds without a root or without the OneDrive app are disabled); `StoreBrowseDialog` lists a folder, opens subfolders and runs **Test**. M7 adds uploaded-files stores, whose Browse dialog uploads and deletes files, Google Drive stores (connected like OneDrive), and the Public, Internal or Confidential label.
- **Document store access** (`Flowchemy.Infrastructure.DocumentStores`, DEC-043): `DocumentStoreRoots` reads the administrator's roots (`Flowchemy:DocumentStores:Roots`, by default `Documents` = `<data>/documents`) and refuses any that is, contains or lies inside the data directory except its documents folder. `StorePaths` holds the path rules. `DocumentStoreProvider` (base class) applies every store rule (paths, subfolders, hidden names, file types, size, read-only) before a provider's own `Core` methods: `FolderStoreProvider` for local and network stores (no link on the way), `OneDriveStoreProvider` through `OneDriveClient` (plain HTTPS to the Microsoft identity platform and Graph, no SDK). `OneDriveConnector` and `OneDriveSignIns` run the OAuth sign-in with PKCE and one-time server-side states. Read and add are ready for M7's widgets; the API offers Browse and Test.
- **References** (`Flowchemy.Core.References`, DEC-041, DEC-042, DEC-043): `ReferenceSyntax` is a reserved sign, `ReferenceSyntax.Variable` (`$var:`), `ReferenceSyntax.ApiKey` (`$api:`) or `ReferenceSyntax.Store` (`$store:`); its `Tokenize` splits text into plain text, references (the sign plus a name) and invalid references (the sign without a valid name). Signs are reserved in any case and have no escape. `ReferenceNames` holds the name rule of both. `VariableTypes` (`Flowchemy.Core.Variables`) holds the type inference. The pages, the server and, from M6, the engine use the same classes. On the server, `ReferenceUsage` finds the projects that refer to a variable or a key, and `ListPaging` pages the project, variable and API key lists.
- **Shared components** (`Flowchemy.Web.Client.Components`): `ListPage` (the frame of the landing-style list pages, Projects, Variables, API Keys and Document Stores: the one-row header with search, Ctrl+F, the tiles or list switch and Add New; the error, loading and empty states; the pager; and the styles of the tiles and rows, name buttons, chips and references; `AccentOf` gives an item its tile colour), `VariableDialog` (a variable's name, kind and value), `ApiKeyDialog` (an API key's name, description and value), `ReferenceDelete` (the delete confirmation of a variable, a key or a store, naming the projects that use it), `DocumentStoreDialog` and `StoreBrowseDialog` (a store's settings; Browse and Test), `ProjectDialog` (name, description and category, for Add New and rename, plus the delete confirmation), `ProjectFilesDialog` (a project's files), `FocusShortcut` (Ctrl plus a key focuses an element, through the keyboard module `js/shortcuts.js`, DEC-035), `SettingsPage` (the frame of a settings page), `UserNameCard` and `PasswordCard` (the Security page's cards), `EmailDialog` (confirm or change the email), `WidgetIconList` (a project's widget icons, then "+ N more"), `WidgetGlyph` (a widget's icon on a disc of its accent, in the accent mixed with the text colour so it reads on either theme; the tiles, the widget panel and the cards use it) and `WidgetIcons` (a widget's Material icon name to the MudBlazor icon, with a fallback).
- **API client:** `IFlowchemyApi` and, for the editor, `IEditorApi` (widgets and workflows), both implemented by `FlowchemyApi`, registered by `AddFlowchemyClient` (also used by the server for prerendering). It sends the antiforgery header on writes and throws `ApiException` (status, message, problems per field; status 0 when the server can't be reached).
- **Editor (M4, `Flowchemy.Web.Client.Editor`):** `EditorModel` holds the workflow in the browser: widgets (`EditorNode`), links in order (`EditorLink`), named inputs with Combine and If a source fails (R1.48), and the viewport. It checks a link before adding it (`CheckLink`: an output to an input, data types through `DataTypeRegistry.CanLink`, no loop, a named input once; a single-value input's old link is replaced) and lists each widget's problems (`ProblemsOf`: missing links and required values, ranges, `$api:` outside fields marked `SendsToServer`, `$store:` outside store fields, names the workspace lacks). Every change raises `Changed`, bumps the widget's `Revision` and marks the model dirty; `Changes` lets a save that overlapped an edit stay dirty. `EditorSession` is what the components share by cascade: the model, the workspace's names for the pickers, the Designer or Expert view, the selection and the widget dragged from the panel.
- **Canvas adapter (DEC-004):** `WorkflowCanvas` renders the cards and one SVG group per link, and `js/canvas.js` owns everything that follows the pointer: pan and zoom (one CSS transform on the world), moving a card (a transform, with its links' ends offset from positions read once, at most one update a frame), the line that follows the pointer while linking (inputs that can take it light up and the rest dim; within 56 px, or on an input's row, the line snaps to that input, which grows and shades its row, and an input that can't take it shows the line dashed red; the inputs' places are read once per drag and after a zoom), linking from the keyboard (Enter on a focused output, the arrow keys through the inputs that can take it, each focused so a screen reader names it and panned into view, Enter links, Escape stops), the chip and the marked ports of the link under the pointer, the link curves (measured from the ports after each render and when a card changes size), the Delete key and background clicks. It reports only finished gestures: `NodeMoved` (snapped to the 24 px grid), `ViewportChanged`, `LinkDropped` (to the input the line snapped to, else the input under the pointer), `LinkReleased` (a link dropped on the empty canvas, or Enter on an output no input can take: the canvas opens a picker of the widgets that can take it, and the one picked is added at the drop point already linked, through `EditorModel.WidgetsTaking` and `AddLinked`), `PickerDismissed`, `DeletePressed`, `BackgroundClicked`. Nothing else touches the canvas library, so a diagram library can replace it behind the same component.
- **Project page (M4):** the top bar (the way back, the name and its pencil, the save state, Save and Ctrl+S through `CommandShortcut`, the project settings menu), the round + for the widget panel, Check, the run button and the canvas controls (zoom in, zoom out, fit, lock positions). It loads the widgets (`GET /api/v1/widgets`), the `main` workflow and, in the background, the pickers' names (credentials, files, variables, API keys, stores). Save sends the whole workflow with the version it was loaded at; a stale version shows a warning with Reload (R1.14). Leaving with unsaved changes asks first (`NavigationLock`).
- **Widget panel (`WidgetPanel`):** floating over the canvas or docked at its left (pinned; remembered per user); search over names, descriptions and categories; collapsible categories in a fixed order; click to add a widget in the middle of the canvas or drag it onto the canvas; the Designer and Expert toggle (remembered per user, R1.50).
- **Node card (`NodeCard`):** header (icon, label renamed by double-click, category colour, the problems badge with its tooltip, remove); an Inputs section with the input ports on the left (coloured by data type, with an "i" for descriptions) and the basic properties; advanced properties under "Additional parameters" in Expert view or as Auto chips that show the value and why in Designer view; an Output section with the output ports on the right. An input that takes several links (`MultiInput`) lists its named inputs and links in order, reordered by dragging or with ↑, with "+ input" and its Combine and If a source fails settings. A card renders again only when its widget, the session or its selection changed.
- **Property editors (`Flowchemy.Web.Client.Editor.Properties`):** `PropertyField` shows the label and picks the editor from `PropertyEditorRegistry` by the descriptor's editor key: text and multi-line text (with the reference picker, `$api:` only in `SendsToServer` fields, and a larger editor for long text), number, toggle, select, credential (with a link to Credentials), file, key/value, document store (`$store:` names) and Expression (checked as you type by `ExpressionCheck`, R1.49; the evaluator comes in M6). Editors derive from `PropertyEditorBase`.
- **Tools page (R1.37, DEC-033):** `/tools`: the server's tool status (off, no network isolation), the interpreters found, a tile per tool; the administrator adds, edits (the edit dialog Test-runs the saved tool with sample input) and deletes, whose confirmation names the projects running the tool; others read the script. `ToolConfirmDialog` shows the scripts a run needs confirmed (FCH5010) and runs again once confirmed. The Tool property editor lists the workspace's tools and adds the picked tool's inputs as named inputs.
- **Environment page (R1.54):** `/environment`, in the user menu, administrator only: each component with its status, how to install it, the widgets that need it and the workflows that use them, and Check again.
- **Settings page (`/settings`, R1.30):** the theme, the widget panel mode and the editor view, each saved at once.
- **UI registries** (front-end extension points): property editors by editor key (`PropertyEditorRegistry`, built in M4); node renderers by widget type and output renderers by data type come when a widget needs one.

## 9. Extension points
| To add… | Implement and register | Core change? |
|---|---|---|
| A widget | `WidgetBase` subclass with `[Widget]`; `AddFlowchemyWidgets(assembly)` | No |
| A data type or conversion | data type + `IDataConverter` | No |
| An LLM or other provider | `ICredentialKind` (fields, local or external, Test, chat client; derive from `HttpCredentialKind` for HTTP servers); `services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, MyKind>())` | No |
| A document format | `IDocumentParser`; `services.AddSingleton<IDocumentParser, MyParser>()` | No |
| A property editor (UI) | a component derived from `PropertyEditorBase`, registered with `PropertyEditorRegistry.Register<T>(key)` | No |
| A custom node look (UI) | node renderer for a widget type | No |
| An output viewer (UI) | output renderer for a data type | No |
| A database provider | EF Core provider + migrations project, chosen by configuration | No |
| A file-format upgrade | `IFormatMigration` or `IWidgetMigration` | No |

## 10. Hosting
- **Local:** `dotnet run --project src/Flowchemy.Web`, then https://localhost:7080 with the .NET development certificate (`dotnet dev-certs https --trust` once per machine); http://localhost:5080 only redirects (DEC-027); zero configuration; the first visit opens the setup page; data in `src/Flowchemy.Web/App_Data` (git-ignored).
- **Docker (M9):** one non-root image based on the ASP.NET Core runtime; `docker compose up`; volume at `/data`; HTTPS with a self-signed certificate created in `/data` on first start unless one is supplied (a trusted certificate or a TLS proxy in shared deployments). Ollama on the host is reachable at `http://host.docker.internal:11434`; the compose file maps `host-gateway` so this also works on Linux.
- **Cloud (later iterations):** the same image on Azure Container Apps or AWS ECS/App Runner; PostgreSQL; Data Protection keys in shared storage protected by Key Vault or KMS; forwarded headers; `AllowPrivateNetworks=false`.
- **Cross-platform:** paths via `Path.Join`; case-sensitive file names; LF line endings; no Windows-only APIs (analyzer CA1416 stays on).

## 11. Quality
- One test project per source project; `Flowchemy.TestKit` for shared fakes, fixtures and the widget harness.
- Architecture tests for the dependency rules; security tests for every endpoint (401 when unauthenticated, 404 across workspaces). `Flowchemy.Web.Tests` runs the real server in memory (`WebApplicationFactory`, Production environment over HTTPS); `Flowchemy.Web.Client.Tests` renders the pages with bUnit over a fake API.
- `scripts/check.cs` runs build, tests and coverage gates locally. CI (GitHub Actions) builds and tests on Ubuntu, Windows and macOS, and enforces the coverage gates on Ubuntu.
