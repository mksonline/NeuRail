# Conventions

`.editorconfig` and the analyzers enforce style at build time (`Directory.Build.props`): if it builds, the style is right. This file covers what tooling can't check.

## C#
- Nullable on; warnings are errors; file-scoped namespaces; one public type per file; folder = namespace.
- `sealed` unless designed for inheritance; records for immutable data and DTOs; `required`/`init` for mandatory data. Razor code-behind classes are `public sealed partial`: the architecture test can't tell them from generated components, so this one is on us.
- Async all the way: `Async` suffix; `CancellationToken cancellationToken` as the last parameter and passed on; never `.Result` or `.Wait()`.
- Constructor injection for services. Widgets are the exception: they get services from the run context.
- Time through `TimeProvider`; security-relevant randomness through `RandomNumberGenerator`.
- Logging through `ILogger` message templates (`"Saved project {ProjectId}"`), not string interpolation; `[LoggerMessage]` for hot paths.
- Exceptions for unexpected failures; `WidgetException` or validation results for expected, user-fixable ones. Messages say what happened and what to do next.
- Cross-platform: `Path.Join`; no hard-coded `\` or `/`; invariant culture for machine-readable text; `"\n"` in text we generate.

## Naming
- Projects and namespaces: `NeuRail.<Area>[.<Sub>]`. Widgets: `<Name>Widget` with type id `flowchemy.<kebab-name>` (the `flowchemy.` prefix is kept on purpose, DEC-061). Tests: `<Class>Tests` with methods `Method_Scenario_ExpectedResult`.
- Workflow JSON uses camelCase keys and lowercase kebab ids.

## XML documentation (DV4)
- Every public type and member: `<summary>` (what and why, one or two sentences), plus `<param>`, `<returns>` and `<exception>` where relevant.
- SDK types used by widget authors get an `<example>` once they're stable.
- Write for readers of the generated docs (widget authors and contributors), not for the compiler.
- Test projects (`*.Tests`) are exempt; `NeuRail.TestKit` is not, because widget authors use its API.

## Tests and coverage (DV5)
- Kinds: unit (Core, Engine, Widgets, Infrastructure), component (bUnit), integration and security (`WebApplicationFactory`), architecture (dependency rules).
- Coverage gates (line / branch), enforced by `scripts/check.cs`, which reads this table, locally and in CI (`.github/workflows/ci.yml`, on Linux). Generated code (files under `obj/` and EF Core migrations under `Migrations/`), test projects and the TestKit don't count. The owner tunes the gates here:

| Area | Line | Branch |
|---|---|---|
| Core, Engine, Widgets, Analyzers | 95% | 90% |
| Infrastructure | 90% | 85% |
| Web, Web.Client | 80% | 70% |
| Whole solution | 90% | 85% |

- bUnit tests act through `cut.On(…)`, `ClickMenuItem` or `ClickButton`, never `cut.Find(…).Click()` or an unawaited `cut.InvokeAsync(…)`: while the renderer is busy those return before the event has run, or lose it (`RenderedComponentExtensions`). Wait with `WaitForAssertion` for what a handler awaits.
- Exclusions only with `[ExcludeFromCodeCoverage(Justification = "…")]`, for generated or bootstrap code.
- Test projects get their runner and coverage packages from `tests/Directory.Build.props`, so a test `.csproj` lists only its project references and any extra packages (DEC-022).
- **Test passes (DEC-039, P13).** Code changes don't each ship with new tests. A test pass writes or updates the missing tests, then runs `dotnet run scripts/check.cs`. Run one:
  - when the owner asks;
  - after 5–10 code changes (steps or commits that change `src/`) since the last pass. The progress log records the count, so a fresh session can pick it up;
  - when an area drops below 70% line coverage;
  - before a milestone is ticked. This pass must meet the gates above, so coverage at each milestone stays where it was.

  Between passes, build, and run the existing tests for code you changed only when the change could break them.
- Exceptions that get their test in the same change:
  - security code: auth, workspace scoping, credentials and secrets;
  - bug fixes, with a test that fails without the fix;
  - anything that changes the workflow JSON, with a round-trip test (golden rule 5).

## Plugin skills
Use these skills when the session lists them. Names vary between plugin versions, so match by plugin. They don't override `CLAUDE.md` or this file. For example, Superpowers' test-driven development applies inside a test pass, not to every small change.

| Work | Plugin and skill |
|---|---|
| Planning an iteration or milestone | Superpowers: brainstorming, then writing plans |
| Test passes, bug fixes, failing builds | Superpowers: test-driven development, systematic debugging |
| Before reporting work as done | Superpowers: verification before completion |
| Pages, layouts, components, visual polish | Frontend design. The owner's Figma design and the MudBlazor theme win where they differ. |
| `/optimize`, the revisit review, `/audit` | GoF patterns: find the design patterns and flag over-engineered or misapplied ones |
| SQLite and EF Core queries, inspecting app data, the later table and analysis widgets | Data |

## Docs (DEC-123)
- **Decisions:** one file per decision, `docs/decisions/DEC-NNN.md` (title, date, status, area, then Decision and Why and notes: copy the shape of the latest one), and one row in the index, `docs/DECISIONS.md`. A new decision takes the next id; a superseded one is marked in both places, never deleted; ids never change. Packages keep their table in `docs/DECISIONS.md`.
- **Architecture:** `docs/ARCHITECTURE.md` is the map, with stable section numbers that code comments cite; the detail of §4, §6, §7 and §8 is in `docs/architecture/`. Each project has a short note beside its code (`src/NeuRail.*/README.md`: purpose, entry points, invariants, tests to run); the don'ts stay in `.claude/rules/`.
- **Link check:** `DocsLinkTests` (Core.Tests) fails on a relative link that opens nothing, a decision row without its file or a file without its row, an unknown `DEC-nnn` in the docs or the code, a code comment citing a section the map doesn't have, and a project without its note.

## Dependencies
- Versions live in `Directory.Packages.props` (central package management); project files never specify versions.
- Prefer the BCL and `Microsoft.Extensions.*`. Every new package needs a licence check (`docs/SECURITY.md`), a row in `docs/DECISIONS.md` → Packages, and the owner's OK.

## UI
- MudBlazor components and the shared theme; styles in `.razor.css`; JavaScript interop only in the canvas module and the keyboard-shortcuts module (`wwwroot/js/shortcuts.js`, used through `FocusShortcut`, DEC-035).
- Layouts get the theme and the MudBlazor hosts from `NeuRailProviders`; the project page uses `EditorLayout` (the full window), every other page `MainLayout`.
- A control whose feature a later milestone builds says so when used ("… arrives in milestone M4 of this iteration") rather than doing nothing; a section without its page yet shows `ComingSoon`.
- Every interactive element is labelled and reachable by keyboard.
- Text and icons keep the WCAG contrast minimums in both themes (4.5:1 for text, 3:1 for icons); a test checks the palette's colour pairs, and pages reflow down to 320px wide.
- Pages that call the API derive from `ApiPageBase` (`@inherits ApiPageBase`): load data in `LoadAsync`, wrap other calls in `RunAsync`, pass `PageToken` to every call, and disable buttons while `Busy`. Forms send with `RunFormAsync`, naming the fields they show: the server's problems appear on those fields (`HasProblem`, `ProblemText`) and any other problem in the form's alert (`Error`). A card or dialog with messages of its own, such as the Security page's cards, derives from it too and has nothing to load. `Busy` counts overlapping calls and stays set until the last one ends. A workspace list laid out with `ListPage` (projects, variables, API keys, document stores) derives from `PagedListPageBase<TPage>` instead: it implements `FetchAsync` with its page size and gets the search, pages, the tiles or list view (`ListView`) and the newest-answer reload; the server side pages with `ListPaging.PageAsync`, saves unique names with `UniqueNames.SaveAsync` and caps rows with `ApiEndpoints.CheckCapAsync`.
- Pages from the settings menu use `SettingsPage` for their icon, title and description, with a card per task.
- API request and response types live in `NeuRail.Web.Client.Api` and end in `Dto`.
- Components that several pages use live in `NeuRail.Web.Client.Components`; a dialog opens through a static `ShowAsync` on its component, which returns the result or `null` when cancelled.
- Choices the user should keep (theme, views) are preferences (DEC-028): read `UserPreferencesState.Current`, change them with `SaveAsync`.

## Git
- One branch per iteration: `iteration/<N>-<slug>`; merged to `main` by pull request at close; tagged `iteration-<N>`.
- GitHub through the GitHub CLI (`gh`): pull requests (`gh pr create --base main`), CI runs (`gh pr checks`, `gh run view`) and issues. Git signs in to github.com through `gh` over HTTPS (`gh auth setup-git`), so the command line, TortoiseGit and `gh` share one sign-in and no SSH key is needed. Writes to GitHub (`gh pr create`, `gh pr merge`, `gh release`, `gh api` and the like) ask first, like `git push`; `gh auth token` is denied, so the token never reaches a transcript.
- Conventional Commits: `feat(widgets): add document loader`, `fix(engine): …`, `refactor: …`, `docs: …`, `test: …`, `chore: …`. At least one commit per milestone.
- Never commit secrets, local databases or `App_Data`.

## Tool output (P13)
- Build with `dotnet build NeuRail.slnx -v q`. While iterating, run only the affected test project with a filter, e.g. `dotnet test tests/NeuRail.Core.Tests --filter "FullyQualifiedName~Serialization"`. Run the full suite once at the end with `dotnet run scripts/check.cs`, which prints only failures, totals and coverage per area (20 lines or fewer).
- The check ends with a size report: the code files in `src` and `scripts` over 400 lines, counted in the summary (with the five largest when the run passes) and all listed in `TestResults/check/size-report.txt`. A report, not a gate: a large file is a hint to split it when you next change it.
- The check runs the test projects side by side, each with its own TRX and coverage report under `TestResults/check/<project>`. Coverlet sometimes crashes while it saves a project's hit counts: the TRX output shows an unhandled exception from coverlet's `UnloadModule`, usually `IOException: Unable to remove the file to be replaced`. This is a file lock outside our code. The tests still pass, but that project's report keeps its lines without their hits. The check reruns such a project once, straight away (`<project>.rerun`), and says so under Tests. If the rerun crashes too, the summary lists the project as `coverage lost` with the exception, rows below their gate say `unverified` instead of `BELOW GATE`, and the check fails, so run it again.
