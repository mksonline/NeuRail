# Ontology editor: add and connect like a drawing tool, and a role as its own node (design)

- **Status:** design from a brainstorming session with the owner, 2026-12-26. **Approved by the owner the same day** ("Agree with all pointer", then "ok then update the plan, merge and pull before I begin coding"). The calls in §10 are the session's and his to change. Nothing is built.
- **Builds on:** `2026-12-21-ontology-graph-editor-design.md` (**the graph design** below; M18.1 to M18.4, DEC-124 to DEC-126) and §6 of `2026-12-25-widgets-and-hub-design.md` (the Blueprint holds no source). The code was read at `main` @ `20855a4`, the roadmap at `docs/roadmap-composite-key` @ `e7eb80f`.
- **Changes in the graph design:** its non-goal "A second circle for a role" becomes a goal (§5). Everything else in it stands.
- **Place:** Iteration 11, as **M41.1** (the screen) and **M41.2** (the role), before M42 (§8). The owner: "This should be part of Iteration 11."
- **Decision:** DEC-176.

## 1. Intent and the why
The owner, 2026-12-26: "Ontology Editor should let me add new node or relationship as I see valid. A self join table Employee that has EmpID and MgrID can be defined as Node, Employee and Manager, with relationship defining Employee 'reports to' Manager. Currently, I did not see how to add node or relationship in Ontology editor." And: "I should be able to simply drag a line (connector) from node to another node and then edit properties to define the relationship. Think like draw.io editor that lets you add and connect shapes."

Two things are behind it.

1. **What exists is hard to find.** The graph can add a thing (the Add thing button, a double-click on empty space) and draw a link (a 24-pixel dot on a circle's rim that shows on hover or when the circle is selected). There is no button or menu that says "relationship", and nothing happens when a line is let go on empty space. The **Ontology** button on a Data Table's card opens the same picture with no adding at all (`ReadOnly` in `SourceOntologyDialog`), and nothing there says why.
2. **The picture can't say what the owner sees.** Employee and Manager are two nodes in his head. Today it is one circle with a loop, "reports to, the Manager". Add thing lists only tables that aren't on the map, so Employees can't be used twice.

The picture should match how a person sees the data, not how the table happens to be stored. People already know how a drawing tool works: put a shape down, pull a line to another shape, then fill in what the line means.

## 2. Goals, non-goals and anti-goals
**Goals**
- G1. **Connect by dragging.** Pull a line from any node to any node, itself included. The relationship is there at once, as a draft, selected, with its properties open and the cursor in its wording.
- G2. **A line let go on empty space makes a node there**, already connected.
- G3. **Adding is in plain sight:** a small palette on the canvas, and an **Add relationship** button for people who prefer a form.
- G4. **The owner's example, as he said it:** Employee and Manager as two nodes with "reports to" between them, from one table. Chat answers "list the managers" and "who reports to Priya Shah?" from it.
- G5. **The Data Table card's view says what it is** and leads to the editor.
- G6. **Fits M42.** Nothing written here names a source, a table or a column that M42 would have to move, and nothing assumes a link matches on one column only.

**Non-goals**
- Moving an arrow's end to another node by dragging it. Remove the link and draw it again; undo covers a slip.
- A rule in words or SQL for which rows a node holds ("employees where Grade > 7"). A role's rows come from a link (§5.1), and that is the only rule.
- Shapes other than circles, free text on the canvas, colours per link.
- Matching on several columns: M42 brings it (owner, 2026-12-26), and the role follows it without a change (§5.1).
- Editing in the Data Table card's view. It stays for looking and correcting what NeuRail read.

**Anti-goals**
- A connect "mode" the user must switch on and off.
- A node on the picture that Chat reads differently from what the picture says.
- A role that shows a value its thing masks. Salary stays `••••` on Manager as on Employee.
- An existing ontology that reads, answers or saves differently after this.

## 3. Constraints
The graph design's §3 holds: no new package; the graph is NeuRail's own canvas; JavaScript only in the canvas module; no re-render per pointer move; keyboard access to everything; MudBlazor and the theme; no `formatVersion` change; Core stays WASM-safe. New here:
- **Core changes need the owner's OK** (golden rule 1). They are listed in §6, all additive; Iteration 11's document asks for it among its owner decisions, as every iteration does.
- **A document without the new key is untouched:** it reads, validates, answers and writes as today, and the round-trip test on every fixture proves it.
- Security code gets its tests in the same change (golden rule 8): the role's read through QueryGuard, and its masking.

## 4. Design: the screen (M41.1)
```
┌──────────────────────────────────────────────────────────────────┬──────────────────────────────┐
│ ┌────┐ [Find a thing or a detail]  [+ Add thing] [+ Add relationship]  [Tidy up] [Fit] [- 100% +] │
│ │ ○  │                                                           │ Relationship                 │
│ │Thing                 REPORTS TO                                │ Details | YAML / JSON | …    │
│ │ ↗  │   ( Employee ) ────────────▶ ( Manager )                  │ Employee [reports to] Manager│
│ │Link│     6 details  •            a kind of Employee            │ From      Employee           │
│ └────┘                └ pull from any dot                        │ To        Manager            │
│                                                                  │ Matched on  MgrID  →  EmpID  │
│  Pull a line from a dot to another circle, or to empty space.    │ One or many  ◉ one ○ many    │
│                                                                  │ [Confirm relationship]       │
└──────────────────────────────────────────────────────────────────┴──────────────────────────────┘
```
- **Connector dots.** A circle shows four dots (top, right, bottom, left) while the pointer is over it, while it is selected and while it has the keyboard focus. Today it shows one. Pulling from any of them draws the line; letting go on a circle links the two, and on the same circle makes a loop. Click, then click, still works. The line leaves and arrives at the nearest side, as today.
- **Let go on empty space:** a small menu opens there: **New thing here**, **The same thing in another part** (§5), **From a table or file**. The node appears at that place with the relationship already drawn. Esc draws nothing.
- **After the drop** the relationship is selected and its panel is open with the cursor in the wording ("reports to"). It is a draft, dashed, until confirmed. Nothing else is asked first: a line with no wording and nothing to match on is allowed, as today, and its panel says what is missing.
- **The direction is the one drawn** when the target is a part of the same thing (§5). Elsewhere today's rule stays: NeuRail turns the arrow round when the other side holds the value, and says so.
- **The palette,** a narrow strip on the canvas's left, as a drawing tool has: **Thing** (drag it onto the canvas, or click to add one in the middle; its name is typed in place) and **Link** (click it, then the first circle, then the second). It is a second door to what the menu and the dots do, for people who look for shapes first.
- **Add relationship,** beside Add thing and in each thing's panel under Links: From, the wording, To, Matched on. To can be the same thing or "a new thing". It makes the same draft the drag makes.
- **Words.** The screen keeps "thing" and "link" everywhere they are today, so help and screens don't split in two. Only the new button says "relationship", because that is the word people look for; the link's panel title becomes "Relationship". *(My call. The owner's messages say node and relationship; renaming every screen is a change of its own.)*
- **The Data Table card's view** gets one line and one button under its title: "This is what NeuRail read from the source. To add things and relationships, use an ontology." The button opens the ontology the widget names, or else makes one from this source and opens it, and comes back to the project afterwards (`OntologyMapLaunch` does this today for the Data Map).
- **Keyboard:** Tab reaches a circle's dots; Enter starts a line, the arrow keys choose the other circle, Enter ends it (today's). New: with a line started, **N** makes a new thing at a free place. The palette's two tools are buttons.
- **Help:** `docs/help/ontology-map.md` gets "Add a relationship" first under "Draw a link", and the picture of the dots.

## 5. Design: a role as its own node (M41.2)
### 5.1 What it is
A **part** of a thing: the same rows seen in one role. *A Manager is an Employee that another Employee reports to.* It is a node of its own with its own name, description, other names and colour ring. Its rows are **the rows of its thing that the link points at**, and nothing else decides them.
```yaml
classes:
  Employee:
    slots: [emp_id, first_name, last_name, salary, manager]
    annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
  Manager:
    is_a: Employee
    description: An Employee that other Employees report to.
    aliases: [boss, line manager]
    annotations: { neurail.role_of: manager, neurail.status: confirmed }
slots:
  manager:
    range: Manager        # was Employee
    title: reports to
    annotations: { neurail.column: MgrID, neurail.status: confirmed }
```
- `is_a` is LinkML's own "is a kind of". `neurail.role_of: <link>` is the one new key: the name of the link whose far end this node is.
- **It names no source, table or column.** Where it lives is where its thing lives. M42 has nothing to move for it.
- **It names the link, not a column,** so when M42 lets a link match on every part of a key, a role follows with no change.
- It has every detail and link of its thing (a manager has a salary, and reports to a manager). It may add other names and a description. It can't add details of its own or change what is Confidential: the thing's labels apply. Both are errors with a fix.
- The link that points at a role can be confirmed as soon as the role's thing has data and an ID: the role needs no data of its own. Confirming the link confirms the role with it.
- A class with `is_a` and no `neurail.role_of` is today's YAML-only kind and behaves as today.
- **Owner to check (my call):** a Manager is only an employee someone reports to. The other reading, "every employee under another name", is what the far end's name on a loop already gives, so it gets no node.

### 5.2 On the screen
- **From a loop, one step.** A link from a thing to itself has, in its panel, **Show the far end as its own node**. The loop opens into two circles: Employee → REPORTS TO → Manager. The new node takes the far end's name, and the link's other names stay on the link. **Fold back** on the node undoes it. Each is one undo step.
- **By drawing.** Pull a line from Employee to empty space, pick **The same thing in another part**, type "Manager". Then word the line and pick MgrID under Matched on. This is the owner's example in three moves.
- **Add thing** gains **A part of a thing on the map**, for the same without a line. Until a link points at it, the node is a draft that says "No rows yet: draw a relationship to it."
- **How it is drawn:** an ordinary circle in its thing's colour with a second ring, and "a kind of Employee" under its name. The thin "is a kind of" arrow isn't drawn for a role, so the picture is exactly the two nodes and the one arrow; the line under the name says the rest. After Check on data the line reads "9 of 60 Employees" (sample numbers, here and in §8).
- **Its panel** says, first: "A Manager is an Employee that another Employee reports to." Then name, description, also called, its thing's details (read-only here, with "edit on Employee"), its links, Fold back.
- **Tell the map** learns one sentence: *show the manager as its own thing*.

### 5.3 What Chat and the reads do
- **Context pack:** `- A Manager is an Employee that another Employee reports to.` and `- Each Employee reports to → one Manager (match Employee.MgrID with Manager.EmpID)`.
- **A question touches the role** by its name and other names, so "list the managers" plans a read of Manager.
- **A read for the role** gives its thing's confirmed details for the rows whose ID is among the link's values. On a database it is one statement, built where statements are built today, and it passes QueryGuard like them. From CSV and Excel it is taken from the rows read, and a cut table says so, as today.
- **QueryGuard:** the table stands for Employee and Manager. A self-join passes because a confirmed link connects two things on the table, which is today's rule.
- **The Hub's join and totals:** a link to a role matches as a link to its thing does. "How many managers" counts the role's rows.
- **Check on data:** how many rows the role holds, and, as today, how many link values find no row.
- **Try a question** lights Employee, the arrow and Manager.

## 6. Core and API changes (for the owner's OK)
All additive.
1. `OntologyAnnotations.RoleOf` (`neurail.role_of`).
2. `OntologyDocument`: a way to ask a class for its role (its thing and its link); `HomeOf` gives a role its thing's home. Only a class with `neurail.role_of` is affected.
3. `OntologyThingRead` gains how a role's rows are chosen (an init property); `OntologyQueryRule.ReadOf` fills it; the reads behind `DataTableQuery.Thing` follow it.
4. `OntologyContextPackBuilder`: the role's line, `Touched` by a role's name, its planned read.
5. `OntologySampleReport`: the row count of a role, beside the count of values it has for a thing made from a column.
6. Validator, new codes in the FCH71xx and FCH72xx ranges: `neurail.role_of` without `is_a`; it names no link, or a link that doesn't point at this role; the role names a source or table of its own; it adds details; it lowers a label; a role of a role.
7. No package, no migration, no change to the workflow file, `formatVersion` or widget contracts. Client only: one new call from the canvas module to .NET (a line let go on empty space).

## 7. Approaches considered
**Adding and connecting**
- **A. Make the gestures a drawing tool has, on the canvas there is (chosen):** dots on four sides, a line to empty space, a palette, one button. The canvas already draws and links; this is mostly showing it. The owner asked for exactly this.
- B. A select tool and a connector tool to switch between, as older diagram tools have. A mode is one more thing to learn, and the wrong one is always on.
- C. A form only (Add relationship). Quick to build, but it is filling in a form, not drawing. Kept as a second door.

**Manager as its own node**
- **A. A kind (`is_a`) whose rows a link decides (chosen):** one key, standard LinkML around it, no source in it, right answers to "list the managers".
- B. A second thing on the same table with every row. The model allows it today, but "list the managers" returns everyone, and M42 would have to match one table to two things.
- C. A kind with a rule written by the user (`IsManager = 1`). More general, but it puts query text in the ontology, which QueryGuard would have to police. Later, if a use case asks.
- D. Keep the loop and the far end's name. It works today and is not how the owner sees his data.

## 8. Milestones
Size by the owner's rule of 2026-12-20. Neither needs M40 or M41; they sit before M42 so that M42's migration and its several-column match are built on the final shape of a link's panel.
| M | Adds | Demo |
|---|---|---|
| M41.1 | Four dots; a line to empty space; the palette; Add relationship; the note and button on the Data Table card's view; help | On the HR demo, pull a line from Employee to empty space, name the new thing Department, word the line "works in": no menu was opened. From a Data Table's card, the button opens the editor and comes back |
| M41.2 | §5 and §6: the role in the model, the reads, QueryGuard, the pack, Check on data; the node, its panel, Show the far end as its own node and Fold back; security review | Employee and Manager as two nodes from `hr.db`. Check on data: "9 of 60 Employees". A Conversation on a Hub answers "list the managers" and "who reports to Priya Shah?". Salary is masked on both |

## 9. Left to the builder
- Where exactly the dots sit and how they look, within the theme; the palette's look.
- The exact text of messages and the numbers of the new codes.
- How the role's statement is written for each database engine.
- Whether "Show the far end as its own node" is also offered on a link between two different things (Flight departs from Airport: "Departure airport"). The model allows it; offer it if it costs nothing extra.
- The tests, by the plan: at least the round trip of a document with a role, every fixture unchanged, the role's read through QueryGuard, masking on a role, a self-join with and without the confirmed link, fold and unfold as one undo step each, and the keyboard path of a line to a new thing.

## 10. Calls made in this design, for the owner to check
1. A Manager is only an employee someone reports to (§5.1).
2. The screen keeps "thing" and "link"; only the new button and the panel title say "relationship" (§4).
3. Two milestones, M41.1 and M41.2, in place of one (§8).
4. A role can't have details of its own or its own labels (§5.1).
5. Moving an arrow's end by dragging is left out (§2).
