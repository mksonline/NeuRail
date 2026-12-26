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
| 2 | 2026-12-14 | [Data: chat over your documents, tables, numbers and Extract](iteration_2_2026-12-14.md) | Done | Chat with cited answers over document stores; Data Table, Calculate, Extract, Chart and Spreadsheet Writer; If / Else and For Each; ontologies with the Data Map, confirmed-only queries and sensitivity masked at the source. M12 Live Terminal moved to Iteration 3. | DEC-065 search and Chat · DEC-071 Table and Data Table · DEC-073 SQL Server · DEC-074 flow shapes · DEC-069/070 ontology and trace contracts · DEC-079 redaction at the source |
| 3 | 2026-12-19 | [Creative: live terminal, documents, presentations, doodle videos and narration](iteration_3_2026-12-19.md) | Done | M12–M13.4. Live Terminal with pause, step and replay; artifact workspace (kept, reused, correctable); Repeat Until and Document Writer; Presentation, Doodle Video and Audio Narration with draft runs; files as links. The M14 audit was dropped (owner, 2026-12-20). | DEC-080 one set of secret patterns · 081 pause and step · 082 It 2 follow-ups · 084 no Storyboard widget · 085 storyboards outside NeuRail · 086 deck package · 087 no Review step · 088 artifact workspace · 089 draft and final runs · 090 fast, cheap development · 091 the faster loop (tokens, Why, Run to here, edit and continue, pins) · 100 an edit at a pause gets a run's checks |
| 4 | 2026-12-20 | [Hardening: the architecture review's quick wins](iteration_4_2026-12-20.md) | Done | M14–M17. Widget services by allow-list with hostile-widget tests; sensitive columns tagged on every Data Table; safe errors, exports and logs; refresh rebuilds; who did it, rate limits per user; issues on cards as you edit, failure codes, loop routes, versions shown; ranked widget search; one file per decision. Demos 1–9 proven by tests only. | DEC-101–105 owner's answers · 106 widget services by allow-list · 108 columns tagged by default · 109 secrets refuse an export · 110 safe database errors · 111–112 actors and lifecycle audit · 113 rate limits per user · 114–115 live check, one issue list · 118 failure codes · 119 loop routes · 120 no silent version change · 121–122 search · 123 one file per decision |
| 5 | 2026-12-22 | [Database engines and the ontology graph editor](iteration_5_2026-12-22.md) | Done | M18–M18.4. One contract per database engine; Excel sheets as tables; the ontology drawn and edited as a graph, with suggestions from data and a lit path for a question; the engine confirms what a query reads. Not met: 150 things open in 1.95 s, not 0.5. SQL Server by tests only. | DEC-124 the model says what the graph shows · 125 the graph editor · 126 the plan's order · 128 one contract per engine · 129 one table-file reader · 130 the query check places every name · 131 the engine confirms what a query reads |
| 6 | 2026-12-23 | [The ontology's layers](iteration_6_2026-12-23.md) | Done | M19–M21. Every table, file and sheet describes itself with tags shared by every read; edits that hold when the source changes; ontologies laid over them, and a joined table from Data Map. SQL Server by tests only. | DEC-132 described sources, shared tags · 133 edits kept beside the description · 134 the map layer and joined data |
| 7 | 2026-12-24 | [Assistants and guidance while editing](iteration_7_2026-12-24.md) | Done | M22–M26. Claude as a provider; an Agent with listed tools, budgets and approvals; a lead with helpers in its frame; one issue record, shared and declared rules, one-click fixes. Claude with a real key not yet tried: the demo is prepared (`docs/help/claude-demo.md`, 2026-12-25) and the run with a key is the owner's. R7.12 finished in Iteration 8 (DEC-157). | DEC-137 Claude · 139 checked tool calls · 140 the Agent's loop · 141 approvals · 142–143 time limits · 145 a lead calls its helpers · 146 one issue record · 148 declared rules and fixes |
| 8 | 2026-12-24 | [Runs that outlive the page](iteration_8_2026-12-24.md) | Done | M27–M31. A run is a saved request that a worker runs: closing the page doesn't stop it, a reload catches up, its starter controls it from any tab, and a run over a cap waits. Workflows keep versions to compare and restore. The runner is four classes; the capability context is an accepted plan. | DEC-151 the runner split · 152 the capability context (plan) · 153 versions · 154 the run service · 155 the run log · 156 run control and caps · 157 a widget names its failed property · 158 use cases after Iteration 9 |
| 9 | 2026-12-25 | [A simpler canvas](iteration_9_2026-12-25.md) | Done | M67, M32–M34. Chat reads only the tables linked to it; widgets show their own results; one Brief and one Variables widget, with project variables; four groups, a collapsed panel and collapsible cards. Old workflows open upgraded. | DEC-159 four groups · 160 results · 161 variables · 166 the order · 167 a link opens one table · 168 results and merges as built · 169 Variables as built · 170 groups and cards as built (10 Agents and the Hub, 11 Quality, skills and Blueprint, 12 Media and connections follow) |
| 10 | 2026-12-25 | [Agents and the Hub](iteration_10_2026-12-25.md) | Done | M35–M39. One vault for secrets and assistants that name their model; agents of a project as cards; the Hub, with a Conversation and outputs that ask its agent or shape ready data; NeuRail joins and totals itself, so numbers over 5,000 rows are exact. Old workflows open upgraded. Cut: a link on two columns. | DEC-162 the vault · 163 Agent, Hub, outputs · 166 the order · 171 the vault as built · 172 agents · 173 the Hub and Conversation · 174 outputs that shape · 175 exact numbers |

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
