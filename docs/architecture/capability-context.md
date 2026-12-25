# Architecture: the capability context and its brokers (design)

> **Status: accepted as the plan for M36 to M38** (owner, 2026-12-25: Iteration 8, Q1 and Q2; review decision D2; DEC-152). Nothing here is built, and building it is asked for on its own. It is the plan for M36 to M38 and replaces the sketch in `docs/architecture-review.md`, F10. Written in M27 (2026-12-24) from the code as it is: `src/NeuRail.Core/Widgets/IWidgetContext.cs`, `src/NeuRail.Engine/StepServices.cs` and `src/NeuRail.Web/Hosting/WidgetServices.cs`.
>
> **After Iterations 9 to 11 (2026-12-25; DEC-162, DEC-163, DEC-166):** M36 to M38 come after them. A widget will name an agent where §2 and §3 say assistant, Chat's rows go to the outputs of a Hub, and Data Map's to the Hub. M36's plan updates the table; the rules of §4 hold as they are.

## 1. What is wrong today
A widget asks `IWidgetContext.Services` for a host service by its type. Since M14 it gets only the 22 types in `WidgetServices` (DEC-106), and `StepServices` wraps five of them to count tokens and record reads. Three things still hold:
- **The widget passes the workspace and the run.** `IDocumentStores.ReadAsync(workspaceId, …)` takes them as arguments, so correctness depends on every widget passing `context.Run`'s values. The wrappers check some calls, not all.
- **Secrets reach widget code.** A `$api:` reference in a property that sends to a server is replaced by the key's value before the widget runs (`RunReferences`). `IWidgetHttp` then checks only the outbound guard, so widget code could send the key to another public host.
- **A service is all or nothing.** A widget that needs to read one store gets every method of `IDocumentStores`. Nothing says on its card what a widget uses, and nothing can be granted or refused per widget.

## 2. The context after M38
A closed set of brokers on the context. Each takes the workspace, the run and the step from the engine, never from the caller.

| Member | What a widget does with it | Brokers what today |
|---|---|---|
| `Run` | reads which run, mode and sample this is; the Chat tab's message | `RunInfo`; `IChatSession` |
| `Get`, `GetAll`, `GetNamed`, `Set`, `Publish`, `IsLinked`, `LinkOrder`, `SetVariable` | reads inputs, writes outputs | unchanged; they stay on the context (see §6, point 1) |
| `Models` | asks a model, or embeds text, by the assistant a property names | `IAssistantProvider`, `IChatClientProvider` |
| `Http` | sends a request; names a key as `$api:Name`, never holds its value | `IWidgetHttp` |
| `Stores` | lists, reads, searches and writes the stores its properties name; reads a file as documents | `IDocumentStores`, `IFileStore`, `IKnowledgeSearch`, `DocumentParserRegistry` |
| `Tables` | reads a table through a described source; reads an ontology | `IDataTableSource`, `IOntologies` |
| `Tools` | describes and runs the project's confirmed tools | `IToolCatalog`, `IToolRunner` |
| `Documents` | writes a document, a workbook or a deck; reads a workbook or a storyboard file | `IDocumentWriter`, `ISpreadsheetWriter`, `IDeckWriter`, `IWorkbookReader`, `IStoryboardFileReader` |
| `Media` | speaks text, encodes audio and video, renders frames | `ISpeechEngines`, `IAudioEncoder`, `IVideoEncoder`, `IFrameRenderer` |
| `Artifacts` | keeps and finds the step's artifacts | as today (`IArtifactStore`) |
| `RaiseTrace`, `ReportIssue`, `ReportToolCall`, `WaitAtBreakpointAsync`, `RequestApprovalAsync`, `Logger` | says what it does; waits; asks | unchanged |
| `Helpers`, `Budget`, `Sensitivity` | a lead's helpers and budget; the step's label | unchanged |
| ~~`Services`~~ | — | removed in M38 |

## 3. What each of the 22 widget services becomes
| # | Service today | Used by | Becomes | What changes for the widget |
|---|---|---|---|---|
| 1 | `DataTypeRegistry` | no widget | **dropped from the list** in M36 | Nothing: converting values is the engine's work. It was listed and never asked for. |
| 2 | `DocumentParserRegistry` | Data Source, Document Loader, Audio Narration | `Stores.ReadDocumentsAsync(file)` | The broker picks the parser and applies the size limits; the widget never sees a stream it could parse another way. |
| 3 | `IAssistantProvider` | every model widget (`ModelWidgetBase`), the Repeat judge, the notes and script writers | `Models.For(assistantReference)` | The widget names the property; the broker resolves the assistant and applies its settings. |
| 4 | `IChatClientProvider` | the same | `Models.AskAsync`, `Models.AskWithToolsAsync` | One call in place of "resolve, build options, call, count". The broker counts tokens, and from M39 applies the label policy as it sends. |
| 5 | `IChatSession` | Chat | `Run.Chat` | The Chat tab's message is an input of the run, so it is read from the run. |
| 6 | `IDataTableSource` | Data Table, Data Map, Chat | `Tables.ReadAsync(query)` | The broker records the read and tags the columns; `DataTableQuery.TagByHints` moves behind it (Iteration 4's follow-up). |
| 7 | `IDeckWriter` | Presentation | `Documents.WriteDeckAsync` | The same call; the result goes to `Artifacts`. |
| 8 | `IDocumentStores` | six widgets | `Stores.ListAsync`, `ReadAsync`, `WriteAsync`, `SensitivityAsync` | No workspace argument. Only the stores the widget's own store properties name. Reads are recorded and labelled by the broker, which `RecordingDocumentStores` does today from outside. |
| 9 | `IDocumentWriter` | Document Writer, Presentation | `Documents.WriteAsync` | The same call. |
| 10 | `IFileStore` | Document Loader | `Stores.OpenFileAsync(fileId)` | Only files of the project that runs. |
| 11 | `IFrameRenderer` | Doodle Video | `Media.RenderFramesAsync` | The same call. |
| 12 | `IKnowledgeSearch` | Chat | `Stores.SearchAsync(store, question)` | The embedding call is the broker's, counted under `Models`. |
| 13 | `IOntologies` | Data Map, Chat | `Tables.OntologyAsync(reference)` | Only the ontology a property names. |
| 14 | `ISpeechEngines` | the media widgets' voice stage | `Media.SpeakAsync` | A cloud voice's key stays with the broker. |
| 15 | `ISpreadsheetWriter` | Spreadsheet Writer | `Documents.WriteWorkbookAsync` | The same call. |
| 16 | `IStoryboardFileReader` | Presentation, the media file helper | `Documents.ReadStoryboardAsync` | The same call. |
| 17 | `IToolCatalog` | the Agent's tools (`CallableTool`) | `Tools.Describe(names)` | Only the tools the widget's own tool properties list, and only confirmed ones. |
| 18 | `IToolRunner` | Run Tool, the Agent's tools | `Tools.RunAsync(name, inputs)` | The same rule; the approval before a tool that changes something stays the widget's call to `RequestApprovalAsync`. |
| 19 | `IVideoEncoder` | Doodle Video | `Media.EncodeVideoAsync` | The same call. |
| 20 | `IAudioEncoder` | Audio Narration | `Media.EncodeAudioAsync` | The same call. |
| 21 | `IWidgetHttp` | HTTP Request | `Http.SendAsync(request)` | The request carries `$api:Name` as a handle. The broker puts the key in, for the host the key is bound to, and refuses any other host. |
| 22 | `IWorkbookReader` | Presentation | `Documents.ReadWorkbookAsync` | The same call. |

`IEmbeddingProvider` isn't on the list today; `StepServices` wraps it for the search. It stays inside the `Stores` and `Models` brokers and no widget gets it.

## 4. Rules every broker keeps
1. **Workspace, run and step come from the engine.** No broker method takes a workspace id.
2. **A broker gives only what the widget's own properties name:** the stores of its store properties, the tools of its tool properties, the assistant of its assistant property. The descriptor already says which property is which (`Editors.Store`, the tool list, the credential and assistant editors).
3. **Secrets stay on the broker's side.** `$api:` is no longer filled into a property before the step; it travels as a handle.
4. **Brokers record.** Reads, token counts, the hosts and models used, and from M48 the audit rows. `StepServices` and its five wrappers go: what they do from outside becomes what a broker does.
5. **Labels are set by brokers and the engine.** An output's label is the highest of its inputs and reads. Widget code can't lower one.
6. **The interfaces are serializable in shape:** plain requests and results, streams as handles. That is what lets M60 put a widget in another process with no change to its code.

## 5. Declared use
A widget says what it uses: `[Uses(Capability.Models)]`, `[Uses(Capability.Http)]` and so on, one per broker. The descriptor carries it; the card and, later, the install screen of a package show it. In M36 and M37 a broker the widget didn't declare refuses the call; a built-in widget that forgets one fails its own test, which the analyzer can also report at build time (a new NR code).

## 6. Points for the owner
1. **Inputs and outputs stay on the context,** not behind `context.Io` as the review's sketch had it. Every widget calls `Get` and `Set`; moving them breaks every widget and every sample in the widget guide and guards nothing.
2. **One break, at M38 (D2).** M36 and M37 add the brokers beside `Services` and move the widgets, broker by broker. M38 removes `Services`, with its decision entry, TestKit and the widget guide in the same change. Every widget is in this repository, so the break costs one change.
3. **If D2 is "no":** the brokers still come, beside `Services`, and M38 stops short of removing it. The allow-list of DEC-106 stays the guard for what is left, the hostile-widget tests keep testing it, and the out-of-process sandbox (M60) has to carry a second, type-based protocol. The rest of this design holds either way, which is why M27 could write it before the answer.
4. **Eight brokers, not five.** The review named Models, Http, Stores, Tables and Tools. The media and document engines (twelve of the 22 services) need a home too; `Documents` and `Media` hold them. They guard little today and matter for M60: a widget in a sandbox can't write a file itself.
5. **`DataTypeRegistry` leaves the list in M36.** No widget asks for it.

## 7. What M27 did towards it
- A step returns an immutable result (`StepResult`): its outcome, outputs and label. One place writes it into the run (`RunState.Take`). A broker can therefore return what it saw the same way, and steps can later run side by side (M34).
- `StepExecutor` is the one class that builds a step's context, so the brokers are built in one place.
- Still shared while a step runs, and why: the run's variables and known secrets (`RunReferences`, run-wide by design), the live event channel, the trace count, the artifact budget, the run's control, and a lead's helpers, which run inside the lead's step (DEC-145).

## 8. Order of work
| M | What | Proof |
|---|---|---|
| M36 | The broker interfaces in Core beside `Services`; `[Uses]`; `Models`; every model widget moves | LLM Chat and a judged Repeat Until run through `context.Models`; each card lists what its widget uses |
| M37 | `Stores`, `Tables`, `Tools`, `Http`; `$api:` as a handle | a test widget that holds `$api:Name` can't read the key or send it to another host |
| M38 | `Documents`, `Media`; `Services` removed (if D2 is yes) | the hostile-widget tests pass with no allow-list |
