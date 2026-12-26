# NeuRail.Engine

**Purpose.** Runs workflows: checks the graph, orders the widgets, runs each one through its sealed lifecycle and streams run events. Map: `docs/ARCHITECTURE.md` §6; detail: `docs/architecture/execution.md`.

**Entry points.**
- `EngineServiceCollectionExtensions.AddNeuRailEngine` and `AddWidgetService<T>()`.
- `WorkflowValidator` (the checks shared by import, Check and runs) and `WorkflowRunner.RunAsync` (returns `IAsyncEnumerable<RunEvent>`).
- Inside the runner (DEC-151): `StepExecutor` (prepare, reuse or run one step), `FrameRunner` (items, rounds, helpers), `StepLabels`, `ArtifactUses`; a step gives a `StepResult`.
- `StepServices` (what a widget may resolve), `StepCache` and `StepKey`, `RunControl` (pause, step, edit and continue), `PinPlan`, `RunReferences`, `RunTableReads` (a read marked `ShareInRun` is made once per run, DEC-175).

**Invariants.**
- A widget resolves only the services the host listed (DEC-106); anything else gets nothing, logged once per type and run.
- Widgets run one after another; the first failure stops the run unless an input says to continue.
- A step writes nothing into the run's outputs or labels itself: it returns a `StepResult`, and `RunState.Take` is the one place that writes it. Still shared while a step runs: the run's variables and secrets, the live channel, the trace count, the artifact budget, the control, a frame owner's context before its step, and a lead's helpers (DEC-151).
- Previews, published text and log lines are redacted for secret shapes before they leave the engine.
- An approval is asked through `RunControl`, apart from pauses; with nobody to ask, the answer is no (DEC-141).
- A frame's owner that calls its helpers waits for each one, so the run's state still has one writer at a time (`FrameCalls`, DEC-145).
- Every limit comes from `EngineOptions`; nothing here reads configuration or touches the database.

**Tests to run.** `dotnet test tests/NeuRail.Engine.Tests`; the allow-list's escape tests are `tests/NeuRail.Web.Tests/Runs/HostileWidgetTests.cs`.
