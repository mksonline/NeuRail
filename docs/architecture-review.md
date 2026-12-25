# NeuRail architecture review

2026-12-20 · branch `iteration/3-creative` at `68942a1` · written for the repository owner, from `architecture-review-brief.md`

## How to read this

- **Scope:** all of `src/`, the docs and the brief. Nothing was built, run or changed.
- **Evidence labels:** **(V)** verified: I read the code at the lines cited. **(I)** inferred from code or docs, not confirmed by reading every path or by a test.
- **Method:** I read the SDK, the engine and the hosting code. Four read-only reviewer agents surveyed security, widgets, UX, and ontology with models and reuse. I re-read each of their claims in the code before using it. Security claims were read twice: by the agent and by me.
- **Not covered:** tests, package licences, the Docker files, and most of the Blazor client beyond the lines cited.
- **Your answers before the review:** one output per widget, per-table or shared ontology, and what publishing means are open, for this review to recommend. A hosted multi-tenant version is planned, so isolation between tenants is treated as a first-class requirement.
- **Your answers after the review (2026-12-20):** flow widgets keep several outputs; every Data Table has its own generated ontology, which grows progressively; upgrades are offered and may be declined; each customer has its own hosted install. Section 5 records them. F8, F16, F18, F19, F21 and F25, and the roadmap, carry a dated note where an answer changes them.
- **Added on 2026-12-21:** the owner approved the ontology graph editor (`docs/superpowers/specs/2026-12-21-ontology-graph-editor-design.md`, DEC-124 to DEC-126). F21 and section 6 carry a dated note.
- **Added on 2026-12-24:** the owner took workflows as widgets (F22) out of the plan, to come back to if they are needed (DEC-135). F8, F22, D8 and section 6 carry a dated note.
- Findings are numbered in ranked order (impact against cost). The order to build them in is section 6.
- **Corrected the same day, while planning Iteration 4:** F7. Import already refuses a file with a cycle, so its impact is Low. It keeps its number so references hold.

## 1. Overall assessment

NeuRail today is a well-built, single-user, local-first workflow editor. The layering is clean, widgets are declarative, files round-trip through one serializer, validation gives coded issues with advice, and the docs are current. For that product the code quality is high, and goals 2 to 4 of the brief are partly met.

It is not yet the platform the brief describes. Three things stand between the two.

1. **The trust boundary is in the wrong place.** Widgets run inside the host and are "trusted like the engine itself" (`WorkflowRunner.cs:90`). A widget can reach the database, the secret vaults and every other host service. API keys are handed to widget code as plain text. Tools are cut off from the network only.
2. **A run lives inside an HTTP request.** Closing the browser cancels it. There is no job queue, no saved workflow version and no unattended run. Publishing, schedules, API runs, workflows as widgets and hosted workers all need a run that outlives the request.
3. **There is no identity model.** One account, one workspace, one administrator flag. Projects, workflows and runs record no user. Nothing reads the audit log.

The biggest risks, in order:

- **Opening up before boundary 1 exists.** One hostile community widget, or one administrator with a three-line Python tool, could read every secret the install holds (F1, F10, F18, F19). With one install per customer (decided 2026-12-20), that is one customer's secrets and no longer every customer's.
- **Promises the code does not keep yet.** "DataTable fields are tagged automatically" holds only when an ontology is attached (F2). `docs/SECURITY.md` (line 140) says the artifact workspace isn't reachable from a widget's services; the store behind it is registered where they can reach it (F1).
- **Feature breadth ahead of platform depth.** Iteration 3 added three media widgets. They are the heaviest users of the service locator and of hand-written caching, so each new one raises the cost of fixing the seams.
- **Structural debt on the critical path:** a 1,269-line runner, strictly sequential execution, an in-memory cache.

From scratch I would build three seams, in this order. Almost every goal in the brief lands on one of them.

- A **capability context**: widgets get brokers, never services or secrets.
- A **run service**: runs are durable jobs over immutable workflow versions.
- An **identity and audit model**: members, roles, and an actor on everything.

## 2. What to keep

1. **Declarative widgets and descriptors.** A widget is a class with attributes. The browser renders from `WidgetDescriptor` and never loads widget assemblies, which is also a security asset. Small widgets are nearly all logic: Text Input is 24 lines. (V)
2. **The sealed lifecycle.** `WidgetBase.RunAsync` checks, pauses, runs, wraps errors and disposes. Authors write `ExecuteCoreAsync` only. (V)
3. **Clean layering.** Core references three Microsoft abstraction packages and YamlDotNet. Engine, Widgets and the client reference no NeuRail project but Core (project files). The engine names no widget type id. It can be hosted in a worker as it is. (V)
4. **One serializer, references by name.** Storage, export and import share `ProjectSerializer`. `$var:`, `$api:`, `$store:` and `$onto:` keep secrets and server paths out of files. (V)
5. **`ValidationIssue` and the FCH catalogue.** Code, severity, message, recommendation, location, "did you mean". Import never executes anything. This is the right model; F13 spreads it.
6. **QueryGuard.** Every statement is parsed in its engine's dialect (`DataTableSource.cs:138-141`). Values are bound as parameters (`:513`). Names taken from an ontology are validated (`:240-243`). SQLite is read from a private read-only copy (`:275-276`). SQL Server is always rolled back (`:341`). (V)
7. **Engine-side decorators** that count tokens and record reads (`StepServices.cs`). Widgets get usage and read tracking with no code. They are the seed of the brokers in F10. (V)
8. **The artifact workspace.** Content-addressed files per project, lineage of which step used what, inferences with corrections that go stale when their input changes, and *Why did this run?*. This is distinctive. Build reuse on it (F14).
9. **Fail-closed sensitivity rules where they exist.** Under an ontology an unknown column is Confidential when any labelled one is. A lowered label needs a reason and keeps a warning (FCH7601, FCH7602). A reused step asks the store for its label again and re-runs if it changed (`WorkflowRunner.cs:951-956`). (V)
10. **The workspace-scoped DbContext.** A filter on every owned entity and a save guard that refuses another workspace's rows (`NeuRailDbContext.cs:376-392`). Keep it as the first wall; F19 adds the second. (V)
11. **Tool consent.** A tool runs only if the project confirmed that exact script hash (`ToolRunner.cs:49`), with a clean environment and time and output caps. The consent model is right. The sandbox is what is missing. (V)
12. **Run events as plain records**, with pause, step, stored replay, draft and final runs, and pins.
13. **The expression language.** A small interpreter with limits, shared by server and browser. (V)
14. **Local-first defaults.** Echo and Ollama providers, no telemetry, an outbound request guard.
15. **The working discipline.** A lean `CLAUDE.md` with read-on-demand docs, logged decisions, coverage gates, CI on three systems, the rule of two. F9 changes only the shape of two documents.

### Patterns in use

| Pattern | Where | Confidence | Verdict |
|---|---|---|---|
| Template Method | `WidgetBase.RunAsync` calls `ExecuteCoreAsync` and `Validate`; `ModelWidgetBase`, `TemplateWidgetBase` | Confirmed | Appropriate. Keep the driver sealed. |
| Decorator | `StepServices` wraps chat, embeddings, stores and tables in counting and recording versions | Confirmed | Appropriate. |
| Proxy (protection) | `StepServices` over `IServiceProvider`; DEC-052 names the brokered services the choke point | Partial | Degraded: it guards two types and passes every other request through (F1). |
| Adapter | `ArtifactWorkspaceAdapter` (Infrastructure store to the engine's contract); `ScopedArtifactStore` (workspace API to one node's store) | Confirmed | Appropriate. The first trusts the workspace id its caller passes (F1). |
| Strategy | `IQueryDialect`, chosen by engine id (`DataTableSource.cs:138`); `ICredentialKind`; `IOntologyRule` | Confirmed | Appropriate, and incomplete for databases (F15). |
| Interpreter | `ExpressionNode` records with `ExpressionEvaluator` (`Core/Expressions`) | Idiomatic | Appropriate: a small, stable grammar. |
| Visitor, as pattern matching over a closed set | `RunEvent` records; `RunMonitor.Apply` switches on them | Idiomatic | Appropriate. `Apply` is long; split it by event. |
| Decorator over a stream | `RunRegistry`, `ChatMemory`, `ArtifactSweeper` and `RunHistory` wrap the run's event stream (`RunEndpoints.cs:138-148`) | Idiomatic | Fine for an editor run. It ties saving a run to someone reading the stream (F17). |
| Facade | `NeuRailApi`: 100 public methods in `NeuRailApi.cs` | Confirmed | Degraded. Split by area, as `NeuRailApi.Ontologies.cs` already does. |
| Registry, Null Object (not GoF) | `WidgetCatalog`, `DataTypeRegistry`, `PropertyEditorRegistry`; `ArtifactStore.None` | Confirmed | Appropriate. |

- **Considered and rejected:** `WidgetMigrations.Apply` is a keyed lookup run in a loop, a version ladder, and fine as it is. `IWidgetContext.Services` is a Service Locator, which is an anti-pattern here (F1, F10).
- **Missing, with concrete pain:** Strategy for database engines (F15). Composite for workflows as widgets (F22). Command for runs as stored requests (F17). A remote Proxy for out-of-process brokers (F18). Template Method for the media family (F24).
- I would add no pattern beyond these. The rule of two has kept the code free of speculative abstraction, and that is worth protecting.

## 3. Findings

### Ranking

| # | Finding | Area | Impact | Cost |
|---|---|---|---|---|
| F1 | Widgets can ask for any host service | Security | H | L |
| F2 | Columns are tagged sensitive only when an ontology is attached | Data protection | H | L |
| F3 | A forced re-run still reuses kept artifacts | Reuse | M | L |
| F4 | Database error text reaches the user unchanged | Data protection | M | L |
| F5 | Small leaks and limits: export, logger, rate limit | Security | M | L |
| F6 | Finding a widget: no keywords, no ranking, fixed category order | UX | M | L |
| F7 | Loops are refused, but the refusal doesn't show where | UX | L | L |
| F8 | One output per widget: adopt "one result, several exits or facets" | Widgets | M | L |
| F9 | The docs are accurate and too dense to load cheaply | Cost | M | L |
| F10 | Capability context: brokers in place of services and secrets | Security, widgets | H | M |
| F11 | Sensitivity should decide which models and hosts see a value | Data protection | H | M |
| F12 | The audit trail misses the workflow lifecycle | Audit | H | M |
| F13 | One issue model from the engine to the field | UX | H | M |
| F14 | Reuse: two mechanisms, one of them lost on restart | Reuse | H | M |
| F15 | Database sources need one engine abstraction | Data | H | M |
| F16 | No workflow versions, so nothing to publish | Engine, audit | H | M |
| F17 | Runs die with the HTTP request | Engine | H | H |
| F18 | No sandbox for untrusted widgets or tools | Security | H | H |
| F19 | Tenancy has one wall; identity has no roles | Security, SaaS | H | H |
| F20 | No agents, no parallel steps, no Claude provider | Models | H | H |
| F21 | Ontology: on demand, optional, two-way diff | Ontology | H | H |
| F22 | Workflows as widgets | Widgets | H | H |
| F23 | `WorkflowRunner` is one 1,269-line class | Engine | M | M |
| F24 | Media widgets are about half plumbing | Widgets | M | M |
| F25 | Serialization and widget versions | Widgets | M | M |
| F26 | Overlapping widgets; widget names hard-coded in the client | Widgets, UX | M | M |
| F27 | Tokens are estimated and counted; nothing caps them | Cost | M | M |
| F28 | Core is the SDK and several domains at once | Widgets, cost | M | H |
| F29 | Legacy Flowchemy names | Cost | L | M |

### F1. Widgets can ask for any host service
**Area** Security · **Impact** H · **Cost** L · **Risk** Low. A built-in widget may use a service missing from the list; the widget tests catch it.

- **Now.** `IWidgetContext.Services` is an `IServiceProvider`. `StepServices.GetService` returns `null` for two interfaces, wraps four services, and passes every other request to the request's container (`src/NeuRail.Engine/StepServices.cs:21-38`; `RunServices.cs` passes through the same way). Registered there, so reachable from widget code: `NeuRailDbContext`, the vaults (`SecretVault.Unprotect` is public, `src/NeuRail.Infrastructure/Vaults/SecretVault.cs:37`), `ToolRunGate.Allow`, `AuditLog`. (V) The two blocked interfaces can be had another way: the store behind them is registered under its own type (`FileArtifactStore`, `InfrastructureServiceCollectionExtensions.cs:106`), and asking for `IServiceProvider` returns the raw container. (I: follows from the pass-through and standard Microsoft DI behaviour; not run.)
- **Instead.** An allow-list. Built-in widgets resolve only 21 service types, all declared in Core (counted: 38 calls in 20 files). Resolve only types registered as widget services, and return `null` for everything else, `IServiceProvider` included.
- **Why.** It turns "anything" into a known, reviewable list in about a day, and that list is where F10 starts. It doesn't stop reflection inside the process. Only F18 does.

### F2. Columns are tagged sensitive only when an ontology is attached
**Area** Data protection · **Impact** H · **Cost** L · **Risk** A behaviour change: more values are masked by default. It needs your OK and a release note.

- **Now.** `OntologySensitivity.Apply` skips the name check when it gets no labels (`src/NeuRail.Core/Ontology/OntologySensitivity.cs:77-81`). `DataTableSource.LabelAsync` builds labels only when the widget names an ontology (`src/NeuRail.Infrastructure/Tables/DataTableSource.cs:158-190`). Data Table's ontology is an optional Advanced property and its floor defaults to Public (`DataTableWidget.cs:67-77`, `:147`). So an `email` or `ssn` column of a plain CSV or table gets no label. (V) Masking keys off the label, so those values reach previews, prompts and cloud models as they are. (I) The store's own label and FCH5009 still apply when the whole store is Confidential. (V)
- **Instead.** Tag at the source, always. Run the name hints on every table read, and the sample check when a source is first read. An ontology then refines the tags. An override keeps today's rule: a reason and a standing warning.
- **Why.** The brief asks for automatic tagging. A safe default shouldn't depend on an optional step in an Advanced group.

### F3. A forced re-run still reuses kept artifacts
**Area** Reuse · **Impact** M · **Cost** L · **Risk** Low.

- **Now.** `UseCache = false` and Run this step bypass the step cache only (`WorkflowRunner.cs:840-863`). `ScopedArtifactStore.TryGetAsync` has no such switch (`src/NeuRail.Engine/ScopedArtifactStore.cs:17-27`). A re-run of Extract, Repeat Until's judge, notes or narration returns the kept answers. The ways round are Regenerate on one guess, deleting one artifact, or clearing the project's artifacts (`ArtifactEndpoints.cs:30`, `:36`). (V)
- **Instead.** One refresh switch with a scope (this step, this step and after, everything) that the artifact store honours too.
- **Why.** The brief asks that users can force a refresh. "I pressed re-run and nothing changed" is the failure that makes people distrust a cache.

### F4. Database error text reaches the user unchanged
**Area** Data protection · **Impact** M · **Cost** L · **Risk** Low. Keep the full text in the server log under a reference id, so queries can still be debugged.

- **Now.** `SqliteException.Message` and `SqlException.Message` go into the failure message, then into run events and stored history (`DataTableSource.cs:302`, `:336`). (V) A conversion error can quote a masked value, for example `CAST(ssn AS int)` on SQL Server. (I)
- **Instead.** A generic message with a reference id.
- **Why.** Column masking is undone by one error message.

### F5. Small leaks and limits: export, logger, rate limit
**Area** Security · **Impact** M · **Cost** L · **Risk** Low.

- **Export.** Export writes property values as stored and isn't audited (`ProjectTransferEndpoints.cs:67-84`). (V) A key typed straight into a property, in place of an `$api:` reference, would leave in the file. (I) Scan exported values with the existing secret patterns (`SecretText`), warn or block, and audit the export.
- **Logger.** Widgets get the host's logger (`WorkflowRunner.cs:726`). (V) Give them a redacting logger scoped to the run.
- **Rate limit.** Limits are per client address (`NeuRailHost.cs:166-167`). (V) Behind a proxy every user shares one bucket. Partition by user, then by workspace.
- **Why.** Each is a small gap beside a stronger control: the vaults, output redaction, the rate limiter.

### F6. Finding a widget
**Area** UX · **Impact** M · **Cost** L · **Risk** Low. Names are your call (section 5).

- **Now.** The panel matches one substring against name, category and description (`WidgetPanel.razor.cs:60-76`). `[Widget]` has no keywords. Category order comes from the colour dictionary, which puts Flow, the home of Start, tenth of eleven (`CategoryColors.cs:13-23`). Expert-only widgets are a hard-coded list (`WidgetPanel.razor.cs:20`). Inputs, Logic and Numbers hold one widget each. (V)
- **Instead.** `Keywords` on `[Widget]` and the descriptor ("csv, sql, database, table" for Data Table; not "excel", which it doesn't read, see F15). Token search ranked by name, then keyword, then description. Category order and an audience (Designer or Expert) from metadata. Fewer categories, named by task, in the order a flow is built. Rank the picker that opens when a link is dropped on the canvas.
- **Why.** A business user searches for "excel" or "ai", not for "Loaders" or "LLM".

### F7. Loops are refused, but the refusal doesn't show where
**Area** UX · **Impact** L · **Cost** L · **Risk** Low.

- **Now.** A loop can't normally reach the canvas. The editor refuses a link that would close one and names the two widgets (`EditorModel.cs:341`). Import refuses a file with a cycle: FCH4005 is an error, and errors block (`ProjectTransferEndpoints.cs:204`). The report gives the route as widget ids, attached to one link (`WorkflowAnalysis.cs:446-450`). Deliberate loops are frames (For Each, Repeat Until) with a round cap. One door stays open: a template's Use lets widget errors through (`TemplateEndpoints.cs:164`). A cycle that gets in that way doesn't show on the cards, because cards show the browser's own checks (`NodeCard.razor.cs:88`). (V)
- **Instead.** When a link is refused, light up the route it would close and say how to repeat steps on purpose. When a cycle does get in, mark every widget and link on its route and keep them in error until fixed. Name widgets by their labels on the canvas.
- **Why.** The brief asks for a clear message that shows where. Prevention already does most of the work. The route is computed. Only the display is missing.
- **Pushback.** The brief treats any loop as an error. Keep frames. Bounded, visible loops are needed: Repeat Until with a judge is the basic agent pattern.

### F8. One output per widget
**Area** Widgets · **Impact** M · **Cost** L · **Risk** Low.

- **Now.** 9 of 27 widgets have more than one output. They fall into three kinds. (V)
  - Flow exits: If / Else (Yes, No), For Each (Item, Results), Repeat Until (Item, Final result, Rounds).
  - Views of one result: Data Table (Table, Source), Data Source (Documents, Knowledge).
  - File families: Document Writer (Word, PDF, Markdown), Presentation (Deck, Deck file, Handout), Doodle Video (Video, Captions, Render plan), Audio Narration (Audio, Transcript, Transcript file).
- **Weighing.** One output is simpler to explain and composes like a function. But a branch needs two exits, and forcing file families into one port needs a bundle type and nine migrations for no gain the user can see.
- **Instead.** "One result per step, with several exits or facets." Two rules for new widgets: extra ports are either flow exits or facets of the same result, never unrelated values; the first output is the primary one. Add a bundle data type so a reusable workflow can return several named things through its one designated output. Strict "exactly one output" applies at the reusable-workflow boundary only (F22).
- **Why.** The engine already treats the step as the unit for cache, label and lineage. The rule needs no migration and keeps the simple picture: one step, one result.
- **Decided (owner, 2026-12-20).** "Yes there can be widgets like if-else, loops with multiple outputs. Generally not the last widget." Flow exits stay, and a workflow's result comes from one output. That fits End, and the one designated output of a reusable workflow (F22). My reading, to confirm: "generally" leaves room for the file families, which often come last, so they keep their outputs and no migration follows. For new widgets: one that is meant to end a workflow has one primary output.
- **Added (owner, 2026-12-24).** Workflows as widgets are out of the plan (DEC-135). The bundle data type and the strict one output at a reusable workflow's boundary wait with them; several outputs for flow widgets stand (DEC-102).

### F9. The docs are accurate and too dense to load cheaply
**Area** Cost of AI-assisted work · **Impact** M · **Cost** L · **Risk** Low. Moving decisions changes links in code comments (`DEC-nnn` ids stay the same).

- **Now.** `CLAUDE.md` is 89 lines with a read-on-demand table, which is good. `DECISIONS.md` is 126 KB in 144 lines: one paragraph-long row per decision. `ARCHITECTURE.md` is 86 KB, `SECURITY.md` 69 KB, `WIDGET_GUIDE.md` 49 KB. Loading the four costs about 330 KB. 30 source files outside migrations pass 400 lines. (V)
- **Instead.** One file per decision under `docs/decisions/`, with a one-line index (id, title, status, area). `ARCHITECTURE.md` as a short map, with a note per project next to its code: purpose, entry points, invariants, what not to do, tests to run. A size flag in `scripts/check.cs` for files over 400 lines. The widget SDK reference generated from the XML docs.
- **Why.** A model that needs one decision shouldn't read the whole log. The content is good. Only the shape is expensive.

### F10. Capability context: brokers in place of services and secrets
**Area** Security, widget architecture · **Impact** H · **Cost** M · **Risk** A breaking Core change: one decision entry, and every widget migrated in the same change.

- **Now.**
  - `IWidgetContext` has 16 members. Nine are default interface members, and the file cites five decisions (DEC-070 to DEC-099). One member is the service locator. (V)
  - **Keys.** A `$api:` reference in a `SendsToServer` property is replaced by the key's plain value before the widget runs (`RunReferences.cs:147-190`). The host binding is checked against the property the widget declares as its target. `IWidgetHttp.SendAsync` checks only the outbound guard (`WidgetHttpClient.cs:28-75`), so the widget can send the key to any public host. Output redaction covers `string` values only (`StepReport.cs:88-101`). Tables, documents and files pass. (V)
  - **Labels.** See F11.
- **Instead.** Replace `Services` with a small, closed set of brokers. A sketch:

  ```csharp
  public interface IWidgetContext
  {
      RunInfo Run { get; }
      IWidgetIo Io { get; }              // Get, GetAll, GetNamed, Set, Publish
      IModels Models { get; }            // ask a model: label-checked, memoized, metered
      IHttp Http { get; }                // takes $api: handles; the broker adds the key
      IStores Stores { get; }
      ITables Tables { get; }
      ITools Tools { get; }
      IArtifactStore Artifacts { get; }
      IDiagnostics Diagnostics { get; }  // trace, issues, checkpoints
  }
  ```

  - A widget declares what it uses (`[Uses(Capability.Models)]`). The descriptor carries it, the card and the install screen show it, and an administrator grants it.
  - Each broker takes the workspace and the run from the engine, never from the caller.
  - Secrets stay on the broker's side. The widget passes `$api:Name` as a handle. The HTTP broker puts the value into the request, for the bound host only.
  - Brokers count usage, apply quotas and write audit rows.
  - Labels are set by brokers and the engine: an output's label is the highest of its inputs and reads. Widget code can't lower one unless it holds a granted "declassify" capability.
- **Why.** "Security can't be bypassed" is a property of what the widget is handed. The same closed interface lets a widget run out of process later (F18) with no change to its code. Break `IWidgetContext` once, now, while every widget lives in this repository.

### F11. Sensitivity should decide which models and hosts see a value
**Area** Data protection · **Impact** H · **Cost** M · **Risk** Strict defaults cost answer quality on local hardware (trade-off T3).

- **Now.**
  - FCH5009 is a check before the run. It works from store labels and the editor kind of each property (`RunGuards.ConfidentialAsync`, `RunGuards.cs:257`), and the Web project calls it (`RunChecks.cs:55`). (V)
  - During the run the engine works out a label per step, but nothing that sends data out reads it: `StepServices.cs` has no label code. (V)
  - Column labels mask values only where a consumer calls the shared helper `SensitivityHints.CellText`. There are five such places (`TableToTextConverter.cs:64`, `ForEachWidget.cs:79`, `ChartData.cs:129`, `SpreadsheetWriterWidget.cs:152`, `DocumentPlan.cs:156`). A consumer that forgets shows the value. (V)
  - Masking is the same for every viewer: `src` has no right to see unmasked values. (V)
  - A label isn't raised by a database read, a search of indexed documents, a run input or a variable. (I: from the security review; I verified that `UpstreamLabel` reads links only, `WorkflowRunner.cs:736-738`.)
- **Instead.** Yes to the brief's question: let the label limit the model. One policy per workspace, enforced by the brokers at the moment of sending:

  | Label | Local model | Approved cloud model | Other cloud model or host |
  |---|---|---|---|
  | Public | as is | as is | as is |
  | Internal | as is | as is | refused |
  | Confidential | as is | masked, or as is when an administrator approved that credential for Confidential data | refused |

  Approving a cloud credential for Confidential data is audited and keeps a visible warning, like a lowered label. The same policy covers HTTP, tools and writes to a store with a lower label. Once roles exist (F19), masking on screen is decided per viewer.
- **Why.** The decision moves from "every consumer remembers to mask" to one place. The user is told why a step was refused and which model would be allowed.
- **Limit.** Free text in documents carries personal data that no column label catches. Keep document text at its store's label.

### F12. The audit trail misses the workflow lifecycle
**Area** Audit · **Impact** H · **Cost** M · **Risk** Privacy: audit rows should hold ids, hashes, labels and sizes, never prompts or data.

- **Now.** 51 event types cover sign-in, credentials, keys, stores, tools, ontologies, artifacts, deletes and imports (`AuditEventTypes.cs`). Not recorded: project created, workflow saved, export, run started or finished. `Project`, `ProjectWorkflow` and `RunRecord` have no user column. Ontologies do (`OntologyRecord.UpdatedBy`). A run record is written only when the event stream ends (`RunHistory.cs:55-58`) and is deleted when the workspace passes its run cap (`:88-93`). `AuditEvents` has no workspace filter (`NeuRailDbContext.cs:364-368`), is an ordinary table, and nothing reads it: its only use is `AuditLog.WriteAsync`. (V)
- **Instead.**
  - An actor and a trigger on every run, written when it starts: who or which service identity, the workflow version hash, the privileges in force. Add the models and outside hosts used and the highest label touched when it ends.
  - Created-by and updated-by on projects and workflows. Events for create, save, publish, export and run.
  - An append-only audit store behind an interface with no update or delete, with optional forwarding to the client's log system.
  - A viewer per workspace, with export.
  - Audit rows follow their own retention rule. The replayable run events may still be pruned.
- **Why.** "Who created, edited, published and ran each workflow, when, and with what privileges" can't be answered today.
- **First step.** The columns and five events are small and can ship alone.

### F13. One issue model from the engine to the field
**Area** UX · **Impact** H · **Cost** M · **Risk** Medium. It touches Core validation, the editor model and every property editor. Do it rule by rule.

- **Now.** The server has a good model in `ValidationIssue`. Around it:
  - The browser's own checks return plain strings with other wording and no code (`EditorModel.Checks.cs:25-77`). "X is required." in the browser is FCH3004 `"X" is required.` plus a recommendation on the server.
  - The 19 widget `Validate()` overrides run on the server only, and cards show only the browser's strings (`NodeCard.razor.cs:88`). "Assistant or connection, not both" appears only after Check or a run.
  - A path is cut down to the widget id (`RunChecks.cs:117`), so the property is lost. Issues of a refused run lose the widget too (`RunMonitor.cs:387`).
  - 89 `WidgetException` throws carry no code, and the client invents `"failed"` (`RunMonitor.cs:243`).
  - The terminal prints the message and drops the recommendation, and logs an error-level issue at Info (`RunMonitor.cs:245`, `:273`).
  - Property editors have an error state and no warning state (`Editor/Properties/*.razor`). Before a run the terminal says "Not running." (`LiveTerminal.razor.cs:76`). (V)
- **Instead.**
  1. One record everywhere: code, severity, message, recommendation, and a structured target (the widget, then a property, port, link or frame).
  2. One implementation of each rule. Rules that need only descriptors (required, range, reference syntax, link types, cycles) move to Core, which the browser already references. Both sides then run the same code and say the same words.
  3. Most widget rules become declarative and travel in the descriptor (`RequiredUnless`, `OneOf`, `MaxLength`, `Extensions`), so they show while typing. The rest come from a debounced server check that runs as the user edits.
  4. The same three levels on every surface (card badge, port, field, Issues tab, terminal line). Error: not allowed, the run is blocked. Warning: likely an unexpected result. Info: advice. Add the warning state to property editors.
  5. Failures carry a code. A suggestion can carry a structured fix ("set property X of widget Y to Z") that the terminal and the card offer as one click.
  6. The live check feeds the terminal, so it becomes the console while designing too.
- **Why.** The brief asks for this consistency, and the server half already exists. Codes with parameters also make translation possible later. Keep setting keys such as `Flowchemy:Limits:MaxWidgetsPerRun` out of messages for business users (`RunChecks.cs:78`).

### F14. Reuse: two mechanisms, one of them lost on restart
**Area** Reuse · **Impact** H · **Cost** M · **Risk** A stale result if a key misses an input. The automatic stamp and *Why did this run?* are the guards.

- **Now.**
  - The step cache is in memory: one instance per host (`EngineServiceCollectionExtensions.cs:23`), 500 entries, 30 minutes, gone on restart (`StepCache.cs`, `EngineOptions.cs:22-25`).
  - The artifact store is persistent, but each widget writes its own key and lookup (38 call sites in 17 files) and bumps version constants by hand.
  - Whether a step may be cached is worked out from editor kinds and data types (`WorkflowRunner.cs:906-910`). Any database read or Knowledge input rules it out (`StepReads.cs:34-40`, `:92`), so every Chat step and every database-backed Data Table runs again.
  - A change to a widget's code invalidates nothing unless someone bumps `[Widget(Version)]`. (V)
  - The model is in the key by name, so a re-pulled Ollama tag is reused. (I)
- **Instead.**
  - One content-addressed memo per project, kept in the workspace the artifact store already has.
  - Key: widget type, logic stamp, properties, input hashes, what the brokers saw (file hashes, model id and digest, prompt hash, query and freshness token), and the run mode.
  - The logic stamp is automatic: the widget package's version and content hash. New code never serves old results.
  - The model broker memoizes model calls, so widgets stop hand-writing keys.
  - Each database source gets a freshness rule the user picks: always re-read, reuse for N minutes, or reuse until the source's change token moves.
  - Every data type declares a serializer and a size. Today the output quota measures four types and counts the rest as zero (`RunWidgetContext.cs:298-305`). (V)
- **Why.** The brief lists four causes of invalidation. Two of them, widget logic and model identity, depend today on someone remembering. Kept results are also the largest run-cost saving on a single GPU.

### F15. Database sources need one engine abstraction
> **First half built (Iteration 5, M18, 2026-12-22; DEC-128, DEC-129):** SQLite and SQL Server are one class each on `DatabaseEngine`, and Data Table reads Excel sheets. PostgreSQL, graph sources and the use of the change token are open (M57). "Now" below is the state before.

**Area** Data sources · **Impact** H · **Cost** M · **Risk** Regression in the two working engines. The QueryGuard tests are the safety net.

- **Now.** `IQueryDialect` is the only per-engine interface. The rest branches on the engine's name: the two engines are named 66 times in 13 files, mostly in `DataTableSource` and `DatabaseCredentialKind` (one example is the `engine switch` at `DataTableSource.cs:372`). Data Table reads CSV and TSV (`DataTableSource.cs:50`), SQLite and SQL Server. Excel is read by the ontology introspector (`OntologyIntrospectors.cs:177`) and by Presentation's slide data, and not by Data Table. There is nothing for PostgreSQL, Snowflake, Oracle, Neo4j or Cypher. (V)
- **Instead.** `IDatabaseEngine`: id, credential fields and validation, open read-only, quote, dialect, introspect, change token. One class per engine, registered like credential kinds. Move SQLite and SQL Server onto it, then add PostgreSQL to prove it. Graph sources get a sibling contract that shares the guard and the labels.
- **Why.** The brief names six kinds of source. Each new one edits four classes today, and the rule of two is already met.

### F16. No workflow versions, so nothing to publish
**Area** Engine, audit · **Impact** H · **Cost** M · **Risk** Medium. Storage grows; keep versions by content hash and prune unreferenced drafts.

- **Now.** A stored workflow is one row, overwritten on save. `Version` is a concurrency counter (`ProjectWorkflow.cs`). A run executes the document the editor sends, saved or not (`RunEndpoints.cs:64`). No code path publishes a workflow. (V)
- **Instead.** Each save that matters makes an immutable version with a content hash. Publishing promotes a version to a release. A release has a service identity and a recorded grant: the credentials, stores, tools and models it may use. Unattended runs use releases only.
- **Recommendation on publishing.** A versioned release inside the client-hosted server first. A lean runtime second, from the same worker as F17. A signed release bundle (the version, pinned widget packages, the grant) moves between a design server and a production server, including air-gapped ones. "Deploy the server" alone doesn't freeze what runs or record who released it.
- **Owner's answer (2026-12-20).** A user upgrades a workflow to the latest version, or chooses not to, "like .Net SDK, framework version" (F25, D18). A release therefore pins the widget versions it was published with, the way a .NET project pins its target framework. Where a published workflow runs wasn't part of the answer, so the recommendation above stands.
- **Why.** One mechanism serves publishing, audit ("which version ran"), rollback and workflows as widgets (F22).

### F17. Runs die with the HTTP request
**Area** Engine · **Impact** H · **Cost** H · **Risk** High. This is the largest structural change. Split the runner first (F23).

- **Now.** `POST …/runs` executes inside the request, and `RequestAborted` cancels the run (`RunEndpoints.cs:134`). The runner is scoped to the request (`EngineServiceCollectionExtensions.cs:24`). `RunSource` has Schedule, Trigger, Api, Template and Nested (`RunModes.cs:6-24`); only Editor is used. The only hosted service sends account email. (V)
- **Instead.**
  - A run is a job. The request is saved (who, which version, inputs, trigger, privileges), queued, and executed by a worker.
  - Events are appended to a run log. Clients subscribe and can reconnect.
  - Closing the page no longer cancels. Cancel, pause and step are commands on the run.
  - Editor runs, schedules, API calls and nested runs share the path.
  - The worker hosts the engine, which depends on Core only, so it can later ship as a lean runtime.
- **Why.** It is the prerequisite for publishing, schedules, API runs, workflows as widgets, background ontology work and hosted workers. A ten-minute video render shouldn't end when a browser tab closes.

### F18. No sandbox for untrusted widgets or tools
**Area** Security · **Impact** H · **Cost** H · **Risk** High: latency per step, a narrower API for sandboxed widgets, and a container dependency on servers.

- **Now.**
  - **Widgets.** Isolation is `WidgetIsolationAnalyzer`, a deny-list of types checked in the author's own build (`WidgetIsolationAnalyzer.cs:53-131`). It skips assemblies that define no widget (`:148`) and doesn't ban reflection by name. The host never checks a compiled assembly. Only the built-in assembly is loaded (`NeuRailHost.cs:75`). There is no package loader. (V)
  - **Tools.** A child process with a clean environment, its own folder, and time and output limits. The network is cut on Linux (`unshare --user --map-root-user --net`) and macOS (`(allow default)(deny network*)`), not on Windows. The file system and the account are the server's, so a script can read the database, the key ring and every workspace's artifacts. `PATH` is inherited. PowerShell runs with `-ExecutionPolicy Bypass` (`ToolProcess.cs:49`, `:83-89`, `:101`). Defining a tool is administrator-only (`ToolEndpoints.cs:38-42`), which is the right rule while this holds. (V)
  - **Time limits.** The step timeout is a cancellation token that a widget may ignore (`WorkflowRunner.cs:973-979`). (V) Widget constructors, `Validate()`, migrations and converters also run on import and Check with no limit. (I)
- **Instead.** One sandbox host for both kinds of untrusted code.
  - A worker process per run in an operating-system sandbox: no network, a read-only root, a scratch folder, no data mount, its own account, limits on CPU, memory, processes and time, and a hard kill.
  - The only way out is the broker protocol of F10 over a pipe. Files are passed in one by one. Keys stay with the HTTP broker.
  - Trust tiers: built-in widgets in process. Signed, reviewed packages in process only where an administrator allows it, and never in the hosted product. Everything else in the sandbox.
  - Server and hosted mode fail closed: no sandbox, no untrusted code. A single-user laptop keeps today's weaker mode, labelled as such.
  - Community packages are scanned and signature-checked at install. The analyzer stays as lint for authors.
  - Once tools are sandboxed, advanced users can write them under a "tool author" right. Until then they stay administrator-only, and off in any install with more than one user.
- **Why.** .NET has no in-process sandbox, as the docs say. The rest of the security goal rests on this.
- **Decided (owner, 2026-12-20): each customer has its own hosted install.** What follows, in my view:
  - The install is the wall between customers, so it has to be a real one: its own container or virtual machine, volume and key ring, and no secret of the hosting provider inside it.
  - A tool then reaches one customer's data at most. Hosting no longer waits for this sandbox.
  - Community widgets, and tools written by anyone but an administrator, still wait for it.
- **Option to check later.** WebAssembly (WASI) would give a lighter sandbox on every system. Support for .NET, and for Python with native packages, was still experimental when I last knew it. (I: verify before deciding.)

### F19. Tenancy has one wall; identity has no roles
**Area** Security, hosted version · **Impact** H · **Cost** H · **Risk** High: every endpoint gains a permission check. The data split is withdrawn (see Decided, below).

- **Now.**
  - First-run setup is the only place a user or a workspace is created: one workspace, one account, administrator (`SetupService.cs:38-42`).
  - Workspace isolation is an EF query filter and a save guard, in one SQLite file.
  - There is one Data Protection key ring, kept as plain files under `<data>/keys` (`NeuRailHost.cs:100`). Vault purposes are per kind of secret, with no workspace in them (`SecretVault.cs:25`).
  - Folder stores resolve inside server-wide roots. The default root is `<data>/documents` for everyone (`DocumentStoreRoots.cs:35`).
  - The step cache has one size for all workspaces. Authorization is "signed in" plus one Administrator policy (`NeuRailHost.cs:146-147`). (V)
- **Instead.**
  - A workspace is a self-contained data root: its own database (a file or a schema), artifact folder, key purpose or key, document roots, caches and quotas. A small control database holds accounts and memberships.
  - Members and roles per workspace. A suggestion: Owner, Builder, Operator, Viewer. Separate rights on top: see unmasked sensitive data, lower a label, publish, manage credentials, install packages, write tools.
  - The person who operates the install is a different role from a workspace's administrator.
  - Single sign-on (OIDC) for client deployments. (I: local accounts only today.)
- **Why.** One filter is one bug away from a leak between tenants. A data root per workspace also gives backup, export and deletion per tenant. The single-user install stays what it is: one workspace, one folder.
- **Decided (owner, 2026-12-20): each customer has its own hosted install.** What follows, in my view:
  - The data root per workspace and the control database are withdrawn. The install separates one customer's database, key ring, folders and caches from another's.
  - Workspaces inside an install belong to one customer and keep today's filter. A customer who needs a hard wall between two groups runs two installs.
  - Members, roles, the separate rights and single sign-on stay. They are the remaining half of this finding.
  - One rule to add: the hosting provider's operator has no account inside a customer's install.

### F20. No agents, no parallel steps, no Claude provider
**Area** Models and agents · **Impact** H · **Cost** H (the provider alone is M) · **Risk** Agents with tools raise the stakes of prompt injection. Label-aware sinks (F11) are the defence against a document that tells an agent to send data out.

- **Now.**
  - Providers: Echo, Ollama, OpenAI-compatible. No match for Anthropic or Claude in `src`.
  - No tool calling and no agent loop: no `AIFunction`, no `ChatOptions.Tools`.
  - Steps run one at a time (`foreach (var widget in order)`, `WorkflowRunner.cs:148`), and frame items one at a time (`:410`). `RunState` holds plain dictionaries and sets, so it isn't safe to share between parallel steps.
  - No Ollama setting for keep-alive or context length.
  - Five places besides `ModelWidgetBase` build their own model options. The three in widgets set their own temperature and token limit in place of the assistant's (`RepeatJudge.cs:95`, `ScriptRewriter.cs:82`, `NotesWriter.cs:163`). (V)
- **Instead.**
  - A model broker (part of F10): one place that resolves the assistant, applies its settings, enforces the label policy, memoizes, and counts tokens and cost.
  - A Claude provider behind `IChatClient`, after a licence check on the package.
  - An Agent widget: a bounded tool-calling loop. Its tools are other brokers and sandboxed tools, from an allow-list, with a step budget and a spend budget, and approval for anything with a side effect. A lead with helpers is a frame the lead owns, so the canvas shows who did what.
  - A scheduler that runs ready steps in parallel under resource classes. "Local GPU" has one slot. Each cloud provider has N. Ready steps that use the loaded local model go first, so a 16 to 32 GB card doesn't reload models between steps. Warn when a workflow's local models can't fit together.
- **Why.** Goal 6 needs all four. The hardware limit makes the scheduler part of the design, not an optimization for later.

### F21. Ontology: on demand, optional, two-way diff
**Area** Ontology · **Impact** H · **Cost** H · **Risk** High. It replaces part of DEC-069. Background reads must touch catalogs only, be rate-limited, and sample values only with consent.

- **Now.**
  - An ontology is a named workspace document with a suggested baseline beside it.
  - Suggestions are built only when the `refresh-suggestions` endpoint is called (`OntologyEndpoints.Checks.cs:47-105`). There is no background job and no schema fingerprint.
  - The user's document is filled from the suggestion only while it has no classes. After that it is never updated. The diff is two-way, document against the current suggestion (`OntologyDiff.cs:84`), so "you edited X and the source changed X" isn't detected.
  - Data Map loads the named ontology and passes it on. It doesn't read its Tables input at run time (`DataMapWidget.cs:50-60`). Joins are left to the model, by instruction (`ChatWidget.cs:258`). (V)
- **Instead.** My recommendation on the open question: store per source, show per table, share maps on top.
  1. **Generated layer.** One description per source object: a credential with a table or view, a store with a file, or the shape of a query's result. It is made in the background on first use and again when the schema fingerprint changes. Types and sensitivity tags are inferred. Nobody edits it by hand.
  2. **Edit layer.** The user's changes as a patch keyed by stable source and column ids: names, descriptions, confirmed or hidden, sensitivity overrides with a reason. Regeneration can't overwrite it. Conflicts come from a three-way compare (old generated, new generated, the patch) and are flagged for the user.
  3. **Map layer.** A named workspace document that relates sources: links and business names. This is today's ontology, and the Data Map widget picks one.
  - Every Data Table then shows its ontology (layers 1 and 2) with no setup. A sensitivity decision made once applies wherever that source is used.
  - Advanced YAML or JSON editing stays. The editor shows the merged document, and a save stores the difference as patch entries, checked by the existing rules.
  - Data Map should also output joined data: deterministic joins on confirmed links, such as the employee row with its photo as a file link. The map still goes to models as context.
- **Why.** An ontology per widget would let five copies of one table disagree about whether a column is sensitive. A shared document that the user must name and attach is too much ceremony for the automatic case.
- **Decided (owner, 2026-12-20).** Every Data Table has its ontology. It is generated automatically, so a non-technical user never has to see it. An advanced user may edit it within standards and rules that NeuRail validates at design time. A Data Map combines tables and explains how they relate. The ontology is progressive.
  - This matches layers 1 to 3 as the user sees them. One point is left for the design: two Data Tables on the same source should share their sensitivity tags, so that one can't show what the other masks. Names and descriptions may differ per table.
  - "Progressive" is the owner's word and new here. The brief's nearest line is "start simple and grow over time". My reading, to confirm: the ontology grows in stages, and each stage works without the next.
    1. Columns, types and sensitivity tags, from names and sample values, on the first read.
    2. Keys, relationships and suggested business names, in the background.
    3. What a user confirms or corrects.
    4. Links to other tables, when a Data Map combines them.
  - A run never waits for a later stage. Stage 1 is F2, planned for Iteration 4.
- **Added (owner, 2026-12-21): the graph editor.** The ontology is seen and edited as a graph of circles and arrows with a side panel, and the model learns what the picture needs: a thing made from a column, several things on one table, worded links, a thing linked to itself (DEC-124, DEC-125). It comes before the layers, as M18.1 to M18.4 (DEC-126), and is built to meet them:
  - The screen edits a document it is given. The edit layer changes how a save is stored, not the screen.
  - Things made from columns, wordings and the picture's layout belong to the map layer.
  - Its suggestions from values (an ID, a thing from a column, a link) are stage 2 and 3 material, found when the user presses Check on data. The background stages run the same detectors.
  - A Data Table's own ontology is drawn by the same component: one circle and its panel.

### F22. Workflows as widgets
> **Out of the plan (owner, 2026-12-24; DEC-135):** no milestone builds this. Its two milestones left the roadmap, and the owner comes back to it if it is needed. What follows is where a later design starts.

**Area** Widgets · **Impact** H · **Cost** H · **Risk** High. It needs F16 and F17 first.

- **Now.** Not built. The roadmap plans Start inputs and End results as ports. The artifact design already separates where an artifact is defined from where it was called (`docs/superpowers/specs/2026-12-19-artifact-workspace-design.md` §13).
- **Instead.** A Workflow widget that follows the Composite pattern:
  - It holds a reference to an immutable version of another workflow, pinned by hash.
  - Its inputs are an explicit interface. The editor proposes it from the unconnected inputs, then saves it.
  - Its output is the one designated output widget.
  - An export bundles the pinned version, so the file stays self-contained.
  - When the source has a newer version, the widget says so, shows what changed in the interface, and the user decides.
  - A depth cap, and a cycle check across workflows.
- **Against the brief.** The brief embeds a copy. A pinned reference gives the same stability and portability, and one place for artifacts and corrections. The brief takes "all unconnected inputs" as the inputs. As a live rule, linking something inside would change the interface of every caller by accident.
- **Why.** Reuse lets a business user build on a colleague's work without copying it. A pinned version keeps each caller stable until its owner chooses to update, which is what the brief wants from the copy.

### F23. `WorkflowRunner` is one 1,269-line class
**Area** Engine · **Impact** M · **Cost** M · **Risk** Medium. Well covered by tests, so a mechanical split is safe.

- **Now.** One class holds the run loop, skip and branch logic, the pause gate, the live channel, frames, Run this step, context creation, labels, cache preparation, artifact tracing and outcome building. (V) Iteration 3 split it once already (M12a, `180146b`), and it is this size again.
- **Instead.** `FrameRunner`, `StepExecutor` (prepare, memo, invoke), `StepLabels`, `ArtifactUses`. The runner keeps ordering and events. Steps return immutable results, with no shared mutable run state.
- **Why.** F14, F17 and F20 all edit this class. Small files are also the cheapest thing for a model to work on.

### F24. Media widgets are about half plumbing
**Area** Widgets · **Impact** M · **Cost** M · **Risk** Low.

- **Now.** The same "Sensitivity floor" property and floor expression sit in four widgets (`AudioNarrationWidget.cs:114`, `:320`; `DoodleVideoWidget.cs:107`, `:344`; `PresentationWidget.cs:98`, `:271`; `DataTableWidget.cs:75`, `:147`). (V) The widget review also found the same storyboard read, sample and draft branches in Audio Narration and Doodle Video, and estimated plumbing at about half of each media widget. (I: an estimate from reading.)
- **Instead.** The engine applies a declared floor. A `MediaWidgetBase` holds store, file name, voice, music and storyboard. `context.Memo(...)` covers keep-or-compute (F14). `Warn` and `Fail` helpers shorten issue reports. Extract and Repeat Until share one helper for corrections and stale guesses.
- **Why.** The rule of two is met three times over, and this is the template for the next media widget.

### F25. Serialization and widget versions
**Area** Widgets · **Impact** M · **Cost** M (the warning alone is L) · **Risk** Low.

- **Now.** Property values are stored as JSON and bound by one binder (`WidgetPropertyBinder`). A widget declares a `Version`. `IWidgetMigration` upgrades one version at a time and sees the whole workflow (`WidgetMigrations.cs`). Nothing checks for a node saved by a newer widget version than the server has: the only comparison is `node.Version < descriptor.Version` (`RunEndpoints.cs:174`). (V)
- **Now, upgrades (added 2026-12-20).** An upgrade is automatic. Every read applies the migrations: opening a stored workflow (`WorkflowEndpoints.cs:41`), import (`ProjectSerializer.cs:59`), and Check and a run (`RunEndpoints.cs:204`). Import reports each upgrade (FCH3005). Opening doesn't: the read's issues aren't returned (`WorkflowEndpoints.cs:42-43`). Check says that a newer version exists, not what changes (`StepInspector.razor.cs:224-227`). The catalog holds one descriptor per widget type, and a duplicate type id fails at startup (`WidgetCatalog.cs:11-16`), so an older node can't run as it was. (V)
- **Pushback.** The brief says each widget defines how its state is serialized. I would keep the single declarative binder. A serializer per widget brings format code back into widgets and files that differ by author. What a widget should own is its schema version and its migrations.
- **Instead.** Small declarative migration steps (rename a property, rename a port, set a default, drop a property), so most upgrades are three lines. A "saved by a newer version" warning. One fixture file per version bump, imported in a test.
- **Why.** One binder keeps every file readable by every server and keeps format code out of widgets. The gaps are in upgrading, so the work goes there.
- **Decided (owner, 2026-12-20).** The user upgrades a workflow to the latest version, with automated upgrades and with conflicts explained for the user to fix. The user may also choose not to upgrade: "Think it to be like .Net SDK, framework version". What follows, in my view:
  - It changes today's rule (DEC-099), where the server upgrades on every read and reports it afterwards, or not at all.
  - Upgrade becomes an action: a preview of what each migration changes, the conflicts with advice, and nothing saved until the user accepts.
  - Not upgrading has a price: the older widget version must stay runnable, and today it can't. The .NET answer is a support window (T13, D18).
  - Compatible changes (a new property with a default, a fix) need no choice, like a .NET servicing update. Only a breaking change makes a new widget version.

### F26. Overlapping widgets; widget names hard-coded in the client
**Area** Widgets, UX · **Impact** M · **Cost** M · **Risk** Low. Each merge needs a migration.

- **Merge.** Prompt Template and Brief share a base, and Brief adds only Versions (`BriefWidget.cs`). Text Output and End both publish their input and do nothing else. Document Loader is already Expert-only and can become a mode of Data Source. (V; the Data Source merge is the widget review's suggestion.)
- **Keep apart.** Chat and LLM Chat: a merge would put six optional inputs on the simple one. (2026-12-25: neither stays; an Agent, a Hub and outputs take over, DEC-163.) Doodle Video and Audio Narration: share a base instead. The two writers.
- **Client knowledge of specific widgets.** `"flowchemy.chat"` (`StepInspector.razor.cs:299`), the Expert-only list (`WidgetPanel.razor.cs:20`), `"answer"` and `"chart"` (`RunMonitor.cs:275`, `:280`), `"table"` (`ArtifactsView.razor.cs:290`). (V) Move these to descriptor metadata and a result-viewer registry like the property editor registry, so a community widget gets the same treatment.
- **Why.** Fewer near-twins make the panel easier to scan. Metadata in place of hard-coded ids lets a widget from outside behave like a built-in one.

### F27. Tokens are estimated and counted; nothing caps them
**Area** Cost to run · **Impact** M · **Cost** M · **Risk** Low.

- **Now.** Check estimates model calls, calls that leave the machine, and tokens (`src/NeuRail.Web/Runs/CostEstimator.cs`). `UsageCounter` sums the tokens each provider reports per step (`StepServices.cs:103`). Prices are left out on purpose (owner, 2026-12-13, in the estimator's doc comment). No budget stops a run. (V)
- **Instead.** Budgets in tokens and calls, per run and per workspace, enforced by the model broker. They need no prices. An optional price per model that an administrator sets, for those who want money shown. Advice when a large model does a small job, such as a yes-or-no judgement.
- **Why.** Agents and loops (F20) can spend without limit. A hosted install needs a cap per customer before it needs a price list.

### F28. Core is the SDK and several domains at once
**Area** Widgets, cost · **Impact** M · **Cost** H · **Risk** Medium: many public types move.

- **Now.** Core has 208 files: the widget SDK, plus ontology, storyboards, rendering and doodle, speech, video and deck contracts. (V)
- **Instead.** A `NeuRail.Sdk` with what a widget author needs, and contract packs for Media and Ontology.
- **Why.** A smaller surface for untrusted authors and for a model's context. It isn't worth doing alone. Do it when the out-of-process SDK is cut (F18), because that boundary forces a small, serializable contract anyway.

### F29. Legacy Flowchemy names
**Area** Cost · **Impact** L · **Cost** M · **Risk** Compatibility with old files and settings.

- **Now.** Kept on purpose (DEC-061): configuration keys, type ids, the issue-code prefix, the file extension, cookie names. They reach users in advice text (`RunChecks.cs:78`). (V)
- **Instead.** From scratch, one name. Now: accept both names on read and write the new one at the next `formatVersion` bump.
- **Why.** Two names cost every new reader, human or model, a moment of doubt. The fix is cheap when the format changes anyway, and not worth a format change by itself.

### Also worth raising

- **A hostile-widget test suite.** A test widget in `NeuRail.TestKit` that tries each escape (resolve the DbContext, read a key, reach another workspace's artifacts, ignore the timeout). Each claim in `docs/SECURITY.md` gets a test that proves it. Today the suite would fail on F1, which is the point.
- **Package supply chain.** Signing, a licence check and a dependency list at install, for community widgets.
- **Data lifecycle.** Backup, export and deletion on request. With one install per customer (decided 2026-12-20), each is an operation on that install's volume. For one workspace inside an install they remain database work.
- **Operations.** Optional OpenTelemetry traces for runs, off by default, for clients who operate NeuRail in production.

## 4. Trade-offs

- **T1. Isolation against simple, fast widgets.** A sandbox adds latency and narrows the API. Resolve with tiers and one SDK: built-in widgets stay in process, untrusted code goes to the sandbox, and both see the same brokers.
- **T2. Isolation against local-first and cross-platform.** A strong sandbox needs containers. A laptop on Windows has none. Resolve by mode: servers and the hosted product fail closed; a single-user machine may run the weaker mode, and the UI says what is and isn't isolated.
- **T3. Data protection against answer quality and cost.** Local models on a 16 to 32 GB card are weaker than cloud models. Resolve with masking by default for cloud models, raw values for local ones, an audited list of approved cloud credentials, and a model choice per step.
- **T4. Reuse against data protection.** Kept results hold sensitive data at rest and outlive a change of rights. Resolve by keeping the label on every kept result, checking the viewer's rights on read, asking the source for its label again on reuse (the code does this for stores), and a retention rule per label.
- **T5. Reuse against correctness.** An automatic logic stamp invalidates more than a hand-bumped version, which costs runs. A stale result costs trust. Resolve in favour of correctness, and refine the stamp per widget later if the cost shows.
- **T6. One output against expressive widgets.** Resolve as F8: one result per step, several exits or facets, strict only at the reusable-workflow boundary.
- **T7. A stable copy against a shared definition.** Resolve as F22: a pinned reference to an immutable version, bundled on export, updated when the user says so.
- **T8. Automatic ontology against load on client databases and user control.** Resolve with catalog-only reads in the background, value sampling only with consent, and user edits kept as a patch that regeneration can't touch.
- **T9. Extend, don't modify, against fixing the context.** Golden rule 1 protects widget authors from churn. There are no outside authors yet. Break `IWidgetContext` once, now, and version the SDK from then on.
- **T10. The rule of two against trust boundaries.** The rule prevents speculative abstraction. Security seams are the exception: a broker is far cheaper to design in than to retrofit after community widgets exist.
- **T11. Audit detail against privacy.** Logs must trace an incident and must not become a second copy of the data. Resolve by logging ids, hashes, labels and sizes. Content stays in the workspace under its label, and reading it is itself audited.
- **T12. New widget families against platform depth.** Each new widget built on today's context is one more to migrate. Resolve by pausing new families until F10 and F17 land.
- **T13. The freedom not to upgrade against one code path (added 2026-12-20).** Each widget version that stays runnable is code to keep secure and tested. Resolve as .NET does: a stated support window, breaking changes only in a new widget version, and an upgrade assistant that makes moving cheap (F25, D18).

### Where I push back on the brief

- **Each widget defines its own serialization.** Keep one declarative binder; widgets own versions and migrations (F25).
- **Every widget has exactly one output.** One result with exits or facets; strict at the workflow boundary (F8). Decided on 2026-12-20: D7.
- **Any loop is an error.** Accidental cycles are errors; frames stay (F7).
- **The Workflow widget embeds a copy.** Pin a reference to an immutable version instead (F22).
- **Inputs are all unconnected inputs.** Use them to propose an explicit interface, then save it (F22).
- **Each DataTable gets its own ontology.** Per source in storage, per table on screen (F21). Decided on 2026-12-20: every Data Table has its ontology (D9). Sharing tags per source is left for the design.
- **Advanced users write Python tools.** Yes, once tools are sandboxed. Administrator-only until then (F18).
- **GoF patterns where they fit.** Five have concrete pain behind them (section 2). I would add no others.

## 5. Decisions for the owner

| # | Question | My recommendation |
|---|---|---|
| D1 | Which comes first: community widgets, or the hosted version? | **Hosting model decided (2026-12-20): one install per customer.** The order is still open. My recommendation now: the hosted version first, with built-in widgets only. It no longer waits for the sandbox or a data split. It needs Phase 0, members and roles, a key ring protected at rest, a provisioning service, and D4 settled, since a hosted install mostly uses cloud models. Community widgets last, after the sandbox. Before the answer I said: neither yet, the capability context and the run service first. |
| D2 | May `IWidgetContext` break now, with `Services` removed? | Yes, now, in one change with a decision entry. Every widget is in this repository today. |
| D3 | May columns be tagged sensitive with no ontology attached? It masks more by default. | Yes. Announce it in the release notes. **Follows from the ontology answer (2026-12-20):** every Data Table has an ontology, so tags can't depend on attaching one. Taken as yes in the Iteration 4 plan (its Q1). |
| D4 | Should the label limit which models see a value, and may an administrator approve a cloud credential for Confidential data? | Yes to both. Confidential goes to local models by default. An approval is audited and keeps a warning. |
| D5 | What must a server have before it runs untrusted code? | Linux containers. Without them, untrusted widgets and tools are refused in server and hosted mode. A single-user machine keeps the labelled weaker mode. |
| D6 | Who may write tools once they are sandboxed, and does PowerShell stay? | A "tool author" right, separate from administrator. Python only for that right. PowerShell stays administrator-only on single-user installs, or goes. |
| D7 | One output: do you accept "one result, several exits or facets", strict only for reusable workflows? | Yes. **Decided (2026-12-20):** flow widgets such as If / Else and loops have several outputs; the last widget generally has one (F8). |
| D8 | Workflow widget: a pinned reference with an explicit interface, in place of an embedded copy and implicit inputs? | Yes. **Not asked for now (owner, 2026-12-24):** workflows as widgets are out of the plan (DEC-135); D8 waits with them. |
| D9 | Ontology: per-source generated layer, edit patch, shared maps? This replaces part of DEC-069. | Yes. **Decided (2026-12-20):** every Data Table has its own generated ontology, edited by advanced users under validated rules, combined by a Data Map, and progressive (F21). |
| D10 | Publishing: a versioned release in the same server, a lean runtime later? | Yes. Design the release bundle now so the runtime needs no new format. **Added by the owner (2026-12-20):** upgrades are offered and may be declined, as with .NET versions (F25, D18). |
| D11 | Tenant storage: a database per workspace, or one PostgreSQL database with row-level security or a schema per tenant? | **Decided (2026-12-20): neither. Each customer has its own install.** SQLite per install to start; PostgreSQL where one customer outgrows it. My earlier answer, a data root per workspace, is withdrawn (F19). |
| D12 | Which roles, and who may see unmasked Confidential data? | Owner, Builder, Operator, Viewer. Seeing sensitive data, lowering a label and publishing are separate rights, off by default. |
| D13 | Where does the audit log live, and for how long? | Append-only in the product, with optional forwarding to the client's log system. One year by default, set per workspace. |
| D14 | Do new widget families pause until the platform seams land? | Yes, for one or two iterations. |
| D15 | Which widgets merge, and what do business users see them called? | Merge Prompt Template with Brief, Text Output with End, Document Loader into Data Source. Consider "Ask AI" for LLM Chat and "Bring in data" for Loaders. Names are yours. **Decided (2026-12-25):** DEC-159: 26 widgets in four groups, Gather, Think, Shape and Steer; Text Output and End both go. |
| D16 | Is single sign-on needed for the first client-hosted release? | Yes, OIDC. Enterprises will ask for it before roles are useful. |
| D17 | Rename the Flowchemy leftovers? | At `formatVersion` 2, reading both names. Not before. |
| D18 | Staying on an older version (raised by the publishing answer, 2026-12-20): who chooses, and how long does the older version run? | The user, per workflow, as a .NET project picks its target. Each widget keeps its previous version runnable for a stated window; I would start with 12 months. After that the workflow opens and must upgrade before it runs. A customer also chooses when its own install upgrades. |

### Answered on 2026-12-20

The owner answered four questions after reading the review. Quoted words are the owner's.

- **Outputs (D7).** Widgets "like if-else, loops" may have several outputs. "Generally not the last widget." See F8.
- **Ontology (D9, and so D3).** The idea is that "every DataTable has its ontology", generated automatically. A Data Map combines tables and explains the relationships. An advanced user edits it under standards and rules that NeuRail validates at design time. And "progressive Ontology makes more sense". See F21.
- **Publishing (D10).** The user upgrades a workflow with automated upgrades and explained conflicts, and "might choose not to upgrade", as with ".Net SDK, framework version". See F16, F25, T13 and the new D18.
- **Hosting (D1, D11).** "Each customer should sit on its own hosted version." See F18, F19 and the roadmap.

Still open: D2, D4 to D6, D8, D12 to D18, and the order in D1. Two readings of mine need a yes: the file families under D7, and the stages of "progressive" under D9. None of this is in `docs/DECISIONS.md` yet; the Iteration 4 plan logs it in its first session.

## 6. Roadmap

**Cut into milestones (2026-12-20).** `docs/ROADMAP.md` has the three phases as 53 milestones, each sized for one five-hour session: Phase 0 is M14–M17. On 2026-12-21 the owner re-ordered the rest so that what a demo can show comes first: M18–M31, M47 and M48 demos, M49–M61 foundations, M62–M80 opening up. The roadmap has that order and what it costs. The same day the owner approved the ontology graph editor: it is M18.1 to M18.4, between the first database-engine milestone and the ontology's layers (DEC-126). On 2026-12-24 the owner took workflows as widgets out of the plan (DEC-135): its two milestones left the roadmap, and their numbers stay unused. The lists below are the source and keep the review's order. Two things moved: F13's second half follows the capability context, since sessions run one at a time, and the freshness rule of F14 sits with the second database engine (M57).

### Phase 0: quick wins

No public API breaks. Each is days of work.

- F1: allow-list in `StepServices`. Add the hostile-widget tests with it.
- F2: tag columns with no ontology (D3, answered). It is stage 1 of the ontology per Data Table (F21).
- F3: refresh covers artifacts.
- F4, F5: generic database errors, export scan and audit, redacting logger, rate limit per user.
- F12, first step: actor columns on runs, projects and workflows; events for create, save, export and run.
- F13, first step: run Check as the user edits; show server issues on cards and in the terminal, with recommendations; give failures a code.
- F6, F7: keywords and ranked search; show where a refused loop would close.
- F25, first step: the "saved by a newer version" warning, and upgrades shown when a workflow opens (added 2026-12-20).
- F9: one file per decision, an index, a note per project.

### Phase 1: the three seams

About one seam per iteration. Each unlocks what follows it.

1. **Split the runner** (F23). Everything below edits it.
2. **Capability context and brokers** (F10), model broker first. With it: the label policy at sinks (F11), one persistent memo (F14), cost and budgets (F27), and the media base class (F24).
3. **One issue model** (F13), rule by rule, alongside 2.
4. **Database engines** (F15): move the two engines, add PostgreSQL and Excel.
5. **Workflow versions** (F16), then the **run service** (F17). Finish the audit store and its viewer (F12) on top.
6. **Widget merges, migrations and the upgrade assistant** (F25, F26, D18), once the context is stable.

### Phase 2: opening up

Reordered on 2026-12-20, after the owner's answers.

1. **Members, roles, single sign-on** (F19). No data split: a customer is an install.
2. **The hosted version:** one install per customer, built-in widgets only. A provisioning service outside the product creates, backs up, upgrades and bills installs. It holds no workflow data.
3. **Publishing** (F16): releases that pin their widget versions, service identities, schedules, API runs, the lean runtime.
4. **Sandbox and packages** (F18), with the SDK split (F28). Python tools move into it first, because they exist today. Community widgets follow.
5. **Workflows as widgets** (F22). Out of the plan since 2026-12-24 (owner, DEC-135).
6. **Parallel steps, agents, the Claude provider** (F20).
7. **An ontology per Data Table** (F21): the later stages, background generation, Data Map joins, more sources. Stage 1 is in Phase 0.
8. **Names** (F29), with `formatVersion` 2.

Items 2 and 4 follow my recommendation on D1. If community widgets matter more than hosting, swap them.
