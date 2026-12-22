# Ontology graph editor: see NeuRail's guess as a graph and reshape it (design)

- **Status:** design from a brainstorming session with the owner, 2026-12-21. **Approved by the owner the same day ("Yes, approved!").** Nothing is built yet.
- **Builds on:** `2026-12-17-ontology-design.md` (the Ontology, M11.2) and finding F21 with owner decision D9 in `docs/architecture-review.md`. The code was read at `iteration/4-hardening` @ `e4dfdac`.
- **Replaces:** §6 of the M11.2 spec (cards, pills, the split pane). Its §5 stands, with the additions in §5 here.
- **Place:** Iteration 5 (`docs/iteration/iteration_5_2026-12-22.md`), after M18, as **M18.1 to M18.4** (§7). One plan each: `docs/superpowers/plans/2026-12-22-m18.1-plan.md` to `2026-12-22-m18.4-plan.md`.
- **Decisions:** DEC-124 (the model), DEC-125 (the screen), DEC-126 (the place in the plan). **Owner decisions:** §8, answered.
- **Mockup:** the owner's design canvas "NeuRail ontology editor", row B, screens B1 to B4. Pictures of them are in `docs/images/ontology-graph-editor/` and shown in §6; every number in them is a sample.

## 1. Intent and the why
The owner's example is one table, `Employees(EmpID, FirstName, LastName, Designation, Salary, MgrID)`. A person who looks at it sees four things at once:

- `EmpID` identifies one employee.
- `Designation` holds a short list of values, so it is a thing of its own.
- Managers are employees too: their rows are in the same table.
- `MgrID` holds another row's `EmpID`: an employee reports to a manager.

NeuRail can't know all of this by itself, and today a person can't tell it either. The Data Map drafts one card per table and can't say the rest (§1.2).

So: **NeuRail makes its guess and draws it as a graph. The user reshapes it**: adds things, details and links as they see them, names them in their own words, and confirms what is right. The picture and the YAML or JSON are the same document at every moment.

The picture is circles and labelled arrows, the way graph databases show data, because people already know how to read it. The owner's words: "Why build an interface that is totally new for a user to learn", and "Ease of use and to play with is the key for user experience."

It serves the same two kinds of people as M11.2: a non-technical user never sees YAML; an advanced user has it one tab away.

### 1.1 What people must be able to do
| # | Use case | Example |
|---|---|---|
| U1 | Turn a column with few values into a thing | Designation, Status, Country, Category |
| U2 | Link a thing to itself | Employee reports to Employee; Category is part of Category; Part is made of Part |
| U3 | Draw a link the source doesn't declare | two CSV files; `orders.cust_no` and `customers.number` |
| U4 | Two links between the same two things | Flight departs from Airport, Flight arrives at Airport |
| U5 | Sketch a thing before its data exists | Department: name it now, tie it to data later |
| U6 | Use the business's words | "client" for Customer, "boss" for the manager, "employee number" for `EmpID` |
| U7 | Say what identifies a thing and what must be filled | `EmpID` is the ID; every Employee has a Designation |
| U8 | Correct a wrong guess | reject a suggested link, move the ID, rename `cust_mstr` |
| U9 | Link across sources | a Contract in a document store belongs to a Customer in a database |
| U10 | Keep sensitive details masked | Salary stays `••••` everywhere; lowering it needs a reason (M11.2 §5.5b, unchanged) |
| U11 | See what Chat would do with a question before running it | "who reports to Priya Shah?" |
| U12 | Review someone else's map | what is confirmed, what is a guess, what has a problem; export the YAML |

### 1.2 What stops them today
Read in the code at `e4dfdac`:

- **One thing per table.** `OntologyQueryRule.Thing` takes the first confirmed class of a table. A second thing on `Employees` is never seen by QueryGuard or by a read. The map's change tracking (`SameHome` in `OntologyMapView`) assumes the same.
- **No thing from a column.** Nothing in the format says "one Designation per distinct value of `Employees.Designation`".
- **Self-links half work.** The draft builder names a self foreign key after its target (`employee` for `MgrID`). A drag onto the same card is ignored (`OntologyMapView.Links`). No test has a thing linked to itself. A SQL self-join passes QueryGuard with no confirmed link at all, because `Unlinked` counts each thing once.
- **Links have one wording.** `LinkSentence` always writes "belongs to". The far end has no name of its own on the map.
- **Details have no aliases.** `aliases` is read on classes only.
- **The ID is set only from a one-column primary key.** CSV and Excel get none. The map can't set it, and nothing checks that its values are unique.
- **The map can't add or remove a thing or a detail, rename a detail, search, zoom or be arranged.** Undo is one step. Two links between the same two cards share one curve.
- **"Try a question" and Chat pick things differently.** `QuestionPreview` matches words its own way; Chat uses `OntologyContextPackBuilder.Touched`, which ignores link names.

## 2. Goals, non-goals and anti-goals
**Goals**
- G1. **The guess as a graph.** On open: one circle per thing, one labelled arrow per link, a box per source. What NeuRail guessed is dashed.
- G2. **Select to edit.** Click a circle: its panel. Click an arrow: its panel. Click empty space: the whole ontology. Each has three tabs: Details, YAML / JSON, Problems.
- G3. **Reshape.** Everything in §1.1 without YAML.
- G4. **The owner's example works end to end**: built on the graph, saved, and Chat answers "who reports to Priya Shah?" from it.
- G5. **One model, two views** (M11.2 G3, unchanged): the graph, the panel and the text edit one document. Nothing is lost between them.
- G6. **Easy and fun to play with** (§6.5 to §6.8): each colour and each movement tells the user something; every change can be undone; nothing reaches Chat until it is confirmed and saved.
- G7. **The model says what the picture says.** Core understands a thing made from a column, several things on one table, a link's wording, and a thing linked to itself. QueryGuard, the context pack, the reads and the check on data all follow.
- G8. **Fits the layers of D9.** The screen edits a document it is given. M19 to M21 can change where that document comes from and how it is saved without redoing the screen (§5.10).

**Non-goals (this design)**
- **The data view**: one circle per record, as a graph database shows query results. Later. Peek shows sample rows meanwhile.
- **A second circle for a role.** Manager as its own thing with its own rows ("kinds of a thing": `is_a` with a rule that picks rows). The far end's name covers it (§5.5).
- Keys made of several columns. Details on a link.
- **A route planner.** "Try a question" shows what Chat would read and which links it may use, as Chat works today. It doesn't plan which thing to filter first.
- New kinds of source (graph databases, APIs, media): they stay candidates on the roadmap.
- Drawing the things of imported ontologies: as today, the map shows the document's own things.
- Two people editing one ontology at the same moment.
- Exact match counts on big tables: checks read the first 1,000 rows of each table, as today.

**Anti-goals (a failure even if it works)**
- It reads like a database design tool: crow's feet, column types on the picture, SQL words outside the YAML tab and the read preview. (M11.2's anti-goal stands.)
- A user must learn ontology words to get value.
- The picture and the document disagree, or the picture hides something the document says.
- Colour or motion that says nothing. Anything that keeps moving while the user reads. Colour as the only sign of a state.
- The picture rearranges itself after the user arranged it.
- A draft or an unsaved change reaches Chat or QueryGuard.
- A new path shows a value from the data unmasked, or reads values the user didn't ask to have read.

## 3. Constraints
- M11.2 §3 holds: pure .NET 10; `NeuRail.Core` stays WASM-safe; licences MIT, Apache-2.0, BSD; workflow `formatVersion` 1; offline and local-first; every endpoint authorized, workspace-scoped and size-limited.
- **No new package.** The graph is drawn by NeuRail's own canvas (DEC-004).
- `.claude/rules/ui.md`: MudBlazor and the shared theme; styles in `.razor.css`; **JavaScript only in the canvas module and the shortcuts module**; no re-render per pointer move; CSS transforms for pan and zoom; `@key`; logic out of `.razor`; keyboard access; never `MarkupString` for user or source text. The owner's Figma design and the theme win.
- **Core public types change** (§5.9). The owner agreed in the session ("I am ok to make changes to NeuRail core"); golden rule 1 still asks for the list in the iteration document and a decision record.
- **Existing ontologies open and save unchanged.** No key is written that the user didn't set. A document without the new keys reads, validates, answers and writes exactly as before; the round-trip test on every fixture proves it.
- **Values are sampled only when the user asks** (F21): Check on data and Peek are buttons, as today. Opening the map reads the sources' structure, as today; hovering and selecting read nothing.
- Rule of two (golden rule 3): the graph and the workflow canvas share their pointer code; "Try a question" and Chat share one way of picking things.
- Milestone size: the owner's rule of 2026-12-20 in `docs/ROADMAP.md`.

## 4. Approaches considered
**The screen**
- A. **Extend today's cards.** Cheapest. Keeps a look the user would have to learn and that gets crowded: details on every card, pills over the lines.
- B. **Circles and arrows, edited in a side panel (chosen by the owner).** The picture stays simple at any size because details live in the panel. Trade-off: a circle doesn't show its details, so the panel must be fast and always there.
- C. **A form over the YAML**, no picture. Quick to build, but relations are exactly what a form shows worst.

**How the graph is drawn**
- **NeuRail's own canvas (chosen).** It already pans, zooms, drags and links with the keyboard for the workflow editor, under the CSP, at 60 frames a second with 100 cards (DEC-004). The graph reuses that code.
- A diagram library (Z.Blazor.Diagrams, MIT, was the first candidate of DEC-004 and was not added) or a JavaScript graph library: a new package, a second canvas to keep accessible, and the rule on JavaScript to change. yFiles is commercial; the owner asked for its ideas only: predicate labels on arrows, a layered layout for the model view, boxes around related things, a later switch between model and data.

**Layout**
- Springs (a graph database browser's default): lively, but it moves on its own and tangles when two things have several links. It breaks an anti-goal.
- **A tidy layered layout once, then positions are the user's (chosen).**
- Fully manual: a first open with everything in a pile.

**A thing made from a column**
- **`neurail.values_of` on the class (chosen):** one line, any source, values stay live.
- A LinkML `enum`: a list frozen in the document, which drifts from the data.
- A database view or a query-shaped source: needs SQL and rights, and nothing for CSV.

**The manager**
- **The name of the far end of the link (chosen):** one circle, one loop, "reports to, the Manager".
- A second circle on the same rows: reads well, but "which rows are managers" needs a rule the format doesn't have.

**Where the far end's name lives**
- **The link's own name (chosen).** `manager: { range: Employee }` is how LinkML already says it. No new key.
- A new annotation: one more thing to keep in step with the name.

**Where positions and colours live**
- **Beside the document (chosen):** dragging a circle never changes the YAML or marks the ontology unsaved.
- Inside it as annotations: every drag would be a text change in a file people review.

## 5. Design: the model
### 5.1 Words
| The user sees | In the document | New here |
|---|---|---|
| Thing (a circle) | class | |
| Thing made from a column | class with `neurail.values_of` | yes |
| Detail | slot | |
| Link (an arrow) | slot whose range is a class | |
| Wording on the arrow ("reports to") | `title` on the link's slot | yes |
| Name of the far end ("Manager") | the link slot's own name (`manager`) | shown, not new |
| Also called | `aliases` on a class, and now on a slot | on slots |
| ID | `identifier: true` | |
| Draft / confirmed | `neurail.status` | |

### 5.2 The example as a document
```yaml
id: https://neurail.local/onto/hr
name: hr
description: People data for the HR assistant.
imports: [linkml:types]
default_range: string
classes:
  Employee:
    description: One person we employ.
    aliases: [staff, worker]
    slots: [emp_id, first_name, last_name, salary, designation, manager]
    annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
  Designation:
    description: A job title an employee can hold.
    slots: [designation_name]
    annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.values_of: Designation, neurail.status: confirmed }
slots:
  emp_id:     { range: integer, identifier: true, aliases: [employee number], annotations: { neurail.column: EmpID } }
  first_name: { annotations: { neurail.column: FirstName } }
  last_name:  { annotations: { neurail.column: LastName } }
  salary:     { range: decimal, annotations: { neurail.column: Salary } }
  designation_name: { identifier: true, annotations: { neurail.column: Designation } }
  designation:
    range: Designation
    title: has
    annotations: { neurail.column: Designation, neurail.status: confirmed }
  manager:
    range: Employee
    title: reports to
    aliases: [boss, line manager]
    annotations: { neurail.column: MgrID, neurail.status: confirmed, neurail.match: "1" }
```
`salary` needs no label: its name already makes it Confidential (`SensitivityHints`).

### 5.3 A thing made from a column
`neurail.values_of: <column>` on a class means: **one of this thing per distinct, non-empty value of that column of `neurail.table`.**

- The class names its `neurail.source` and `neurail.table`. It has exactly one detail, which reads the column and is the ID, and no links of its own. Anything else is an error with a one-click fix.
- More details on such a thing (a level per designation) need a table of their own. Not in this design.
- It is read as the column's distinct values, up to the row cap. From a CSV file the distinct values are taken from the rows read.
- A link to it from the same column always matches, so the panel says "Always matches: Designation is made from this column" and no `neurail.match` is written. A link from another table (`Vacancies.Title`) is measured like any link.
- A thing made from a Confidential column stays masked. The panel warns that Chat can't tell its values apart. NeuRail never suggests one.

### 5.4 Several things on one table
A table may carry several things: the thing its rows are, things made from its columns, and (written in YAML) two things that split its columns. They are the same rows.

- **One rule for a table's columns** (`OntologyQueryRule`): a table name stands for every confirmed thing on it, and the columns that may be read from it are those things' confirmed columns together. It holds for a query someone wrote and for a whole-table read by a Data Table widget. "Isn't a confirmed thing" is said only when the table has none.
- **A read for one thing** (Chat's planned reads, Peek, the check on data) names the thing: `DataTableQuery.Thing`, for a table or file read only, never with `Sql`. It returns that thing's confirmed details only, or the distinct values for a thing made from a column. The statement is built where statements are built today and passes QueryGuard like them. `OntologyPlannedRead.Statement` shows it: `SELECT DISTINCT Designation FROM Employees (at most 200 values)`.
- **Joins.** Two tables in a query still need a confirmed link between a thing of one and a thing of the other. **New and stricter:** the same table twice in one `FROM` (a self-join) needs a confirmed link whose two ends are things on that table. Today it passes with none. The same table in a subquery or a CTE is not a self-join and passes as today.
- **Where a thing lives**, for change tracking and for comparing with NeuRail's guess: its source, its table, and its column when it is made from one. Two things with the same home are told apart by name.

### 5.5 Links: wording, the far end, aliases, a thing linked to itself
- **Wording.** `title` joins the subset for slots. On a link it is what the arrow says: 1 to 60 characters, one line. Without it the arrow says "belongs to" as today, "has" when the target is made from a column, or "is linked to" on a link to itself, where the panel asks for a wording. Nothing is written to the document until the user types one. `title` on a plain detail is kept and not used yet.
- **The far end's name** is the link's name, written as words: `manager` reads "Manager", `billing_customer` reads "Billing customer". It is shown when it differs from the target's name. Renaming it in the panel renames the slot; a slot that other things share is copied under the new name for this thing only.
- **Aliases.** `aliases` joins the subset for slots: other words for a detail ("employee number") or for a link ("boss", "line manager").
- **A thing linked to itself** is an ordinary link whose range is its own class. The matching detail can't be the ID.
  - The draft builder names a self foreign key after its column without a trailing id (`MgrID`, `mgr_id`, `ManagerId` become `mgr`, `mgr`, `manager`), no longer after its target. Other drafted links keep their names, so only self-links, which read wrongly today, change in NeuRail's guess.
  - The check on data says how many rows have no value ("1 Employee has none: the top"), and warns when the rows it read form a loop (A reports to B, B reports to A).
- **Two links between the same two things** are two slots, as today. The picture now draws them apart (§6.2).
- `is_a` stays YAML-only. The graph draws it as a thin "is a kind of" arrow that opens the YAML when selected, so the picture hides nothing.

### 5.6 Details: the ID and the rules
- One ID per thing. The panel moves it in one step. A link's target needs one (FCH7106 exists): the link's panel offers the fix in place.
- Every key of the subset has a field in the panel: required, one or many, at least and at most, pattern, the kind of value, allowed values (an `enum`). The less common ones sit under "More rules", which shows a dot when one is set.
- New check on data: an ID whose sampled values repeat or are empty is a warning. It matters because link matching takes the first row with a value.

### 5.7 Check on data: what it measures and what it may suggest
One press reads up to 1,000 rows of each table, as today (`OntologySampleChecker`). The press is the consent; the button says what it reads. From the same rows it now also returns **suggestions**, each with its counts and never a value:

| Suggestion | When (defaults; the builder may tune) | The user sees |
|---|---|---|
| This detail is the ID | The thing has no ID; a detail has no empty value and no repeat in at least 20 rows | "EmpID is different on all 240 rows: is it the ID?" |
| Make this column a thing | A text detail, not Confidential, 3 to 50 distinct values, at most a fifth of the rows read | "Designation has 14 values across 240 rows: make it a thing?" |
| These two are linked | At least 95% of a detail's values are an ID of a thing (the same thing, or another one in any source of the ontology), on at least 20 values | "237 of 239 MgrID values are an EmpID: does an Employee link to an Employee?" |

- A link is tested against each thing's ID, or against its suggested ID when it has none; accepting such a link accepts the ID with it.
- At most 20 are returned, best first: detail names that look like keys (`…id`, `…no`, `…code`, `mgr`, `parent`) rank higher. Whole numbers match by chance, so a link suggestion is only ever a suggestion.
- A suggestion is not in the document and is not stored: it comes from the last check of this session and goes when what it names changes. Accepting it makes the edit and confirms what it made; dismissing it is remembered with the layout (§5.8) so it doesn't return.
- M35 (background stages) runs these same detectors on the run service and feeds the same accept-or-dismiss screen. It then needs only the schedule and the consent setting.

### 5.8 What Chat is told, and the layout
- **Context pack** (`OntologyContextPackBuilder`): a link line uses the wording, then the far end's name when it differs, then the match: `- Each Employee reports to → one Employee, the Manager (match an Employee's MgrID with the Manager's EmpID)`. Without a wording it uses the link's name, as today. Aliases of details and links are added in brackets. A thing made from a column says "one per distinct value of Employees.Designation". A document without the new keys gives the same text as today.
- **Which things a question touches** (`Touched`): also by a confirmed detail's aliases, and by a confirmed link's aliases, its far-end name when that differs from the target's name ("manager"), and its wording when the wording has a word of its own ("reports", not "has"). A touched link touches both its ends.
- **"Try a question"** is built from the same pack and reads as Chat (`Build` and `Reads`), plus the drafts the question mentions, which Chat won't use.
- **Layout.** Positions, colours, collapsed boxes and dismissed suggestions are one small JSON value per ontology, stored beside the document on its row, shared by the workspace. It saves by itself, never marks the ontology unsaved, and is not in the YAML or the export; an ontology brought in from a file is laid out afresh. It is validated and capped: at most 500 entries, names up to 128 characters, numbers in range, a colour as a number from 0 to 7, never a CSS string. Entries for things that no longer exist are dropped when the map opens.

### 5.9 Core and API changes (for the owner's OK)
All additive unless marked.

1. `OntologySlot`: `Title` and `Aliases`, read and written by the binder and the tree, merged by `Over`, compared by `OntologyDiff`.
2. `OntologyAnnotations.ValuesOf` (`neurail.values_of`).
3. `OntologyQueryRule`: a table resolves to all its confirmed things; a way to ask for one thing's columns. **Behaviour change:** a self-join needs a confirmed link (§5.4).
4. `DataTableQuery.Thing`.
5. `OntologyContextPackBuilder`: `Touched`, the lines and the planned reads as in §5.8. `OntologyPackLink` gains its wording as an init property.
6. `OntologySampleReport.Suggestions`, with a new record for one suggestion (its kind, thing, detail, target and counts), and `OntologySampleReport.Values`: how many distinct values the rows read hold for each thing made from a column.
7. Validator: checks for §5.3, §5.5 and §5.6 in the built-in rules, with new FCH7xxx codes in the catalogue.
8. Server: `Layout` on the ontology row with its migration, in `OntologyDto`, and one endpoint to save it (authorized as an edit of the ontology, workspace-scoped, size-limited, on the editing rate limit; it doesn't change the document's version).
9. No change to the workflow file, `formatVersion`, widget contracts or `IOntologyRule`.

### 5.10 How this meets the layers of D9
- The screen edits an `OntologyDocument` through `OntologyEditorModel` and saves through one call. M20 changes that call to store the difference; the screen stays.
- "Add thing from a table or file" brings in what NeuRail knows about that source object: today from the suggested baseline, after M19 from the generated layer.
- M19 wants every Data Table to show its ontology. The same component draws it: one circle and its panel.
- Things made from columns, wordings and the layout belong to the map layer: they say how people see the data, not what the source holds.
- Layout and dismissed suggestions are keyed by thing name until M20 brings stable ids; M20 re-keys them.

## 6. Design: the screen
### 6.1 The page at a glance
```
 ← Ontology  hr   People data for the HR assistant       Unsaved changes  Undo  Redo  Read sources again  Export  [Save]
┌────────────────────────────────────────────────────────────────────┬──────────────────────────────────────┐
│ [+ Add thing] [Find a thing or a detail]        [Fit] [− 100% +]   │ Nothing selected                     │
│                                                                    │ The whole ontology                   │
│   ┌ hr-db · database ┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┐            │ Details | YAML / JSON | Problems 0   │
│   ┆  (REPORTS TO Manager)                             ┆            │ Name [hr]     Reads from (hr-db) (+) │
│   ┆      ⟲                           ( Designation )  ┆            │ Description [People data for the …]  │
│   ┆  ( Employee ) ──────── HAS ────▶   14 values      ┆            │ ◔ Chat understands 2 of 3 things     │
│   ┆    4 details                                      ┆            │                      [Check on data] │
│   └┄┄┄┄┄┄┄┄┄┄┄┄┄╲┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┄┘            │ Things                  [Add thing]  │
│                  ╲ WORKS IN  (dashed: a draft)                     │ ● Employee              Confirmed    │
│                   ▶ ( Department )                                 │ ● Designation           Confirmed    │
│                       no data yet                                  │ ◌ Department            Draft        │
│ Click a circle or an arrow to edit it. Click empty space to see…   │ Links                                │
│ [Ask | Tell]  Try a question, e.g. who reports to Priya Shah?      │ → Employee has one Designation …     │
└────────────────────────────────────────────────────────────────────┴──────────────────────────────────────┘
```
The four screens of the mockup, as pictures (rendered from the design canvas; sample numbers):

| | |
|---|---|
| ![B1: nothing selected, the whole ontology](../../images/ontology-graph-editor/b1-whole-ontology.png) | ![B2: a circle selected, the thing's panel](../../images/ontology-graph-editor/b2-thing-selected.png) |
| B1 · Click empty space: the whole ontology | B2 · Click a circle: edit that thing |
| ![B3: an arrow selected, the link's panel](../../images/ontology-graph-editor/b3-link-selected.png) | ![B4: a question tried, its path lit](../../images/ontology-graph-editor/b4-try-a-question.png) |
| B3 · Click an arrow: edit that link | B4 · Try a question: its path lights up |

The view switch (Map, Map and text, Text) goes away: the text is a tab of the panel. The panel can be dragged wider, and one button gives the text the full width.

Two words are kept apart on this screen. NeuRail's **guess** is what it drafts from the structure of the sources (today's suggested baseline); the header's Refresh suggestions becomes **Read sources again**. A **suggestion** comes from looking at values, on Check on data (§5.7).

### 6.2 The graph
- **A circle per thing**: its name, and one quiet line under it ("4 details", "14 values", "no data yet"). A count of values comes from Check on data, since opening the map reads no values (§3); before a check the line says "values of Designation". Three sizes by how many links it has, so hubs stand out. A lock when a detail inside is Confidential. A badge with a count when it has problems.
- **An arrow per link**, from the thing that holds the value to the thing it points at, so it reads as its sentence. A chip on it carries the wording, then the far end's name when it has one: `REPORTS TO Manager`. Hovering or selecting the chip shows the whole sentence: "Each Employee reports to one Employee, the Manager."
- **A link to itself** is a loop on the circle. **Several links between the same two things** fan out as separate curves; several loops sit at different angles.
- **A box per source**, dashed, labelled "hr-db · database" or "contracts · documents". Things with no data sit outside. A link across sources crosses the boxes. Dragging a box's label moves its things; a box can be collapsed to one tile with its count.
- **Three states, never by colour alone:**
  - solid: confirmed;
  - dashed and grey: a draft, in the document, which Chat ignores;
  - dashed in the accent colour with a "?" and ✓ ✗: NeuRail's suggestion, not yet in the document. An `ID?` chip beside a circle, a dashed circle `Designation?` with its arrow, a dashed loop.
- **Changes are marks, not colours**, because a thing's colour is the thing (§6.5): a small "+" or "~" on a circle or chip that was added or changed since the last save. What was removed is listed in the whole-ontology panel with Undo. Tables that NeuRail's guess has and the map doesn't show as "+2 more" on their source's box, which opens Add thing. The compare list in the text tab keeps M11.2's colours with their icons.
- A small legend behind a "?" button says this in one line each.
- **Empty:** "Nothing here yet. Add a source and NeuRail draws its guess." with Add a source and Add a blank thing.
- **First open of a guess:** a card says "This is NeuRail's guess from the columns. Press Check on data to let it look at the values and suggest more. It reads up to 1,000 rows per table; only counts come back."

### 6.3 Selecting, and the panel
One selection at a time. Esc, or a click on empty space, clears it. The panel is always there; a back arrow in its header returns to the previous selection.

| Selected | Details | YAML / JSON | Problems |
|---|---|---|---|
| **Nothing** | Name, description, the sources it reads from, the ring "Chat understands N of M things" (confirmed things, as today), Check on data, NeuRail's suggestions with Accept and Dismiss, the list of things and the list of links (each selects), Confirm all drafts | The whole document | All, grouped by thing and link |
| **A circle** | Name, what one row is, also called, where it lives, its colour, Confirm; the details as a table (detail, column, kind, marked as), with the selected detail's settings under it; its links as sentences; Peek at 3 rows; Remove from the map | The same document, scrolled to this thing, its lines marked | This thing's |
| **An arrow** | The sentence; from, to, with a swap; wording; how many; must have one; the far end's name; matched on; also called; the check on data with its bar; Confirm; Turn back into a plain detail | The same document, scrolled to this link | This link's |

- The **YAML / JSON tab** always holds the whole document, never a fragment: one text, nothing to merge. It has the YAML or JSON switch and a "Changes since NeuRail's guess" switch, which shows today's compare list for the selection with Use NeuRail's guess per block. A click on a line's number selects the thing or link that line belongs to. (The textarea's caret can't be read without script, and script stays in the canvas and shortcuts modules; M18.2's plan, §11.)
- **Problems**: each has its plain message, Why?, and its one-click fix where there is one. A problem on a slot shows on every thing or link that uses the slot. A click selects what it is about and brings it into view. The tab shows the count for the selection; a dot says when there are others elsewhere.
- The things and links lists of the whole-ontology panel are the graph for someone who can't see it: everything can be reached and edited from them.

### 6.4 Reshaping
- **Add thing** (the button, or a double click on empty space), three ways:
  1. **From a table or file.** Pick a source the ontology reads from, or add one; pick a table, sheet or file NeuRail found there. It arrives as a draft circle in its source's box, with its details. A declared link comes with it when its other end is on the map; otherwise its column arrives as a plain detail and the link is offered when the other end is added.
  2. **From a column of a thing.** Pick "Employee · Designation". A new circle appears beside its parent, with the arrow `Employee has one Designation`. The same is offered on the detail's row ("Make this a thing"), by dragging the row out of the panel onto the graph, and as a suggestion.
  3. **Blank.** A draft circle outside the boxes, "no data yet". Name it, add details by hand, tie it to data later.
- **Details.** Add one from the table's columns that nothing reads yet, or by name on a blank thing. Rename, set the column and the kind, mark it the ID, required or Confidential (lowering Confidential asks for a reason, as today), let Chat use it or not (its own draft status), add its other names, remove it.
- **Draw a link.** Drag from the small handle on a circle's rim to another circle, or back onto the same circle. The link appears dashed and selected, with the caret in Wording. NeuRail guesses the matching detail; when the value is held by the thing the user dragged to, it turns the arrow round and says so. From the keyboard: Enter on a focused circle's handle, arrows through the circles, Enter to link, Esc to stop, as on the workflow canvas.
- **Confirm or reject** a draft on the graph (✓ ✗ beside it) or in the panel. A link to a thing with no data can't be confirmed; the button says why.
- **Remove a thing** from the map: links that point at it turn back into plain details. The source's data is never touched, and the panel says so.
- **Rename in place**: a double click on a circle's name.
- **Undo and redo**, many steps (50), for every edit: the panel, the graph, the Tell box, a reset, a burst of typing in the text. Ctrl+Z and Ctrl+Shift+Z. Removing something also shows an Undo message for a few seconds. Moves can be undone too, and never mark the ontology unsaved.
- **Reset to NeuRail's guess** stays, per detail, thing, link, source or whole ontology (M11.2 §5.3), from the panel's menu.

### 6.5 Colour
- **A thing's colour is the thing.** The circle, its dot in every list, its name in a sentence and its mark in "Try a question" all use it. Things get the next colour of eight when they are added, and after eight the colours repeat; the panel can change it. Light and dark themes are both first-class.
- **State is never a colour.** Solid, dashed and "?" carry it (§6.2). Red and amber are kept for problems.
- **Links are neutral** (slate), so the things stand out.
- **Text is never faded.** A draft or an unused thing becomes an outline with full-contrast text. Text on a circle keeps 4.5:1 or better.
- Starting set for the light theme, white text on each, measured: `#5B3FD1` violet (the theme's primary, 6.8:1), `#0B7A6C` teal (5.2), `#7A6200` ochre (5.9), `#27348B` navy (10.8), `#0F5CAE` blue (6.6), `#6A4532` brown (8.4), `#8E1F5F` wine (8.4), `#2E7D32` green (5.1). The first six stay apart under the three common kinds of colour blindness; the last two come close to earlier ones for some viewers, which is one reason the name is always written. The dark theme uses lighter tints of the same hues with dark text, also at 4.5:1 or better. The owner's Figma design wins over these values.

### 6.6 Motion
Short (150 to 250 ms), and each one shows cause and effect.

| When | What moves | What it tells |
|---|---|---|
| A new guess arrives | Circles fade in one after another, then each arrow draws from tail to head; all done within 0.6 s. Only for what is new. | "NeuRail just drew this" |
| A draft waits | Its outline pulses softly; a draft arrow's dashes breathe. At most a dozen at once. | "This still needs you" |
| Confirm | The dashes close, the colour fills in, one ripple, and the ring's count ticks up. At 100%, one short, quiet celebration (planned in M11.2, not built). | "Chat understands this now" |
| A thing is made from a column | The new circle grows out of its parent and the arrow draws. | "This came from there" |
| Select | A halo grows; the panel's content cross-fades. | "The panel is about this" |
| Search, a problem, Fit | The view glides to the target, which ripples once. | "Here it is" |
| Draw a link | The line follows the pointer; circles that can take it glow; the new chip pops. | "You can drop here" |
| Try a question | The things and links Chat would use keep their colour and dots travel along those links; the rest go quiet. | "This is the path" |
| Remove | It shrinks away; the Undo message appears. | "Gone, and you can get it back" |

Only drafts and a tried question loop. With the system's reduce-motion setting on, nothing loops, nothing glides and every change is instant; the states still read from line style and text.

### 6.7 Getting around
- The same as the workflow canvas: drag the background to pan, the wheel zooms at the pointer (25% to 200%), Fit shows everything, Delete removes the selection.
- **Find a thing or a detail** (Ctrl+F), by name, other name, column or wording: results as you type; Enter glides to the thing and selects it. A detail's result opens its thing with that detail selected.
- **Focus**: Focus in a thing's panel, or F on a selected circle, shows it with its neighbours and quiets the rest; Esc leaves. (A double click is already rename in place.)
- **Keyboard**: Tab moves between the bar, the graph and the panel. In the graph the arrow keys move along the arrows or to the nearest thing that way; Enter selects. Every circle and chip is a button that a screen reader hears as its sentence: "Employee, confirmed thing, 4 details, 2 links."
- **Big maps**: boxes with many things open collapsed, a mini-map appears, and the quiet line and the far-end names hide when zoomed out.
- A circle never moves unless the user moves it, presses **Tidy up** (one undo step), or adds something, which lands beside what it is linked to.

### 6.8 Try a question, and Tell the map
One bar under the graph with two modes.

- **Ask.** Type a question. The things and links Chat would use light up (§6.6). The panel shows them, the reads as §5.4 words them, what is masked, and what isn't used and why: "Department is still a draft", with Confirm beside it. Nothing runs. This loop, ask, see the gap, fix it, ask again, is the play.
- **Tell.** M11.2's edit by typing, with sentences for the new edits: "an employee reports to an employee", "an employee has one designation", "EmpID identifies Employee", "EmpID is also called employee number", "make Designation a thing". Each becomes a proposal on the graph to apply or reject, as today.

### 6.9 First layout
A pure function in the browser, tested without a screen: boxes left to right in the order their sources were added; inside a box, things in layers so arrows mostly point one way; a thing made from a column beside its parent; blank things in a row below; everything on the workflow canvas's 24 px grid. It runs when there are no saved positions and for Tidy up.

### 6.10 Accessibility and speed
- Everything the pointer does, the keyboard does. Focus is always visible. Chips and handles are at least 24 px.
- No .NET call per pointer move: the canvas module moves a circle and its arrows, and reports the finished move, as it does for cards.
- Budget: 150 things and 300 links pan, zoom and drag at 60 frames a second; opening them takes under half a second. Measured like DEC-004's spike.

### 6.11 What today's code keeps and what goes
- **Goes:** the cards, pills and their drag (`OntologyMapView` and its parts), `MapLayout`, the view switch.
- **Stays and grows:** `OntologyEditorModel` (undo and redo), `OntologyMapEdits` (the new edits, as pure functions), `OntologyCommands` (the Tell sentences), `OntologyTextEditor`, `OntologyWhy`, `OntologyHealth`, `ThingLook`, `OntologyMapLaunch`, the page's header and its Save, Discard, Export and Refresh suggestions (renamed, §6.1).
- **Changes:** `QuestionPreview` is built from Core's pack. The canvas module's pan, zoom, drag, pointer line and keyboard linking become shared between the workflow canvas and the graph.

## 7. Milestones
Four, each one session by the owner's size rule, each ending in a demo. They follow M18 in Iteration 5 with dotted numbers, as M11.2 was added, so no existing milestone number changes.

| M | Milestone | Adds | Demo |
|---|---|---|---|
| M18.1 | **The model says it** | §5.2 to §5.6 and §5.8's pack in Core and Infrastructure; the self-join rule; a new fixture `hr.ontology.yaml` and a seeded `Employees` table; the QueryGuard corpus; the codes | Paste §5.2's YAML into today's Text view: no problems. Check on data: reports to, 100%. Chat answers "who reports to Priya Shah?" and "which designations do we have?". A self-join in a Data Table's query is refused until the link is confirmed |
| M18.2 | **See it and move around** | The graph as one more view beside the card map, for this milestone only: circles, arrows, chips, loops, boxes, states, badges; first layout; pan, zoom, Fit, arrange, search, keyboard; the layout saved; selection and the panel with Details read-only, the text tab and Problems; today's Try a question and Tell box working on the graph | Open `hr`: the guess is drawn. Click a circle, an arrow, empty space: the panel follows. Edit the text: the graph changes. Arrange, reload: it kept its shape |
| M18.3 | **Reshape it** | Editing in the panel for all three selections; Add thing three ways; draw a link, also onto itself; confirm and reject; remove; undo and redo; changes since the guess; the card map and the view switch removed and their tests moved | The owner's example with no YAML, from one dashed Employee circle to a saved map that Chat answers from |
| M18.4 | **Play** | Suggestions from Check on data, on the graph and in the panel; Ask built from Core's pack, lighting the path and saying what isn't used; the new Tell sentences; the full motion set and reduce motion; focus; drag a detail out to make a thing; collapsed boxes and the mini-map | A fresh `Employees` table: Check on data suggests the ID, Designation and reports to; accept each, the ring ticks up; ask the question, the path lights; with reduce motion on, nothing moves |

- **Order.** M18.1 after M18, because the distinct read uses the engine's quoting. M18.2 and M18.3 before M19 to M21, so those milestones land on the new screen and don't add to one that is leaving (§8, Q-G3).
- **Size.** M18.1 changes existing code and is the tightest; M18.2 and M18.3 are mostly new code. **If M18.1 runs long:** the ID check and the self-link's empty-rows and loop lines move to M18.4. **If M18.3 runs long:** Add thing from a table or file, More rules, and the text tab's changes switch move to M18.4; the demo needs none of them.
- **Motion by milestone.** M18.2: the halo, the glide and the first draw. M18.3: confirm, the link drag, remove. M18.4: the rest of §6.6 and the reduce-motion pass.
- **Cut list for M18.4, in order:** the 100% celebration; the mini-map; the new Tell sentences; allowed values in the panel; focus; dragging a detail out; the growing-out motion.
- **Security review** after M18.1 (QueryGuard changed) and after M18.4 (new paths from data to the screen).

## 8. Owner decisions
**Answered 2026-12-21:** the owner approved this document as written, so each answer below stands. They are recorded in DEC-124 to DEC-126 and in the Iteration 5 document.

| # | Question | Answer |
|---|---|---|
| Q-G1 | Words on the screen | Keep **thing, detail, link**, as the app says today. The YAML tab uses the standard's words. (The alternative is node, attribute, relationship.) |
| Q-G2 | The card map | **Replaced** by the graph at M18.3. One map to learn and to maintain. |
| Q-G3 | Place in the plan | **Iteration 5: M18, then M18.1 to M18.4. M19 to M21 open Iteration 6** and land on the new screen. The alternative is after M21: the picture comes four milestones later and the card map gets screens that are then thrown away. |
| Q-G4 | The manager | **The far end's name**, not a second circle. "Kinds of a thing" later. |
| Q-G5 | The data view | **Later.** Agreed in the session: the model view first. |
| Q-G6 | Core changes | The list in §5.9. Agreed in principle in the session. |
| Q-G7 | Self-joins | **Stricter:** a self-join needs a confirmed link. An existing query that self-joins under an ontology will ask for one. |
| Q-G8 | The layout | **Shared by the workspace, saved by itself**, not part of the YAML or the export. |

## 9. Left to the builder
- Component and file layout in `NeuRail.Web.Client/Ontologies`, and how the canvas module is split so both canvases share it. If that takes a second JavaScript file, the line in `.claude/rules/ui.md` that names "the canvas module" needs the owner's one-word change.
- The layered layout's details; loop, fan and chip geometry; the three circle sizes; when boxes collapse and the mini-map appears (default: more than 40 things).
- The dark theme's tints; the icons; the legend's wording.
- The thresholds in §5.7 and how suggestions are ranked.
- The FCH7xxx numbers and messages; each message in plain words with a Why?.
- The layout's JSON shape and caps (default: positions and a colour number per thing, collapsed sources, dismissed suggestions; 64 KB), its endpoint's route, how often it saves.
- How a burst of typing in the text becomes one undo step.
- The panel on a window too narrow for both (default: a drawer over the graph).
- Whether the meaning icon of `ThingLook` shows in the circle (default: only in the panel and the lists).
- The split of tests. The pure parts (edits, layout, suggestions, the pack's text) are tested without a screen.

## 10. Integration (applied 2026-12-22, after the approval of 2026-12-21)
1. **`docs/ROADMAP.md`**: rows M18.1 to M18.4 in Iteration 5 after M18; M19 to M21 open Iteration 6 and the later suggestions move one iteration on; M35's row builds on M18.4's detectors and its accept-or-dismiss screen; candidate rows for the data view and for kinds of a thing.
2. **`docs/iteration/iteration_5_2026-12-22.md`**: the owner's decisions, the requirements from §5 and §6 (R5.4 to R5.25), the Core changes of §5.9, the milestones and demos of §7, the tests and the two security reviews.
3. **Decisions:** DEC-124 (things made from a column, several things on a table, link wording, aliases on slots, the self-join rule), DEC-125 (the graph editor replaces the card map, the layout beside the document, the shared canvas code), DEC-126 (Iteration 5's content and order).
4. **Pictures:** `docs/images/ontology-graph-editor/`, shown in §6.1.
5. **Architecture:** `docs/ARCHITECTURE.md` §12 and a dated note under F21 of `docs/architecture-review.md` say what is approved and not built.
6. **Plans:** one per milestone in `docs/superpowers/plans/`.
7. At build time, as golden rule 7 asks: the issue-code catalogue, `docs/architecture/server.md` and `client.md`, the project notes, and a help page for the map.
