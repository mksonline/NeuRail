# NeuRail.Web

**Purpose.** The ASP.NET Core host and composition root: configuration, Identity and the static account pages, security middleware, rate limits, the JSON API under `/api/v1`, runs and run history, and serving the WebAssembly client. Map: `docs/ARCHITECTURE.md` §7 and §10; detail: `docs/architecture/server.md`.

**Entry points.**
- `Program.cs` → `Hosting/NeuRailHost.cs` (`AddNeuRail`, `UseNeuRail`) and `InitializeNeuRailStorageAsync`.
- `Hosting/WidgetServices.cs` (the services widgets may resolve), `Hosting/RateLimits.cs`, `Hosting/SecurityHeadersMiddleware.cs`.
- `Api/ApiEndpoints.cs` (`MapNeuRailApi`) and one `*Endpoints.cs` per area; `Runs/` (the run service, DEC-154: `RunQueue` is the one keeper of the runs that wait or run, with their caps and their controls (DEC-156), `RunWorker` runs each in its own scope through `RunExecution`, `RunFeed` carries its events to whoever follows, `RunHistory` is the one writer of a run's record; the run log, DEC-155: `RunLogWriter` appends a running run's events to disk, `RunLog` reads a run from a position, live or stored, `RunRecovery` marks the runs a restart cut short; `WorkflowVersions`: the one place a workflow version is made).

**Invariants.**
- Every endpoint is authorized and scoped to the caller's workspace; another workspace's id answers 404.
- Every input is validated and size-limited; changing requests need the antiforgery header; requests count against per-user rate limits (DEC-113).
- HTTPS only; strict CSP with no inline script.
- Secrets never reach the browser, logs or exports; a database error that can quote data gets a reference id (DEC-110).

**Tests to run.** `dotnet test tests/NeuRail.Web.Tests` (the real server in memory over HTTPS; `Api/ApiSecurityTests` checks 401 and 404 for every endpoint; `Runs/HostileWidgetTests`).
