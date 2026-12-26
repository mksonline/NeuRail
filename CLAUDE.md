# NeuRail — guide for Claude

NeuRail is an open-source (Apache-2.0), Flowise-style visual workflow builder on a pure .NET stack. Users drag **widgets** from a categorized panel onto a canvas, link output ports to input ports, set properties and run the chain to get an output: text today; documents, presentations, tables and analysis later.
Repo: https://github.com/mksonline/NeuRail · Owner: repository owner, mksonline (final say on scope and principles) · Current state: see the iteration index.

## Read on demand — don't preload
| When you need… | Read |
|---|---|
| What to build now | `docs/iteration/README.md` (protocol + index), then the current `docs/iteration/iteration_N_*.md` |
| The owner's requirements | `docs/PRINCIPLES.md` — source of truth; IDs P1…, DV1…, W1…, F1… |
| Projects, contracts, extension points | `docs/ARCHITECTURE.md` (the map), then the part you need in `docs/architecture/` or the project's note, `src/NeuRail.*/README.md` |
| Building or changing a widget | `docs/WIDGET_GUIDE.md` |
| Import/export format and issue codes | `docs/WORKFLOW_FORMAT.md` |
| Security, privacy, package licences | `docs/SECURITY.md` |
| Code, test, coverage and git conventions | `docs/CONVENTIONS.md` |
| Why things are the way they are | `docs/DECISIONS.md` (one line per decision), then the one you need: `docs/decisions/DEC-NNN.md` |
| Later work | `docs/ROADMAP.md` |

Area rules in `.claude/rules/` load automatically when you work on matching files.

## Stack
.NET 10 (LTS) · C# 14 · ASP.NET Core · Blazor Web App with WebAssembly interactivity (lag-free editor) · MudBlazor · EF Core + SQLite · ASP.NET Core Identity · Microsoft.Extensions.AI `IChatClient` with Ollama (local) and OpenAI-compatible providers · xUnit v3, bUnit, NSubstitute, coverlet · Docker. Decisions and their status: `docs/DECISIONS.md`.

## Layout (created in Iteration 1)
```
src/NeuRail.Core            SDK: model, widget contracts and base classes, serialization, validation (no ASP.NET/EF; WASM-safe)
src/NeuRail.Engine          runs workflows: graph validation, ordering, execution, run events
src/NeuRail.Widgets         built-in widgets, one class per widget, one folder per category
src/NeuRail.Infrastructure  EF Core, credential vault, file store, document parsers, LLM providers
src/NeuRail.Web             ASP.NET Core host: API, Identity, security middleware, composition root
src/NeuRail.Web.Client      Blazor WebAssembly UI: shell, canvas, widget panel, editors
src/NeuRail.Analyzers       widget analyzer: build errors NR1001–NR1005 for direct I/O in widget assemblies
tests/NeuRail.*.Tests       one test project per src project; tests/NeuRail.TestKit = shared fakes and widget harness
scripts/*.cs                  repo tooling as .NET file-based apps: dotnet run scripts/<name>.cs
```

## Commands
- Full check (build, all tests, coverage gates, the size report of source files over 400 lines, compact summary): `dotnet run scripts/check.cs`
- Inner loop: `dotnet build NeuRail.slnx -v q`, then the affected test project with a filter, e.g. `dotnet test tests/NeuRail.Core.Tests --filter "FullyQualifiedName~Serialization"`
- Run: `dotnet run --project src/NeuRail.Web`, then https://localhost:7080 (HTTPS only; once per machine: `dotnet dev-certs https --trust`; first run: setup page; data in `src/NeuRail.Web/App_Data`, delete it to start over) · Docker: `docker compose up --build`, then https://localhost:7080 (self-signed certificate in the `neurail-data` volume; `docker compose down --volumes` starts over)
- CI: `.github/workflows/ci.yml` (build and test on Linux and Windows; the full check and a Docker smoke test on Linux) and `codeql.yml`; see runs with `gh run list`, a failure with `gh run view <id> --log-failed`
- While the app runs it locks `src/NeuRail.Web/bin`: stop it before `scripts/check.cs`, or build elsewhere with `--artifacts-path <folder>`
- Migrations: `dotnet tool restore`, then `dotnet tool run dotnet-ef migrations add <Name> --project src/NeuRail.Infrastructure`
- Format: `dotnet format NeuRail.slnx`
- Media help files: `dotnet run scripts/make-storyboard-template.cs` (rewrites `docs/help/storyboard-template.docx`), `dotnet run scripts/make-media-demo.cs <folder>` (the steering demo's files)
- Ontology demo files: `dotnet run scripts/make-ontology-demo.cs <folder>` (`hr.db`, `hr-60.db`, `people.csv`, `photos/`, `hr.ontology.yaml`, `big.ontology.yaml`; `staff.db`, `staff-changed.db`, `staff-retyped.db` and `contacts.csv` for the Ontology button)
- Claude demo files: `dotnet run scripts/make-claude-demo.cs <folder>` (`claude-demo.flowchemy.json`, `tools/find_order.ps1`, `tools/add_note.ps1`, `notes.txt`, `README.md`; no key in any file), then follow `docs/help/claude-demo.md`
- Bonus demo files: `dotnet run scripts/make-bonus-demo.cs <folder> [people]` (`hr.db`, `bonus.xlsx`, `hr_bonus.ontology.yaml`, `bonus-demo.flowchemy.json`, `bonus-by-department.flowchemy.json`, `bonus-exact.flowchemy.json`, `README.md`; no key in any file; 12 people unless given, `5000` for Iteration 10's last demo step), then follow the folder's `README.md`
- GitHub: `gh` (pull requests, CI runs, issues). Once per machine: `gh auth login` (HTTPS), then `gh auth setup-git`, so Git and TortoiseGit sign in through `gh`

Keep this section true: when a command changes, update it in the same change.

## Golden rules
1. **Extend, don't modify.** New capability = a new class implementing a Core contract plus a registration. A change to a public type in `NeuRail.Core` needs a reason in the iteration doc and in `docs/DECISIONS.md`.
2. **Widgets are declarative.** Derive from `WidgetBase`, declare ports and properties with attributes, put behaviour in `ExecuteCoreAsync`. No widget-specific UI or serialization code: the UI renders from widget descriptors.
3. **Rule of two.** When a second widget or component needs the same logic, move it into a base class or helper and refactor both. No speculative abstractions before that.
4. **Secure by default.** Every endpoint authorized; every query scoped to the caller's workspace; all input validated and size-limited; secrets never reach logs, the browser or exports.
5. **Everything round-trips.** Whatever a user can configure serializes to the workflow JSON and imports back unchanged, with a test proving it.
6. **Cross-platform and local-first.** No OS-specific APIs or hard-coded path separators; works offline with a local LLM; no telemetry by default.
7. **Document as you go.** XML doc comments on every public type and member (they become the docs). Update the living docs in the same change.
8. **Test in batches (DEC-039).** Small changes don't each ship with new tests. Run a test pass when the owner asks, after 5–10 code changes, when an area drops below 70% line coverage, and before a milestone is ticked; that last pass must meet the gates in `docs/CONVENTIONS.md`. Security code, bug fixes and anything that changes the workflow JSON still get their test in the same change. Never weaken, skip or delete a test to get green.
9. **Demoable increments.** Each milestone ends with a clean build, green tests and a runnable demo step.

## Working agreement
- Follow `docs/iteration/README.md`. Commands: `/iteration-new`, `/iteration-run`, `/iteration-close`, `/widget-new`, `/optimize`, `/audit`.
- If the owner describes a new iteration in chat, create its document the way `/iteration-new` does before writing code.
- Ask first before: adding a package (licence check per `docs/SECURITY.md`), changing a Core public API or the file `formatVersion`, deleting data, or anything hard to undo. Otherwise make the reasonable call and note it in the iteration's progress log.
- Closed iteration docs are history: never rewrite them; add a dated line under **Amendments**.
- Don't add FluentAssertions ≥ 8, AutoMapper ≥ 15 or MediatR ≥ 13 (commercial licences), Moq (use NSubstitute), or any GPL/AGPL code.
- Commit at the end of each milestone (Conventional Commits). Never commit secrets. Never push unless asked.

## Token economy (P13)
- Start from the iteration index and the current iteration doc; open older iteration docs only when the index points there.
- Prefer Grep and targeted reads over whole-file reads. Use the Explore subagent for broad searches and the reviewer subagents for reviews.
- Keep tool output small: quiet build verbosity, filtered test runs while iterating, the full check once at the end.
- Summarize logs instead of pasting them; don't re-read files you just wrote.
- Do repeatable work once per milestone, not once per step: the full check, reviewer subagents, the browser demo, living-doc updates and the progress-log line. Screenshots only when the owner asks.
- Use the installed plugin skills where they fit: see `docs/CONVENTIONS.md` § Plugin skills.

## Effort and multi-agent work (DEC-040)
- Ultracode is off for this project, even in a session where it is on. Work alone with targeted tool calls. Run multi-agent workflows only for milestone-end reviews (`/audit`, `/iteration-close`, the revisit review) or when the owner asks. Keep them under 5 agents, with one skeptic per finding, or two for a security finding.
- Match the effort to the task when you start a session or subagent, or set `effort` on a workflow agent:

| Effort | Tasks |
|---|---|
| low | git, doc edits, renames, running the check, mechanical refactors |
| medium | milestone coding, test passes, UI pages, the architecture review (its agent default) |
| high | design and planning, Core contracts, debugging that a first fix didn't solve, the security review (its agent default) |
| xhigh or max | only when the owner asks |

- The owner sets each session's own effort in the app. At hand-off, suggest the effort for the next milestone.
- One milestone per session. Before stopping, update the iteration doc's progress log so a fresh session (`/clear`) can resume from it.
