# Decision log

The index of every decision, one line each. The decision itself is in `docs/decisions/DEC-nnn.md`: open the one you need (ADR-style: decision, then why and notes). Status: **Accepted** · **Proposed** (confirm in the named iteration and milestone) · **Open** (owner decides) · **Superseded by DEC-x**. The file has the full status line: who approved it, and where it was built.

A new decision takes the next number: add `docs/decisions/DEC-nnn.md` (copy the shape of the latest one) and one row here. Decisions are superseded, never deleted, and an id never changes. `DocsLinkTests` fails when a row has no file, a file has no row, or a doc names an id that doesn't exist.

| ID | Date | Status | Decision | Area |
|---|---|---|---|---|
| [DEC-001](decisions/DEC-001.md) | 2026-11-15 | Accepted | .NET 10 (LTS) and C# 14 | Stack |
| [DEC-002](decisions/DEC-002.md) | 2026-11-15 | Accepted | Blazor Web App | Stack |
| [DEC-003](decisions/DEC-003.md) | 2026-11-15 | Accepted | MudBlazor 9.x | Stack |
| [DEC-004](decisions/DEC-004.md) | 2026-11-15 | Accepted | Canvas: NeuRail's own canvas behind its canvas adapter | Editor and UI |
| [DEC-005](decisions/DEC-005.md) | 2026-11-15 | Accepted | LLM access through Microsoft.Extensions.AI `IChatClient` | Stack |
| [DEC-006](decisions/DEC-006.md) | 2026-11-15 | Accepted | EF Core + SQLite | Stack |
| [DEC-007](decisions/DEC-007.md) | 2026-11-15 | Accepted | Widgets declared with attributes; descriptors drive the UI | Widgets |
| [DEC-008](decisions/DEC-008.md) | 2026-11-15 | Accepted | Project file format: JSON `*.flowchemy.json` | File format |
| [DEC-009](decisions/DEC-009.md) | 2026-11-15 | Accepted | Run events streamed with Server-Sent Events | Engine and runs |
| [DEC-010](decisions/DEC-010.md) | 2026-11-15 | Accepted | Tests: xUnit v3, bUnit, NSubstitute, coverlet | Build and tests |
| [DEC-011](decisions/DEC-011.md) | 2026-11-15 | Accepted | Repo tooling as .NET file-based apps | Build and tests |
| [DEC-012](decisions/DEC-012.md) | 2026-11-15 | Accepted | Project licence: Apache-2.0 | Product |
| [DEC-013](decisions/DEC-013.md) | 2026-11-15 | Accepted | ASP.NET Core Identity | Security |
| [DEC-014](decisions/DEC-014.md) | 2026-11-15 | Accepted | Credential secrets encrypted with ASP.NET Core Data Protection | Security |
| [DEC-015](decisions/DEC-015.md) | 2026-11-15 | Accepted | Iteration memory: the index plus the previous Outcome | Process |
| [DEC-016](decisions/DEC-016.md) | 2026-11-15 | Accepted | Central package management, warnings as errors, analyzers, NuGet audit | Build and tests |
| [DEC-017](decisions/DEC-017.md) | 2026-11-21 | Accepted | `Microsoft.Extensions.*` packages stay on the 10.x line | Build and tests |
| [DEC-018](decisions/DEC-018.md) | 2026-11-21 | Accepted | Architecture tests by reflection | Build and tests |
| [DEC-019](decisions/DEC-019.md) | 2026-11-21 | Accepted | Project files use relaxed JSON escaping | File format |
| [DEC-020](decisions/DEC-020.md) | 2026-11-22 | Accepted | Run events are Core records | Core |
| [DEC-021](decisions/DEC-021.md) | 2026-11-22 | Accepted | Plain-text parser, parser registry and documents → text converter in Core | Core |
| [DEC-022](decisions/DEC-022.md) | 2026-11-22 | Accepted | Test projects share runner packages through `tests/Directory.Build.props` | Build and tests |
| [DEC-023](decisions/DEC-023.md) | 2026-11-22 | Accepted | Web.Client is created in M3 | Editor and UI |
| [DEC-024](decisions/DEC-024.md) | 2026-11-22 | Accepted | JSON API antiforgery | Security |
| [DEC-025](decisions/DEC-025.md) | 2026-11-22 | Accepted | Lean account pages and first-run setup | Security |
| [DEC-026](decisions/DEC-026.md) | 2026-11-22 | Accepted | System font stack | Editor and UI |
| [DEC-027](decisions/DEC-027.md) | 2026-11-25 | Accepted | HTTPS everywhere | Security |
| [DEC-028](decisions/DEC-028.md) | 2026-11-25 | Accepted | Per-user preferences | Editor and UI |
| [DEC-029](decisions/DEC-029.md) | 2026-11-25 | Accepted | The project list is paged on the server | Editor and UI |
| [DEC-030](decisions/DEC-030.md) | 2026-12-01 | Accepted | Assistants | Workspace |
| [DEC-031](decisions/DEC-031.md) | 2026-12-01 | Accepted | Variables and API keys | Workspace |
| [DEC-032](decisions/DEC-032.md) | 2026-12-01 | Accepted | Run history (Executions) | Engine and runs |
| [DEC-033](decisions/DEC-033.md) | 2026-12-01 | Accepted | Tools | Workspace |
| [DEC-034](decisions/DEC-034.md) | 2026-12-01 | Superseded by DEC-043 for the stores | Document stores | Workspace |
| [DEC-035](decisions/DEC-035.md) | 2026-12-01 | Accepted | Keyboard shortcuts through one small JavaScript module | Editor and UI |
| [DEC-036](decisions/DEC-036.md) | 2026-12-02 | Accepted | Account email through SMTP with .NET's built-in client | Security |
| [DEC-037](decisions/DEC-037.md) | 2026-12-02 | Accepted | 6-digit account codes from our own store, and lockout on every check | Security |
| [DEC-038](decisions/DEC-038.md) | 2026-12-02 | Accepted | Profile data | Security |
| [DEC-039](decisions/DEC-039.md) | 2026-12-06 | Accepted | Tests in batches and work done once per milestone | Process |
| [DEC-040](decisions/DEC-040.md) | 2026-12-06 | Accepted | Effort matched to the task; ultracode off for this project | Process |
| [DEC-041](decisions/DEC-041.md) | 2026-12-06 | Accepted | Variables, static or runtime, referenced as `$var:Name` | Workspace |
| [DEC-042](decisions/DEC-042.md) | 2026-12-06 | Accepted | API keys, referenced as `$api:Name`, and one reference parser for `$var:` and `$api:` | Workspace |
| [DEC-043](decisions/DEC-043.md) | 2026-12-06 | Accepted | Document stores: local folders, network shares and OneDrive, referenced as `$store:Name` | Workspace |
| [DEC-044](decisions/DEC-044.md) | 2026-12-09 | Accepted | One sealed widget run lifecycle in `WidgetBase` | Widgets |
| [DEC-045](decisions/DEC-045.md) | 2026-12-09 | Accepted | Multi-link ports | Core |
| [DEC-046](decisions/DEC-046.md) | 2026-12-09 | Accepted | Expression fields | Core |
| [DEC-047](decisions/DEC-047.md) | 2026-12-09 | Accepted | API key host binding and usage limits | Security |
| [DEC-048](decisions/DEC-048.md) | 2026-12-09 | Accepted | Store sensitivity labels | Security |
| [DEC-049](decisions/DEC-049.md) | 2026-12-09 | Accepted | Roles on Assistants | Workspace |
| [DEC-050](decisions/DEC-050.md) | 2026-12-09 | Accepted | Step Inspector | Editor and UI |
| [DEC-051](decisions/DEC-051.md) | 2026-12-09 | Accepted | `[Requires]` and the Environment page | Widgets |
| [DEC-052](decisions/DEC-052.md) | 2026-12-09 | Accepted | Widget analyzer | Widgets |
| [DEC-053](decisions/DEC-053.md) | 2026-12-09 | Accepted | FFmpeg, and any tool whose licence the dependency policy forbids, is never bundled | Product |
| [DEC-054](decisions/DEC-054.md) | 2026-12-09 | Accepted | `WorkflowSerializer` | File format |
| [DEC-055](decisions/DEC-055.md) | 2026-12-09 | Accepted | Editor-facing Core additions | Core |
| [DEC-056](decisions/DEC-056.md) | 2026-12-10 | Accepted | M5 Core and Engine additions | Core |
| [DEC-057](decisions/DEC-057.md) | 2026-12-10 | Accepted | Step cache and Run this step | Engine and runs |
| [DEC-058](decisions/DEC-058.md) | 2026-12-10 | Accepted | M6 Core additions | Core |
| [DEC-059](decisions/DEC-059.md) | 2026-12-11 | Accepted | M7 additions | Core |
| [DEC-060](decisions/DEC-060.md) | 2026-12-13 | Accepted | M8: Executions, Marketplace and Check | Engine and runs |
| [DEC-061](decisions/DEC-061.md) | 2026-12-13 | Accepted | The product is renamed NeuRail | Product |
| [DEC-062](decisions/DEC-062.md) | 2026-12-13 | Accepted | The repository and the local folder are renamed too | Product |
| [DEC-063](decisions/DEC-063.md) | 2026-12-14 | Accepted | M9 shipping choices | Build and tests |
| [DEC-064](decisions/DEC-064.md) | 2026-12-14 | Accepted | Count limits on reading project and workflow files | File format |
| [DEC-065](decisions/DEC-065.md) | 2026-12-14 | Accepted | M10: store search indexes and Chat, with no package | Data |
| [DEC-066](decisions/DEC-066.md) | 2026-12-14 | Accepted | Credentials are local only by their address | Security |
| [DEC-067](decisions/DEC-067.md) | 2026-12-14 | Accepted | `IWidgetContext.IsLinked(Port)` | Core |
| [DEC-068](decisions/DEC-068.md) | 2026-12-15 | Accepted | Opt-in Memory is kept by the server, per user, and the Embedding Model widget moves to ROADMAP | Workspace |
| [DEC-069](decisions/DEC-069.md) | 2026-12-17 | Accepted | The Ontology lives in `NeuRail.Core` as a LinkML subset | Data |
| [DEC-070](decisions/DEC-070.md) | 2026-12-17 | Accepted | Trace entries and breakpoints live in `WidgetBase` | Core |
| [DEC-071](decisions/DEC-071.md) | 2026-12-17 | Accepted | M11: one expression parser, the Table type, Data Table and Calculate | Data |
| [DEC-072](decisions/DEC-072.md) | 2026-12-17 | Accepted | M11a: Extract, Chart and Spreadsheet Writer | Data |
| [DEC-073](decisions/DEC-073.md) | 2026-12-18 | Accepted | SQL Server without the native SNI library | Data |
| [DEC-074](decisions/DEC-074.md) | 2026-12-18 | Accepted | M11.1: Start, End, If / Else and For Each; "not taken" skips; frames in the file and on the canvas | Engine and runs |
| [DEC-075](decisions/DEC-075.md) | 2026-12-18 | Accepted | M11.2 starting decisions: query parameters, ScriptDom and the M11/M11a follow-ups | Data |
| [DEC-076](decisions/DEC-076.md) | 2026-12-18 | Accepted | M11.2a: Sensitivity, query parameters and QueryGuard | Security |
| [DEC-077](decisions/DEC-077.md) | 2026-12-18 | Accepted | M11.2b: ontologies in Core, the workspace and the editor | Data |
| [DEC-078](decisions/DEC-078.md) | 2026-12-18 | Accepted | M11.2c: the Data Map, checks on data and edit by typing | Data |
| [DEC-079](decisions/DEC-079.md) | 2026-12-18 | Accepted | M11.2d: Chat over tables, sensitivity and trace | Data |
| [DEC-080](decisions/DEC-080.md) | 2026-12-18 | Accepted | One set of secret patterns | Security |
| [DEC-081](decisions/DEC-081.md) | 2026-12-18 | Accepted | Pause and step at breakpoints | Engine and runs |
| [DEC-082](decisions/DEC-082.md) | 2026-12-19 | Accepted | Iteration 2 follow-ups | Process |
| [DEC-083](decisions/DEC-083.md) | 2026-12-19 | Superseded by DEC-084 and DEC-085 | Storyboard: one storyboard per output type, five core skills, no Review step | Media |
| [DEC-084](decisions/DEC-084.md) | 2026-12-19 | Accepted | No Storyboard widget | Media |
| [DEC-085](decisions/DEC-085.md) | 2026-12-19 | Accepted | Storyboards are written outside NeuRail, in one grammar | Media |
| [DEC-086](decisions/DEC-086.md) | 2026-12-19 | Accepted | Deck package hand-off through a `deck` data type | Media |
| [DEC-087](decisions/DEC-087.md) | 2026-12-19 | Accepted | No built-in review step | Media |
| [DEC-088](decisions/DEC-088.md) | 2026-12-19 | Accepted | Artifact workspace | Engine and runs |
| [DEC-089](decisions/DEC-089.md) | 2026-12-19 | Accepted | Draft and final runs | Engine and runs |
| [DEC-090](decisions/DEC-090.md) | 2026-12-19 | Accepted | Development is fast, helpful and cheap for the person building a workflow, throughout the project | Product |
| [DEC-091](decisions/DEC-091.md) | 2026-12-19 | Accepted | The faster loop (R3.24): usage, why a step ran, run to here, edit and continue, pins | Engine and runs |
| [DEC-092](decisions/DEC-092.md) | 2026-12-19 | Accepted | Artifacts and the read-aware step cache | Engine and runs |
| [DEC-093](decisions/DEC-093.md) | 2026-12-19 | Accepted | See and correct | Editor and UI |
| [DEC-094](decisions/DEC-094.md) | 2026-12-20 | Accepted | Documents, Repeat Until and draft runs | Media |
| [DEC-095](decisions/DEC-095.md) | 2026-12-20 | Accepted | Storyboards and workbooks as cells | Media |
| [DEC-096](decisions/DEC-096.md) | 2026-12-20 | Accepted | The deck: manifest, writer and package as artifacts | Media |
| [DEC-097](decisions/DEC-097.md) | 2026-12-20 | Accepted | Doodle Video: speech, video and doodle contracts | Media |
| [DEC-098](decisions/DEC-098.md) | 2026-12-20 | Accepted | Audio Narration | Media |
| [DEC-099](decisions/DEC-099.md) | 2026-12-20 | Accepted | Files go to the workspace; the link is the output | Media |
| [DEC-100](decisions/DEC-100.md) | 2026-12-21 | Accepted | An edit at a pause gets the checks of a run's start | Security |
| [DEC-101](decisions/DEC-101.md) | 2026-12-20 | Accepted | Hosted NeuRail: one install per customer | Product |
| [DEC-102](decisions/DEC-102.md) | 2026-12-20 | Accepted | Several outputs for flow widgets | Engine and runs |
| [DEC-103](decisions/DEC-103.md) | 2026-12-20 | Accepted | An ontology per Data Table, progressive | Data |
| [DEC-104](decisions/DEC-104.md) | 2026-12-20 | Accepted | Upgrades are offered, not forced | Widgets |
| [DEC-105](decisions/DEC-105.md) | 2026-12-20 | Accepted | The size of a milestone | Process |
| [DEC-106](decisions/DEC-106.md) | 2026-12-21 | Accepted | Widget services by allow-list, and a redacting widget logger | Security |
| [DEC-107](decisions/DEC-107.md) | 2026-12-21 | Accepted | A refresh rebuilds kept artifacts | Engine and runs |
| [DEC-108](decisions/DEC-108.md) | 2026-12-21 | Accepted | Columns are tagged on every Data Table read | Security |
| [DEC-109](decisions/DEC-109.md) | 2026-12-21 | Accepted | A secret typed into a property refuses the export | Security |
| [DEC-110](decisions/DEC-110.md) | 2026-12-21 | Accepted | Database errors: helpful where safe | Security |
| [DEC-111](decisions/DEC-111.md) | 2026-12-21 | Accepted | Actors are user ids; names are read when a list is served | Security |
| [DEC-112](decisions/DEC-112.md) | 2026-12-21 | Accepted | Lifecycle events in the audit log, with a details column and the workspace filter | Security |
| [DEC-113](decisions/DEC-113.md) | 2026-12-21 | Accepted | Rate limits count per signed-in user | Security |
| [DEC-114](decisions/DEC-114.md) | 2026-12-21 | Accepted | The live check | Editor and UI |
| [DEC-115](decisions/DEC-115.md) | 2026-12-21 | Accepted | One issue list for card, field and terminal | Editor and UI |
| [DEC-116](decisions/DEC-116.md) | 2026-12-21 | Accepted | Export asks first | Editor and UI |
| [DEC-117](decisions/DEC-117.md) | 2026-12-21 | Accepted | Advice names no setting key | Editor and UI |
| [DEC-118](decisions/DEC-118.md) | 2026-12-21 | Accepted | A failure carries a code | Engine and runs |
| [DEC-119](decisions/DEC-119.md) | 2026-12-21 | Accepted | A loop shows its route, by label | Editor and UI |
| [DEC-120](decisions/DEC-120.md) | 2026-12-21 | Accepted | No version change is silent | File format |
| [DEC-121](decisions/DEC-121.md) | 2026-12-21 | Accepted | Search metadata on the widget | Widgets |
| [DEC-122](decisions/DEC-122.md) | 2026-12-21 | Accepted | One ranked search | Editor and UI |
| [DEC-123](decisions/DEC-123.md) | 2026-12-21 | Accepted | One file per decision, the architecture as a map, a note per project | Process |
| [DEC-124](decisions/DEC-124.md) | 2026-12-21 | Accepted | The ontology says what the graph shows: things made from a column, several things on a table, worded links | Data |
| [DEC-125](decisions/DEC-125.md) | 2026-12-21 | Accepted | The ontology is edited as a graph: circles, arrows and a side panel replace the card map | Editor and UI |
| [DEC-126](decisions/DEC-126.md) | 2026-12-21 | Accepted | Iteration 5 is database engines and the ontology graph editor | Process |
| [DEC-127](decisions/DEC-127.md) | 2026-12-22 | Accepted | Audit rows keep no client address | Security |
| [DEC-128](decisions/DEC-128.md) | 2026-12-22 | Accepted | One class per database engine | Data |
| [DEC-129](decisions/DEC-129.md) | 2026-12-22 | Accepted | Data Table reads Excel sheets, simply and strictly | Data |
| [DEC-130](decisions/DEC-130.md) | 2026-12-22 | Accepted | QueryGuard's ontology check places every name of a query, or refuses the query | Security |
| [DEC-131](decisions/DEC-131.md) | 2026-12-23 | Accepted | Under an ontology, the database engine confirms what a query reads before it runs | Security |
| [DEC-132](decisions/DEC-132.md) | 2026-12-23 | Accepted | Each source object has one generated description, and its tags hold in every read | Data |
| [DEC-133](decisions/DEC-133.md) | 2026-12-23 | Accepted | What people say about a source is kept apart, holds when the source changes, and only then asks for a look | Data |
| [DEC-134](decisions/DEC-134.md) | 2026-12-23 | Accepted | A named ontology is a map laid over its sources' edits, and Data Map joins what it links | Data |
| [DEC-135](decisions/DEC-135.md) | 2026-12-24 | Accepted | Workflows as widgets are out of the plan | Process |
| [DEC-136](decisions/DEC-136.md) | 2026-12-24 | Accepted | A widget says when it acts outside the run, and that step always runs | Engine and runs |
| [DEC-137](decisions/DEC-137.md) | 2026-12-24 | Accepted | Claude through Anthropic's own library, with the credential's key and nothing of the server's | Security |
| [DEC-138](decisions/DEC-138.md) | 2026-12-24 | Accepted | A tool counts as changing something until an administrator says it only reads | Security |
| [DEC-139](decisions/DEC-139.md) | 2026-12-24 | Accepted | Tool calls: one conversation for every provider, checked in code | Engine and runs |
| [DEC-140](decisions/DEC-140.md) | 2026-12-24 | Accepted | The Agent: a loop with two budgets, and a list nobody can talk it out of | Engine and runs |
| [DEC-141](decisions/DEC-141.md) | 2026-12-24 | Accepted | An approval is a question of its own, answered by the person who started the run | Security |
| [DEC-142](decisions/DEC-142.md) | 2026-12-24 | Accepted | A widget whose model calls tools has its own time limit | Engine and runs |
| [DEC-143](decisions/DEC-143.md) | 2026-12-24 | Accepted | The server can set a time limit for each widget type (adds to DEC-142) | Engine and runs |
| [DEC-144](decisions/DEC-144.md) | 2026-12-24 | Accepted | Widgets inside a frame take its owner's label (adds to DEC-099) | Security |
| [DEC-145](decisions/DEC-145.md) | 2026-12-24 | Accepted | A lead calls its helpers from inside its own step: one budget, one at a time, each helper with its own list, approvals, time and label | Engine, Security |
| [DEC-146](decisions/DEC-146.md) | 2026-12-24 | Accepted | One issue record with a target (widget, property, port, link, frame), and each rule the browser and the server share written once in Core | Core |
| [DEC-147](decisions/DEC-147.md) | 2026-12-24 | Accepted | An ontology that shows a column whose values looked personal says why: asked at create, import and save, audited, with a warning | Security |
| [DEC-148](decisions/DEC-148.md) | 2026-12-24 | Accepted | Rules a widget declares (longest text, file types, required when or unless, one of two ways), and one-click fixes that clear a setting or set a number, with Undo | Core, Widgets, Editor |
| [DEC-149](decisions/DEC-149.md) | 2026-12-24 | Accepted | A failed step names the property it is about (`WidgetFailed.Property`), so a click opens its field | Core, Engine, Editor |
| [DEC-150](decisions/DEC-150.md) | 2026-12-24 | Accepted | Windows and Linux only, directly or in Docker; macOS is no longer supported or tested | Platform, CI |
| [DEC-151](decisions/DEC-151.md) | 2026-12-24 | Accepted | The runner is four classes (`FrameRunner`, `StepExecutor`, `StepLabels`, `ArtifactUses`), and a step returns an immutable result that one place writes into the run | Engine |
| [DEC-152](decisions/DEC-152.md) | 2026-12-24 | Accepted | The capability context: eight brokers in place of `IWidgetContext.Services`, the plan for M49 to M51; `IWidgetContext` may break once, at M51 (owner, 2026-12-25; D2) | Core, Engine, Widgets |
| [DEC-153](decisions/DEC-153.md) | 2026-12-24 | Accepted | Workflow versions: one per save that changes the content, named by a hash that leaves the view out; restore is a save; a run names its version, a draft for unsaved changes | Server, Data, UI |
| [DEC-154](decisions/DEC-154.md) | 2026-12-24 | Accepted | The run service: a run is a request saved before it runs, with the caller as its actor; a worker runs it in its own scope; closing the page doesn't stop it, stop is a command; `RunOptions.RunId` | Server, Engine, Data, Security, UI |
| [DEC-155](decisions/DEC-155.md) | 2026-12-25 | Accepted | The run log: every event has a position; the log is on disk while the run runs; one reader for live (the starter only) and replay; the editor reconnects and finds its run after a reload; a run cut by a restart is marked at start-up (one server per install) | Server, Data, Security, UI |
| [DEC-156](decisions/DEC-156.md) | 2026-12-25 | Accepted | Run control and limits: one keeper of live runs (`RunQueue`); a run over a cap waits its turn and says what it waits for; pause is a command on any running run; `RunControl.Pause` and `AnswersQuestions`; Executions shows and stops live runs | Server, Engine, Security, UI |
| [DEC-157](decisions/DEC-157.md) | 2026-12-25 | Accepted | `WidgetException.Property`: a widget names the property its own failure is about, so a click opens the field (If / Else, Repeat Until, Calculate's formulas; the rest of R7.12) | Core, Engine, Widgets |
| [DEC-158](decisions/DEC-158.md) | 2026-12-25 | Accepted | After Iteration 9, real use cases with the owner come before the remaining milestones; they stay in the app as demos | Process |
| [DEC-159](decisions/DEC-159.md) | 2026-12-25 | Accepted | Four widget groups (Gather, Think, Shape, Steer), 26 widgets and their names; the panel starts collapsed and cards can collapse | Widgets |
| [DEC-160](decisions/DEC-160.md) | 2026-12-25 | Accepted | A widget shows its own result (Show as result); Text Output and End go | Widgets, Engine |
| [DEC-161](decisions/DEC-161.md) | 2026-12-25 | Accepted | One Variables widget in place of Start and Text Input, and project variables | Workspace, Widgets |
| [DEC-162](decisions/DEC-162.md) | 2026-12-25 | Accepted | Credentials are the vault, with API Keys in it; assistants and data connections refer to them | Workspace, Security |
| [DEC-163](decisions/DEC-163.md) | 2026-12-25 | Accepted | An Agent prepares, the Hub provides, outputs make | Widgets, Engine |
| [DEC-164](decisions/DEC-164.md) | 2026-12-25 | Accepted | NeuRail chooses the model, people choose a quality; no prices | Engine and runs |
| [DEC-165](decisions/DEC-165.md) | 2026-12-25 | Accepted | The ontology holds no source; a table says what it holds; Auto Ontology is a wizard | Data |
| [DEC-166](decisions/DEC-166.md) | 2026-12-25 | Accepted | Iterations 9 to 12 go before the old Iteration 9, which becomes 13; milestones numbered in order from M32; use cases start after 10; today's limits stay | Process |
| [DEC-167](decisions/DEC-167.md) | 2026-12-25 | Accepted | A link to Chat opens one table, by the ontology's own read rule; a linked SELECT gives its result only; a cut says both numbers | Data, Security |
| [DEC-168](decisions/DEC-168.md) | 2026-12-25 | Accepted | One rule for what a widget shows (`result` on a node, `ShownResults` in Core); a migration may remove or retype a node, or wait for the others | Widgets, Engine, File format |
| [DEC-169](decisions/DEC-169.md) | 2026-12-25 | Accepted | Variables keeps readable rows that set run variables in order; an output per row (`OutputsOf`); project variables in the Configuration; long text | Workspace, Widgets, Engine, File format |
| [DEC-170](decisions/DEC-170.md) | 2026-12-25 | Accepted | Four groups as constants in Core, with their lines; four new names, no new id; a collapsed card is saved and makes no version | Widgets, Editor, File format |
| [DEC-171](decisions/DEC-171.md) | 2026-12-25 | Accepted | The vault as built: its rows are the API keys; an assistant is the connection and names one; the binding is checked at every open; rows move at start-up | Workspace, Security |
| [DEC-172](decisions/DEC-172.md) | 2026-12-25 | Accepted | Agents as built: rows of the project's Configuration; a widget names one; an upgrade makes them from old settings, shown on open and stored on Save | Core, Engine, Widgets, File format |
| [DEC-173](decisions/DEC-173.md) | 2026-12-26 | Accepted | The Hub as built: its value names what is linked and holds no row of a source; an Agent card gives it its agent; the Conversation passes an answer on only with Use this; LLM Chat, Ask Agent and Chat upgrade | Core, Engine, Widgets, Web, File format |
| [DEC-174](decisions/DEC-174.md) | 2026-12-26 | Accepted | Outputs that shape: Table (new) and Data (Extract, version 3, JSON or XML, its agent from a Hub); Chart, Spreadsheet, Document, Presentation and Audio take a Hub with their own request, and ready data asks no model | Widgets, File format |
| [DEC-175](decisions/DEC-175.md) | 2026-12-26 | Accepted | Exact numbers: the Hub joins its tables (a `Table` output, no model) and gives its agent NeuRail's totals as a tool; a cut table is shown as 20 rows then; a run reads shared data once (`DataTableQuery.ShareInRun`); Calculate keeps rows where a condition holds | Core, Engine, Widgets |
| [DEC-176](decisions/DEC-176.md) | 2026-12-26 | Accepted | The ontology editor adds and connects like a drawing tool (connector dots, a line to empty space, a palette, Add relationship), and a role is a node of its own: a part of a thing (`is_a` with `neurail.role_of`) whose rows a link decides, such as Manager from Employee. Iteration 11, M41.1 and M41.2 | Editor and UI, Core |

## Packages
Every package added to `Directory.Packages.props` gets a row: licence of the exact version and why it's needed. On 2026-12-10 (It 1 · M5) the twelve 10.0.15 packages moved to the 10.0.16 servicing release, same MIT licence, because restore failed on advisories GHSA-rqwp-67g9-2w53 (high, Microsoft.Extensions.Validation, brought by the web packages) and GHSA-47j5-f64q-w7xc (moderate, Identity); the `dotnet-ef` tool stays at 10.0.15. The owner approved the update on 2026-12-11.

| Package | Version | Licence | Added in | Why |
|---|---|---|---|---|
| Microsoft.Extensions.AI.Abstractions | 10.11.1 | MIT | It 1 · M1 | `IChatClient` for `IChatClientProvider` and the built-in Echo client (DEC-005) |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.16 | MIT | It 1 · M1 | `AddNeuRailWidgets` on `IServiceCollection` |
| Microsoft.Extensions.Logging.Abstractions | 10.0.16 | MIT | It 1 · M1 | `ILogger` in `IWidgetContext` |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | MIT | It 1 · M1 | service provider behind the TestKit harness |
| xunit.v3.mtp-off | 4.0.3 | Apache-2.0 | It 1 · M1 | test framework, the variant without Microsoft.Testing.Platform (DEC-010) |
| xunit.runner.visualstudio | 4.0.1 | Apache-2.0 | It 1 · M1 | VSTest adapter for `dotnet test` (DEC-010) |
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT | It 1 · M1 | test host for `dotnet test` (DEC-010) |
| coverlet.collector | 10.1.1 | MIT | It 1 · M1 | Cobertura coverage for the gates in `scripts/check.cs` (DEC-010) |
| Microsoft.Extensions.TimeProvider.Testing | 10.11.1 | MIT | It 1 · M2 | `FakeTimeProvider` for deterministic timeout and timing tests; test projects only (Engine.Tests, Infrastructure.Tests) (owner OK 2026-11-22) |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.16 | MIT | It 1 · M3 | SQLite storage (DEC-006); brings SQLitePCLRaw (Apache-2.0) and SQLite (public domain) (owner OK 2026-11-22) |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 10.0.16 | MIT | It 1 · M3 | Identity stores in `NeuRailDbContext` (DEC-013) |
| Microsoft.AspNetCore.DataProtection.Abstractions | 10.0.16 | MIT | It 1 · M3 | the credential vault (DEC-014) |
| Microsoft.Extensions.Http | 10.0.16 | MIT | It 1 · M3 | `IHttpClientFactory` for the guarded outbound client |
| OllamaSharp | 5.5.2 | MIT | It 1 · M3 | the Ollama `IChatClient` (DEC-005); brings Microsoft.Extensions.AI 10.8.0 (MIT) |
| Microsoft.Extensions.AI.OpenAI | 10.11.1 | MIT | It 1 · M3 | the OpenAI-compatible `IChatClient` (DEC-005); brings OpenAI 2.14.0 (MIT) |
| Microsoft.EntityFrameworkCore.Design | 10.0.16 | MIT | It 1 · M3 | migrations; design time only (`PrivateAssets="all"` in Infrastructure) |
| dotnet-ef (local tool, `.config/dotnet-tools.json`) | 10.0.15 | MIT | It 1 · M3 | `dotnet tool run dotnet-ef migrations add …` |
| Microsoft.AspNetCore.Components.WebAssembly.Server | 10.0.16 | MIT | It 1 · M3 | the web host serves the WebAssembly client (DEC-002) |
| Microsoft.AspNetCore.Components.WebAssembly | 10.0.16 | MIT | It 1 · M3 | the WebAssembly host of Web.Client |
| Microsoft.AspNetCore.Components.WebAssembly.Authentication | 10.0.16 | MIT | It 1 · M3 | the sign-in state in the browser (`AddAuthenticationStateDeserialization`) |
| MudBlazor | 9.14.0 | MIT | It 1 · M3 | UI components (DEC-003) |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.16 | MIT | It 1 · M3 | `WebApplicationFactory` for the API and security tests |
| bunit | 2.15.2 | MIT | It 1 · M3 | component tests of Web.Client (DEC-010) |
| PdfPig | 0.1.16 | Apache-2.0 | It 1 · M7 | the PDF parser, text per page and scanned-page detection (R1.56; owner OK Q24 and the M7 plan) |
| DocumentFormat.OpenXml | 3.5.1 | MIT | It 1 · M7 | the DOCX, PPTX and XLSX parsers (R1.56; owner OK Q24 and the M7 plan); brings DocumentFormat.OpenXml.Framework (MIT) |
| Microsoft.CodeAnalysis.CSharp | 5.0.0 | MIT | It 1 · M9 | the widget analyzer (R1.57, DEC-052); build time only, `PrivateAssets="all"`, never shipped with the app; brings Microsoft.CodeAnalysis.Common (MIT) and System.Collections.Immutable / System.Reflection.Metadata (MIT) (owner OK on the M9 plan, DEC-063) |
| Microsoft.Data.SqlClient | 8.0.0 | MIT | It 2 · M11 | Data Table on SQL Server (R2.10, Q7; owner OK 2026-12-17); brings Microsoft.Data.SqlClient.Extensions.Abstractions and .Internal.Logging 8.0.0 (MIT), Microsoft.SqlServer.Server 1.0.0 (MIT), System.Configuration.ConfigurationManager, System.Security.Cryptography.Pkcs and .ProtectedData 10.0.15 (MIT), and Microsoft.Data.SqlClient.SNI.runtime 8.0.0 (Microsoft Software License Terms), **excluded**: assets off and the managed network layer on Windows (DEC-073; owner chose this over the earlier option A, 2026-12-18) |
| Microsoft.Bcl.Cryptography | 10.0.16 | MIT | It 2 · M11 | pin of a SqlClient dependency: 10.0.15 has advisory GHSA-jhxf-6qff-p2jg and failed restore (NU1903); the servicing release fixes it. Same publisher and licence; logged for the owner in the M11 progress log |
| Microsoft.SqlServer.TransactSql.ScriptDom | 180.154.0 | MIT | It 2 · M11.2 | QueryGuard's SQL Server dialect: a real T-SQL parse in place of M11's word check (owner OK 2026-12-18, DEC-075); Infrastructure only, so the browser download doesn't grow; no dependencies |
| YamlDotNet | 18.1.2 | MIT | It 2 · M11.2b | Ontology YAML (DEC-069, owner OK with the M11.2 plan 2026-12-18): Core reads only the parser's events (no deserializer, no object graph from the text) and writes YAML itself; no dependencies, WASM-safe. BlazorMonaco 3.5.0 (MIT), also approved, was tried and not added: it needs a CSP change (DEC-077) 18.1.2 since 2026-12-22 for GHSA-r5w3-c3gf-w53h (stack overflow in YamlStream node hashing; NeuRail reads only parser events, but restore fails on the advisory). |
| SkiaSharp | 4.159.0 | MIT | It 3 · M13.4c | Doodle Video's frames (`SkiaFrameRenderer`, DEC-099; owner OK 2026-12-20); Infrastructure only; brings SkiaSharp.NativeAssets.Win32 and .macOS 4.159.0 (MIT). The native Skia library is BSD-3-Clause; its THIRD-PARTY-NOTICES (read 2026-12-20) list Apache-2.0, MIT, zlib, libpng, IJG/BSD, ICU and HarfBuzz "Old MIT" parts, FreeType under the FreeType License (the alternative to GPLv2) and the gif decoder under MPL-1.1 (the alternative to GPL/LGPL): permissive choices, nothing forces GPL |
| SkiaSharp.NativeAssets.Linux.NoDependencies | 4.159.0 | MIT | It 3 · M13.4c | Skia for glibc Linux and the Docker image without fontconfig or other system libraries (DEC-099); same notices as above |
| Anthropic | 13.25.0 | Apache-2.0 | It 7 · M22 | Claude's `IChatClient` (DEC-137, owner OK 2026-12-24); Infrastructure only. Its package also carries the MIT licence of earlier contributions. Brings nothing new on .NET 10: Microsoft.Extensions.AI 10.8.0 was there with OllamaSharp, and System.Net.ServerSentEvents comes with the framework |
