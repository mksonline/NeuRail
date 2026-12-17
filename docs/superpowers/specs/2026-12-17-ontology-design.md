# Ontology: describe your data and how it connects (design)

- **Status:** design agreed with the owner in a brainstorming session, 2026-12-17. Planned as **M11.2** (Iteration 2, Data), after M11 (data widgets) and M11.1 (flow shapes) of `docs/iteration/iteration_2_2026-12-14.md`; the Live Terminal follows as **M12**.
- **Owner decisions:** see §8. **Decision record:** DEC-069 (Proposed until M11.2 starts).
- **Integration:** §10 lists the edits to the iteration-2 document, ROADMAP, WIDGET_CATALOG and DECISIONS, applied on `iteration/2-data`.

## 1. Intent and the why
A workflow can link several sources (Data Table for structured data, Data Source for files in a Document Store) into one Chat or Assistant widget (fan-in, see `WIDGET_CATALOG.md`). Each source can describe its own data, but nothing can tell how one source relates to another: that `orders.customer_id` in a database is the same customer as `customerRef` in a folder of contracts.

The **Ontology** lets a user describe what their data means and how it connects, **a little at a time, while building a workflow**, and lets the Chat or Assistant use that description to route each part of a question to the right source, join results on confirmed relations only, and use the user's business words consistently. It also keeps prompts small (P13): the model gets a compact description, not whole schemas.

It is for two kinds of people at once:
- **Non-technical users**: describing data is a conversation and drawing relations is drag and drop. They never see a schema language.
- **Advanced users**: they edit the same ontology as YAML or JSON in a published standard, with continuous validation.

## 2. Goals, non-goals and anti-goals
**Goals**
- G1. Simple view: describe a source in plain words and draw relations between sources on a map; no technical vocabulary.
- G2. Advanced view: the same ontology as YAML or JSON (LinkML subset), switchable instantly, with live diagnostics.
- G3. One model, two views: an edit in either view shows in the other at once; nothing is lost switching views or formats (golden rule 5).
- G4. Progressive: four optional levels (Discovered, Named, Linked, Ruled); each adds value on its own.
- G5. Shared: an ontology belongs to the workspace and is reused by every workflow that references it.
- G6. Chat and Assistant consume a compact, merged *context pack* built from the ontologies of the sources linked to them.
- G7. Delightful: the Data Map is the best-looking surface in NeuRail (§6).

**Non-goals (M11.2)**
- OWL reasoning, a triple store or a SPARQL endpoint.
- Versioned shared ontologies (owner decision Q-O4: edit in place with a warning; versions later).
- Editing source data. Writing back to databases.
- Exports to OWL, SHACL and JSON-LD (ROADMAP); JSON Schema export is in scope only if it falls out of the validator for free.

**Anti-goals (a failure even if it works)**
- A user must learn ontology words to get value.
- Chat or Assistant joins two sources on a relation nobody confirmed.
- An ontology holds a connection string, a credential, a secret or sample rows (golden rule 4; same rule as `$var:`, `$api:`, `$store:`).
- Switching views or YAML/JSON silently drops anything.
- The Data Map feels like a database admin tool.

## 3. Constraints
- Pure .NET 10; `NeuRail.Core` stays WASM-safe (no ASP.NET, EF or provider SDKs). Licences MIT, Apache-2.0, BSD only.
- Workflow JSON keeps `formatVersion` 1: widgets refer to an ontology by name (`$onto:`), so the workflow file changes only additively.
- Human-editable import and export with line and column diagnostics (P8).
- Offline and local-first (P11): discovery and suggestions work with a local LLM or none (heuristics only).
- Every endpoint authorized and scoped to the workspace; input size-limited (an ontology document gets caps like DEC-064).

## 4. Approaches considered
**Format advanced users edit** (owner asked for the most widely used, very simple standard with instant YAML↔JSON):
- **LinkML subset (chosen).** A LinkML schema *is* a YAML or JSON document, so conversion is lossless under §5.4's rule; classes, slots, ranges, cardinality, identifiers, aliases and imports map to tables, graphs and documents. Caveat stated to the owner: it is the simplest real *standard*, not the most adopted one; adoption is covered by exports later.
- OWL/RDF (Turtle) + SHACL: most official, too hard for the audience, awkward to sync with a drawing.
- JSON Schema + JSON-LD context: very widely used, weak at relations between things and cardinality.
- NeuRail-only JSON: full control, not a standard.

**Where relations live:**
- (a) a Data Map widget per workflow: discoverable, but work is lost between workflows.
- (b) a workspace Ontologies page only: reusable, invisible while building.
- **(c) both (chosen):** the Data Map widget on the canvas is a view onto a shared workspace ontology; the Ontologies page edits the same thing.

**Where the code lives** (owner: "move Ontology to Core"):
- **Model, parser, writer, validator and context-pack builder in `NeuRail.Core` (chosen).** WASM-safe, so the browser validates on every keystroke without a server round trip, the server re-validates the same way on save and run, and community widgets can read ontologies through a public contract.
- Server-only service: simpler Core, but the editor would wait on the network for feedback.

## 5. Design
### 5.1 Concepts and names
| Thing | What the user sees | Under the hood |
|---|---|---|
| Data Table (M11) | structured source: table, view, SQLite, SQL Server, CSV, Excel, parameterized query | widget; owns a `$onto:` field |
| Data Source (M10) | files in a Document Store | widget; owns a `$onto:` field |
| **Ontology** | "what your data means", on the Ontologies page | workspace resource, LinkML-subset document, referenced as `$onto:<name>` |
| **Data Map** (new widget) | a map of the things in your linked sources and how they connect | widget: sources in, `ontology` out; opens the Data Map editor over the shared ontology |
| Thing | a card such as Customer, Order, Contract | LinkML class |
| Detail | a field on a card: name, city | LinkML slot |
| Link | a line between two things: "Each Order belongs to one Customer" | slot whose range is another class, with cardinality |
| Where it lives | "dbo.orders in Sales DB" | `neurail.*` annotations (§5.4) |

The catalog names stay as they are (owner decision Q-O1): structured data is **Data Table**, files are **Data Source**.

### 5.2 The four levels
1. **Discovered** (automatic). When a source is linked, NeuRail drafts its part of the ontology: tables, keys and foreign keys from a database; columns and types from CSV and Excel; entities proposed by the LLM from a small, redacted document sample (or nothing, offline without a model). Drafts show as faded cards marked *draft*.
2. **Named.** The user confirms or edits a plain-language sentence per thing ("One row per customer: name, city, signup date"), gives business names (`cust_mstr` → Customer) and synonyms (client, account holder).
3. **Linked.** The user drags from one thing to another; NeuRail turns the line into a sentence to confirm and checks it on a sample ("matched on customer number, 97% of values line up"). NeuRail may suggest links (key-name match, value overlap) as dotted lines. **Only solid, confirmed links reach Chat or Assistant.**
4. **Ruled** (optional). Plain-language rules ("every Contract has exactly one Customer") stored as cardinality and required flags; checked on samples.

### 5.3 Shared edits and reset to suggested
An ontology is shared by name across the workspace. Saving a change to a thing or link that other workflows use shows "This changes 3 workflows: …" first, then edits in place (owner decision Q-O4). Versioning is ROADMAP.

**Reset to suggested** (owner, 2026-12-17). Whatever the user changes, they can fall back to what NeuRail suggested:
- **The suggestion is kept apart.** Each time Discovered runs (when a source is linked, or on *Refresh suggestions*), NeuRail stores its draft as the ontology's *suggested baseline*, separate from the user's document, so the YAML stays clean and the baseline never leaks into exports unless asked.
- **Reset at any scope:** one detail, one thing, one link, everything from one source, or the whole ontology. In the Simple view it is *Reset to suggested* on the card's or line's menu; in the Advanced view a *Compare with suggested* diff with per-block *Use suggested*.
- **Discard unsaved changes** returns to the last saved version; it is separate from reset.
- **What reset does:** it replaces only the chosen scope with the baseline; links the user added that the baseline doesn't have are kept unless the scope is the whole ontology, where the user chooses keep or remove. A reset is an edit like any other: it shows the same affected-workflows warning before saving and can be undone at once (one step).
- **Things NeuRail never suggested** (added by hand) have no reset; the menu says so.
- **When the suggestion moves on** (the source changed and Refresh found something new), cards show a quiet "NeuRail has a newer suggestion" dot; the user's edits are never overwritten without a reset.

### 5.3a User-friendly helpers (owner, 2026-12-17; in M11.2)
- **Edit by typing.** A box on the Data Map takes plain sentences ("a customer can have many contracts", "call cust_mstr Customer"); NeuRail turns each into a proposed change shown on the map, which the user confirms or rejects. Works with a local LLM; offline without a model it understands a small fixed grammar ("X has many Y", "rename X to Y").
- **Explain before acting (on a button).** *Explain* on Chat, Assistant and Data Map shows in plain words what would happen for a question, without running it: the sources asked, the links used, and the query with its parameters. Nothing runs until the user presses *Run*.
- **Peek at real data.** A popup on hover or focus of a card shows up to three sample rows; on a link, one matched pair and the match percentage. Confidential details are masked in the popup (§5.5b).
- **Why?** Every warning and error has a *Why?* that explains it in one or two sentences, with a one-click fix where there is one.
- **Health dots.** Data Table, Data Source and Data Map show a dot on the canvas: green (described, no problems), amber (drafts left or warnings), red (errors). The tooltip says what to do next.
- **Changes in colour.** Unsaved changes, and differences from NeuRail's suggestion, are coloured on the map and in the editor: added (green), changed (amber), removed (struck through, red), with a legend; colours also have icons and text so they never rely on colour alone. A source change found by Refresh shows as "new in source" (blue).

### 5.4 The document (Advanced view)
LinkML subset, YAML or JSON, one document per ontology. Supported: `id`, `name`, `description`, `imports` (other workspace ontologies by name, and `linkml:types`), `default_range`, `classes` (`description`, `aliases`, `is_a`, `slots`, `slot_usage`, `annotations`), `slots` (`description`, `range`, `identifier`, `required`, `multivalued`, `minimum_cardinality`, `maximum_cardinality`, `pattern`, `annotations`), `types` (built-ins only), `enums` (`permissible_values`). Anything else is reported as unsupported (warning), kept and written back unchanged.

**Where things live:** LinkML has no physical mapping, so NeuRail uses namespaced annotations, R2RML-inspired: `neurail.source` (a `$store:` or Data Table connection reference by name), `neurail.table`, `neurail.column`, `neurail.label` (graph), `neurail.path` (document field or JSON path), `neurail.status` (`draft` or `confirmed`), `neurail.match` (last measured overlap). Never a connection string or credential: a value that looks like one is an error.

**YAML↔JSON rule:** no YAML anchors, aliases, merge keys or custom tags (error); comments are not kept, so the editor warns on the first comment and suggests `description`. Under this rule the two formats round-trip exactly; a test proves it on every fixture.

```yaml
id: https://neurail.local/onto/sales
name: sales
description: Customers, their orders and their contracts.
imports: [linkml:types]
default_range: string
classes:
  Customer:
    description: One person or company that buys from us.
    aliases: [client, account holder]
    slots: [customer_number, name, city]
    annotations: { neurail.source: sales-db, neurail.table: dbo.cust_mstr, neurail.status: confirmed }
  Order:
    description: One purchase by one customer.
    slots: [order_number, customer, total]
    annotations: { neurail.source: sales-db, neurail.table: dbo.orders, neurail.status: confirmed }
  Contract:
    description: A signed agreement with a customer.
    slots: [contract_id, customer]
    annotations: { neurail.source: $store:contracts, neurail.status: draft }
slots:
  customer_number: { identifier: true, annotations: { neurail.column: cust_no } }
  order_number:    { identifier: true }
  contract_id:     { identifier: true }
  name: {}
  city: {}
  total: { range: decimal }
  customer:
    range: Customer
    required: true
    multivalued: false
    annotations: { neurail.status: confirmed, neurail.match: "0.97" }
```

### 5.5 Continuous validation
Runs in the browser on every change (debounced) and again on the server on save and run, with the same code. Codes are **FCH7xxx**, added to `WORKFLOW_FORMAT.md` with a test each; every message is plain language, and the Simple view shows the same issues as hints on the card or line they belong to.

| Layer | Examples | When |
|---|---|---|
| 1. Syntax | invalid YAML or JSON; unknown or unsupported key; anchors or tags; wrong value type | every keystroke |
| 2. References | undefined class, slot, range or import; duplicate names; a link to a class with no identifier; `neurail.source` naming a source that doesn't exist; a column that the source doesn't have | every keystroke (source metadata cached) |
| 3. Contradictions | cardinality that disagrees between `slots` and `slot_usage`; `is_a` cycle; min > max; joining a number to text; two identifiers on one class; an alias used by two things | every keystroke |
| 4. Real data | sample rows break a rule ("12% of Orders have no Customer"); a link's overlap fell below 50% | on demand and on save, never blocking typing |

Caps like DEC-064: document size, classes (500), slots (2000), imports depth (5), issues listed (200).

### 5.5a Safe queries: SQL and Cypher (owner, 2026-12-17; in M11.2)
Generated queries never reach a database as typed. Every query, from a template or written by the model, goes through one gate in Core (`QueryGuard`, per dialect: SQLite, SQL Server, Cypher), which parses it and returns warnings and errors with FCH7xxx codes, shown with ⚠ and ⛔ in the editor, in *Explain* and in the run trace.

**Errors ⛔ (strictly not allowed; the query never runs):**
- Anything but a read: only `SELECT` (with `WITH` and set operations) for SQL; only `MATCH`/`OPTIONAL MATCH`/`WITH`/`WHERE`/`RETURN`/`ORDER BY`/`SKIP`/`LIMIT`/`UNWIND` for Cypher. No `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `CREATE`, `SET`, `REMOVE`, `DROP`, `ALTER`, `EXEC`, `CALL` procedures, `LOAD CSV`, `apoc.*`, transactions or `PRAGMA`.
- Queries that build queries: dynamic SQL (`EXEC(@sql)`, `sp_executesql`), string concatenation into identifiers, Cypher string-built labels.
- Injection shapes: more than one statement; comments hiding code; literal values where a parameter is required (values must be `@name` / `$name`, filled by NeuRail, never pasted in); system tables and catalogs.
- Anything outside the confirmed ontology: a table, column, label or relationship type that isn't a confirmed thing, detail or link (drafts don't count); a join on a link that isn't confirmed.
- Confidential details returned to a cloud model.

**Warnings ⚠ (likely accidental; runs, but shown):** no `LIMIT`/`TOP` (NeuRail adds the workspace row cap); `SELECT *`; a join likely to multiply rows (many-to-many with no filter); a filter on an unindexed column of a large table; a cross product; comparing a number to text; a date filter without a range.

**Always:** read-only connection or transaction; row cap and time limit per query; parameters bound by NeuRail; templates (the Data Table's Parameterized Query) are preferred, and free-form generated queries can be switched off per workspace. Document text is untrusted data and can't change the plan.

### 5.5b Sensitive data: how it is captured, hidden and reviewed (owner, 2026-12-17; in M11.2)
**Labels.** Public, Internal (default), Confidential: the labels Document Stores already use. They move into Core as one shared `Sensitivity` type, replacing the two copies in Infrastructure and Web.Client (rule of two).

**Captured in three places, each with one job:**
1. **The system suggests.** Discovery flags likely-sensitive details from column names (email, phone, SIN/SSN, salary, birth date, address, card, password, token) and from sample values (email, phone, card-number and government-ID patterns). A flagged detail gets a 🔒 chip and counts as Confidential until a user lowers it (safe by default).
2. **Data Table and Data Source set a floor** for the whole source with one dropdown, as Document Stores do today.
3. **The Ontology is the record** per detail: `neurail.sensitivity: confidential` (Simple view: the 🔒 on the card). `QueryGuard`, Peek, Explain, the context pack and the trace all read it from here.

Effective label = the stricter of the source floor and the detail's label.

**Users can override** what the system suggested, in both directions, including lowering a 🔒 or a source floor. A lowering asks for a short reason, is audited (who, when, from, to, why) and is written into the document as `neurail.sensitivity_override: { from: confidential, reason: "…" }` so it shows in diffs and reviews.

**Masked or redacted in every display during execution:** the Live Terminal and trace entries, Step Inspector inputs and outputs, Explain, Peek, output previews, run history in Executions, logs and exports. Confidential values show as `••••` with the detail name (for example `email: ••••@••••`); they are redacted at the source (in `WidgetBase.RunAsync`'s trace and preview path and in `QueryGuard`'s results), never only hidden by the UI. Confidential values are never sent to a cloud model; Internal values go to cloud models only if the workspace allows it.

**A constant warning for reviews.** Every lowered label keeps a warning (FCH7xxx, severity warning) that can't be dismissed or suppressed while the override stands. It shows:
- on the card and in the Data Map's problems list, and on the widget's health dot (amber at least);
- in Check, in Explain and at the start of every run's trace;
- in a machine-readable report for peer review and quality tools: Check can export **SARIF 2.1.0** (the OASIS standard that SonarQube, GitHub code scanning and Azure DevOps import as external issues), plus a plain JSON summary. A CLI form for CI is ROADMAP; in M11.2 the export is a button on Check and an authorized API endpoint.

### 5.6 Core contracts (DEC-069, owner OK needed at M11.2 start per golden rule 1)
In `NeuRail.Core`, namespace `NeuRail.Core.Ontology`, all additive:
- `OntologyDocument` and its parts: an immutable model that keeps unknown keys for round-trip.
- `OntologySerializer`: reads and writes YAML (YamlDotNet) and JSON (System.Text.Json) with line and column positions.
- `OntologyValidator` with `IOntologyRule` (extension point: a community package can add rules) and the built-in rules for layers 1–3.
- `IOntologyIntrospector` (contract only): drafts classes from a source. Implementations live in Infrastructure: SQLite, SQL Server, CSV/Excel, Document Store (LLM-assisted).
- `IOntologySampleChecker` (contract only): layer 4 and link overlap; implementations in Infrastructure.
- `OntologyDiff`: compares the document with the suggested baseline per class, slot and link, and applies a chosen scope back (reset to suggested).
- `OntologyContextPackBuilder`: merges the ontologies reaching a Chat or Assistant, keeps confirmed links only, selects the things a question touches (by name and alias; by embedding when M10's Embedding Model is linked) and renders compact text within a token budget.
- `QueryGuard` with `IQueryDialect` (SQLite, SQL Server, Cypher): parse, check against the confirmed ontology and the rules in §5.5a, bind parameters. Dialects that need a parser package ask first (golden rule: packages).
- `OntologyReference` and the `$onto:` reference kind, alongside `$var:`, `$api:` and `$store:` (DEC-041–043).

### 5.7 Run time
Data Map passes an `ontology` value downstream. Chat and Assistant, when one or more ontologies reach them, add the context pack to the system prompt, use it to route sub-questions per source, and only join results across sources on confirmed links. The Step Inspector shows the context pack that was sent, so users can see what the model was told.

### 5.8 Provision for the Live Terminal (M11.2 adds the plumbing; M12 adds the terminal)
Owner, 2026-12-17: widgets send what they do to a live terminal, and breakpoints are common to all widgets. Both go into the base widget so no widget writes this by hand (golden rule 3).
- **Trace in the base.** `WidgetBase.RunAsync` (the sealed lifecycle, DEC-044/056) already wraps every run; it now also emits trace entries for start, inputs (previews, redacted), outputs, timing and failure. Widgets add their own moments with one protected call, `Trace(kind, message, details)`, where kind is `Step`, `Input`, `Output`, `Decision`, `Query`, `Warning`, `NeedsYou` or `Info`, and details is a small structured object (never secrets: the same redaction as Step Inspector previews).
- **Run event.** A new `TraceRaised(WidgetId, TraceEntry)` run event (additive to `RunEvent`) travels on the existing SSE stream and is stored with the run, capped per run, so Executions can replay it. The Step Inspector's Console shows the entries as plain lines until M12.
- **Breakpoints in the base.** `IWidgetContext` gains a breakpoint gate; `RunAsync` awaits it before `ExecuteCoreAsync` and widgets can mark inner checkpoints with `await CheckpointAsync(name)` (for example before running a query or after choosing sources). In M11.2 the gate is a no-op by default and breakpoints are saved on widgets (workflow JSON, additive, round-trip tested); M12 makes them pause.
- **Widgets adjusted in M11.2:** Data Table, Data Source, Data Map, Chat and Assistant emit `Decision` and `Query` entries (sources chosen, links used, query with parameter names and values redacted per sensitivity) and checkpoints; existing widgets get the base entries for free and are checked by a descriptor test.

## 6. Frontend design (owner: "awesome frontend design")
Direction: **a calm, living map, not a database diagram.** It stays inside the owner's Figma design and the shared `MudTheme` (they win), and uses the Frontend design skill when the milestone builds it.
- **Cards as characters.** Each thing is a soft card with an icon chosen from its meaning (person, receipt, document), its business name large, a one-line meaning beneath, and a small source chip ("Sales DB", "Contracts folder") in the source's colour. Draft cards are faded with a dashed outline and a quiet *Confirm* button.
- **Lines that read as sentences.** Confirmed links are solid curves with a pill label: "belongs to · one". Suggested links are dotted, slowly breathing, with ✓ and ✕ on hover. Hovering a line shows the match ("97% of order rows find their customer") as a small bar.
- **Drawing a link** snaps magnetically like the workflow canvas; on release a sentence builder pops up: *Each [Order] belongs to [one ▾] [Customer]*, matched on [customer number ▾].
- **Progress you can feel.** A coverage ring in the header ("Your assistant understands 6 of 9 things") fills as cards are named and linked; a short, tasteful celebration when it reaches 100%, never confetti spam.
- **Try a question.** A docked box at the bottom: type a question, see which cards light up and which sources would be asked, before running the workflow.
- **Advanced view** slides in as a split pane (map left, editor right, both live). BlazorMonaco with YAML/JSON toggle, inline squiggles, hover help that explains each key in plain words, autocomplete for class and slot names, and a problems list; clicking a problem selects the card or line on the map, and selecting a card scrolls the editor.
- Motion is short and meaningful (150–250 ms, reduced-motion respected); keyboard-only users can add, link and confirm (accessible by default, `.claude/rules/ui.md`); dark and light themes both first-class.
- The canvas stays fast: CSS transforms, `@key`, no re-render per pointer move; the editor and map share one model in memory, synchronised on debounce.

## 7. M11.2 milestone (one session, ends in a demo)
**Adds:** `NeuRail.Core.Ontology` (§5.6) with FCH7xxx; the Ontologies workspace page (list, create, import, export YAML/JSON); reset to suggested and discard (§5.3); the `$onto:` picker on Data Table and Data Source; the Data Map widget and editor (Simple and Advanced views, §6); introspectors for SQLite, SQL Server and CSV/Excel; the LLM-assisted Document Store introspector; sample checks; the context pack in Chat and Assistant with the Step Inspector view; the helpers in §5.3a; `QueryGuard` (§5.5a); sensitivity capture, masking, overrides and the SARIF export (§5.5b); the trace and breakpoint plumbing in the base widget (§5.8).

**Demo:** link Data Table (invoices, SQLite) and Data Source (contracts folder) into a Data Map; the map drafts Customer, Invoice and Contract; the user names them, drags Invoice → Customer and Contract → Customer and confirms; Advanced view shows the YAML, a typo in a range is underlined at once with FCH7xxx; switching to JSON and back changes nothing; Chat answers "total invoiced for customers whose contract renews in March" by asking both sources and joining on the confirmed links; the Step Inspector shows the context pack.

**Packages (owner OK in principle, Q-O3; licence check and `DECISIONS.md` rows at start):** YamlDotNet (MIT) in Core; BlazorMonaco (MIT, bundles Monaco, MIT) in Web.Client.

**Cut list if it runs long, in order:** the 100% celebration; Try a question; edit by typing beyond the fixed grammar; the LLM-assisted Document Store introspector (manual cards only); layer 4 checks on save (on demand only).

## 8. Owner decisions (2026-12-17)
| # | Question | Answer |
|---|---|---|
| Q-O1 | Names for the structured widget | Keep the catalog's **Data Table**; files stay **Data Source**. |
| Q-O2 | Where the Ontology goes | A new milestone after M11 and M11.1 (flow shapes), now **M11.2**; M11 and M11.1 unchanged. |
| Q-O3 | New packages | **YamlDotNet + BlazorMonaco** (both MIT), licence-checked at M11.2 start. |
| Q-O4 | Edits to a shared term | **Edit in place with a warning** listing affected workflows; versions later. Users can always **reset to suggested** (one detail, thing, link, source or the whole ontology) and discard unsaved changes (§5.3). |
| Q-O5 | Standard | **LinkML subset**, YAML and JSON, instant lossless conversion. |
| Q-O6 | Where relations live | **Data Map widget as a view onto a shared workspace ontology** (assumed in the session; confirm at M11.2 start). |
| Q-O7 | Where the code lives | **`NeuRail.Core`** for model, serializer, validator and context pack; contracts for introspection and sample checks with implementations in Infrastructure. |
| Q-O8 | Frontend | §6 direction; owner's Figma design and theme win. |
| Q-O9 | Helpers in M11.2 | Edit by typing; Explain on a button; Peek popup; Why?; health dots; changes in colour (§5.3a). |
| Q-O10 | Safe queries | Errors for anything but reads, query-building queries and injection shapes; warnings for likely mistakes (§5.5a). |
| Q-O12 | Sensitive data | System suggests, source sets a floor, ontology records per detail; masked in every display during execution; users may override; a lowered label keeps a warning that can't be suppressed and is exported as SARIF for review tools (§5.5b). |
| Q-O11 | Live terminal | Trace and breakpoints in the base widget in M11.2 (§5.8); the Live Terminal itself in M12. |

## 9. Left to the builder
Exact class and file layout inside `NeuRail.Core.Ontology`; how the suggested baseline is stored (default: a second document column on the ontology row) and diffed; the FCH7xxx catalogue and messages; EF Core storage of ontologies (one row per ontology, document as text, workspace-scoped, audited like other resources); how many sample rows layer 4 reads (default 1,000) and value-overlap limits; the context pack's token budget default; icon choice for cards.

## 10. Integration into Iteration 2 (apply on `iteration/2-data`)
This spec was written on a branch made from `iteration/1-foundation`, before the M10/M10.1 work on `iteration/2-data` was pushed. Apply these edits there, in one docs commit, without changing M10–M11.1:
1. **`docs/iteration/iteration_2_2026-12-14.md`**
   - Owner decisions: add one row, "Q10 · Ontology and Live Terminal (owner, 2026-12-17)", pointing to this spec's §8 (Q-O1–Q-O12).
   - Goal and scope: add describing data and cross-source links (Ontology) and the Live Terminal; out of scope as in §2 here.
   - Demo script: add the ontology steps (Data Map drafts cards with 🔒, edit by typing, confirm a link with its match, Peek masked, Advanced view typo underlined, YAML ↔ JSON unchanged, reset to suggested, Explain with a parameterized query, a forced `DELETE` refused, a lowered 🔒 kept as a warning and exported as SARIF) and the terminal step (breakpoint, colour trace, step, continue, replay masked).
   - Requirements: a new section for M11.2 from §5.1–§5.8 (Core ontology, Ontologies page, Data Map, discovery, helpers, QueryGuard, sensitivity, trace and breakpoint plumbing) and one for M12 (Live Terminal: pretty print with colours, icons, indentation; Simple and Developer detail; pause, step over, step into; replay; redaction; absorbs the Timeline tab).
   - Core changes: §5.6 and §5.8 here (DEC-069, DEC-070), all additive, `formatVersion` 1.
   - Milestones: add `M11.2 | Ontology (this spec §7) | demo steps … | [ ]` and `M12 | Live Terminal with pause and step, replay; then the iteration's Definition of Done | … | [ ]`; the cut list gains §7's list.
   - Tests, security, docs, risks: from §5.5a, §5.5b and §7 here (QueryGuard corpus, redaction scan over every event type, security review after M11.2, packages YamlDotNet, BlazorMonaco, ScriptDom).
   - Progress log: a dated planning line.
2. **`docs/ROADMAP.md`**: rows M11.2 (Ontology) and M12 (Live Terminal) in Iteration 2; Storyboard becomes M13 and Media M14 (Iteration 3); the Step Inspector's Timeline tab → M12; "Already decided" lines for the Ontology and the terminal.
3. **`docs/WIDGET_CATALOG.md`**: the same rows in the Updated delivery plan; the iteration split reads Iteration 2 = M10–M12, Iteration 3 = M13–M14.
4. **`docs/DECISIONS.md`**: DEC-069 (Ontology in Core, LinkML subset, `$onto:`, Data Map over a shared ontology, edits in place with a warning and reset to suggested via `OntologyDiff`, the shared `Sensitivity` type with suggestion, floor, per-detail record, redaction at the source, audited overrides and an unsuppressible warning exported as SARIF 2.1.0) and DEC-070 (trace entries and breakpoints in `WidgetBase`, the `TraceRaised` run event, breakpoints saved on widgets, the Live Terminal in M12), both Proposed until M11.2 starts. Use the next free numbers if DEC-069/070 are taken by then.
