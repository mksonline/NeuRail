# Iterations

Development runs in iterations (DV6, DV7). Each iteration has one document, `iteration_<N>_<YYYY-MM-DD>.md` (N = 1, 2, 3…; date = the day it was created), written from `_TEMPLATE.md`.

**Revisit mode: index**
<!-- index = read this index + the current doc + the previous iteration's Outcome (cheap).
     full  = read every iteration doc in full before working on an iteration. -->

## Index
The condensed memory of every iteration. Claude reads it at the start of each iteration, so keep each summary to two lines or fewer.

| N | Date | Title | Status | Summary | Key decisions |
|---|---|---|---|---|---|
| 1 | 2026-11-15 | [Foundation: Flowise-style shell, security, workspace, canvas and Hello World](iteration_1_2026-11-15.md) | Done | Secure .NET 10 Flowise-style builder: canvas editor, sealed engine with Step Inspector, workspace resources (assistants, tools, variables, keys, stores, runs, templates), HTTPS, Docker, CI on 3 OSes. 2733 tests, 94.2% line coverage; renamed NeuRail. | DEC-002/003 Blazor+MudBlazor, 027 HTTPS, 041–043 references, 044/056 sealed run, 052 analyzer, 061–062 rename, 064 import limits |
| 2 | 2026-12-17 | [Data: chat over sources, tables and numbers, the Ontology and the Live Terminal](iteration_2_2026-12-17.md) | Planned | M10 Data Source and Chat, M11 tables, numbers and flow shapes, M11.1 Ontology (Data Map, QueryGuard, sensitivity, trace plumbing), M12 Live Terminal with breakpoints. | DEC-065 Ontology in Core, DEC-066 trace and breakpoints in the base widget (Proposed) |

Status flow: Planned → In progress → Done (or Dropped).

## Protocol
1. **Create:** `/iteration-new`, or describe the iteration in chat. The doc states the goal, demo script, scope, requirements, milestones and owner decisions.
2. **Load:** at the start of every session, read this index, the iteration doc (including its progress log), and the previous iteration's Outcome and Follow-ups. Other docs only as needed.
3. **Revisit** (DV3, DV6, W5, P10): in the first session of an iteration, the architecture reviewer runs a consolidation review of the code the iteration touches and of earlier follow-ups. Behaviour-preserving refactors go first, in their own commit. When they change what an earlier iteration doc describes, that doc gets an **Amendments** line.
4. **Plan:** milestones that each end in a demo; the owner approves.
5. **Build:** one milestone per session; tests written with the code; the progress log updated at the end of every session.
6. **Review:** `/audit`.
7. **Close:** `/iteration-close` checks the Definition of Done, updates the docs, fills the Outcome and updates this index.

## Definition of Done (every iteration)
- [ ] `dotnet run scripts/check.cs` is green: clean build (warnings are errors), all tests pass, coverage gates met.
- [ ] The demo script runs end to end.
- [ ] Every requirement is met, or moved to follow-ups with the owner's agreement.
- [ ] Security and architecture reviews done, with no open **Must** items.
- [ ] Public APIs have XML docs, and the living docs are updated (`ARCHITECTURE`, `WIDGET_GUIDE`, `WORKFLOW_FORMAT`, `SECURITY`, `CONVENTIONS`, `DECISIONS`, `ROADMAP`, `README`, and the Commands section of `CLAUDE.md`).
- [ ] Outcome filled in; index row updated.
- [ ] Merged to `main` and tagged `iteration-N`.
