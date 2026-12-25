# Widgets, agents and the Hub: design

> **Status: approved by the owner in chat, 2026-12-25** (DEC-159 to DEC-166). Nothing here is built. Iterations 9 to 12 build it: M67, then M32 to M46 in `docs/ROADMAP.md`. Code facts are from reading `main` @ `409c004`, not from running it.
> **[Open]** marks a point the owner still has to settle; §11 lists them with the default.

## 1. Intent
Someone who has never written a prompt should be able to read a workflow from left to right and say what it does. Today's 27 widgets in 11 categories hold near-twins (Prompt Template and Brief, Text Output and End, LLM Chat and Agent) and one widget, Chat, that finds data, picks a model and writes the answer. After this work a workflow reads **Gather → Think → Shape**, with **Steer** to control it, and each widget has one job.

**The goal behind it:** real use cases with the owner, from the end of Iteration 10 (DEC-158, DEC-166). Each of the four iterations ends with one.

**Principles the owner set**
- AI is used only when it is needed.
- The person chooses a quality, not a model. No prices and no cost advice.
- Flexibility wins over rigidity, but security comes first (P2).
- One kind of data has one source of truth. When two sources disagree NeuRail does nothing; lineage is the user's responsibility.

**Not in this work:** lifting today's limits (§9), prices, ranking of sources, workflows as widgets (DEC-135).

## 2. The parts
| Level | What it is | Belongs to | Holds |
|---|---|---|---|
| Credential | the vault, like Azure Key Vault | workspace | a named secret |
| Assistant | the AI: Claude, Ollama, OpenAI-compatible | workspace | provider, address, models, the name of its credential |
| Data connection | where a database is | workspace | engine, server, database, how to sign in |
| Blueprint (an ontology) | what the data means | workspace | things, details, links, sensitivity; **no source** |
| Agent | a worker prepared for a kind of task | project | assistant, model, role, skills, tools, instructions |
| Brief | what to do this time | workflow | the task |
| Hub | the provider of knowledge | workflow | agent, Brief, data and Blueprint together |
| Output | what gets made | workflow | its own request, and a quality |

```
Variables ──► Brief ─────┐             ┌─► Conversation ─► Document
              Agent ─────┤             ├─► Table ─► Chart
Data Table ──────────────┼──►  Hub  ───┼─► Data (JSON, XML)
Data Source ─────────────┤             ├─► Document, Spreadsheet, Presentation
Blueprint ───────────────┘             └─► Image, Audio, Video
Data Table ─► Calculate ─► Chart           (ready data: no AI)
```

## 3. The widgets: 26 in four groups
| Group | Line under the header | Widgets |
|---|---|---|
| **Gather** | Bring in what you know | Variables, Data Source, Data Table, Blueprint, Calculate |
| **Think** | Put AI to work | Brief, Agent, Lead Agent, Hub |
| **Shape** | Turn it into what you need | Conversation, Table, Data, Chart, Document, Spreadsheet, Presentation, Image, Audio, Video, Save to Store |
| **Steer** | Decide, repeat and reach out | If / Else, For Each, Repeat Until, Set Variable, Run Tool, HTTP Request |

| Today | Becomes | Built in |
|---|---|---|
| Start, Text Input | Variables | M33 |
| Prompt Template, Brief | Brief | M32 |
| Text Output, End | gone: a widget shows its own result | M32 |
| Document Loader | Data Source | M32 |
| LLM Chat, Agent | Agent, which prepares a worker and runs nothing | M36, M37 |
| Chat | Hub, with a Conversation output | M37 |
| Extract | Table and Data | M38 |
| Data Map | Blueprint (a picker); its joined table moves into the Hub | M39, M43 |
| Document Writer, Spreadsheet Writer, Audio Narration, Doodle Video | Document, Spreadsheet, Audio, Video (names) | M34 |

Type ids stay (`flowchemy.*`, M80). Search finds the old words through `Keywords`.

**The panel** opens with every group collapsed when a project loads. **A card** can be collapsed: it keeps its icon, name, ports, links, run status and problem badge. A widget just added is expanded. A collapsed card opens by itself only when it needs an answer. The canvas toolbar has Collapse all and Expand all. The state is saved with the workflow like the viewport: it is left out of the content hash (DEC-153), so toggling makes no version and reruns nothing.

## 4. Gather
**Variables.** One row per variable. A value is typed here (this workflow only), asked before a run, taken from the project, or taken from the workspace's Variables page. Every widget reads `$var:Name`. The closest wins: run, workflow, project, workspace; a row says when it replaces another. A default may name a project or workspace variable. Types: text, long text, number, yes/no. Each variable is also an output of the widget, so it can be linked. Project variables are defined once, in the project's Configuration. No secrets: a key-like value is refused, as on the Variables page. Set Variable stays, since it works a value out during a run.

**Data Table** picks a data connection, or a store and file. Its **table description** (today's described source, DEC-132, DEC-133) also says which thing of a Blueprint it holds and which column is which detail (§6).

**Blueprint** picks one ontology of the workspace and gives it to the Hub. Giving the whole HR Blueprint when only Employees is linked is right: what is linked decides what can be read.

## 5. Think
**Brief:** the task, with `{name}` for linked inputs and `$var:Name` for variables; optional audience, tone, length and format, where an empty field adds nothing; a preview of the text the model gets; versions as today. Its own Variables setting goes: on upgrade its values are written into the text, unless a linked input of that name exists. "Improve my brief" is later.

**Agent** prepares a worker and runs nothing. The widget makes an agent of the project or picks one it has.
| Group | Properties |
|---|---|
| Identity | name, what it is for |
| Brain | assistant; model: Auto, or one model, pinned or latest |
| Behaviour | role and dials, instructions, creativity, thinking effort |
| Abilities | skills, tools |
| Limits | reply length, most steps, most tokens, ask before |

Agents can't be saved for other projects. An export or a template carries them; they name an assistant and never hold a secret. Tools keep every rule of DEC-138 to DEC-141: the project confirms them, the agent asks before a change, what isn't listed doesn't exist.

**A skill** is a named, reusable set of instructions with examples and checks that an agent lists. It is text: it runs nothing and gives no tool. **[Open: §11, 3]**

**Hub.** Inputs: Agent (optional), Brief, tables, knowledge, Blueprint, other text and files. One output, `hub`. It doesn't care what is made. It gives **access, not a dump**: an output takes what it needs.
- **What is linked is what can be read,** by table and not by connection (M67). A relationship counts only when both ends are linked. A question that needs more gets that as its answer: "Department is in the Blueprint, but its table isn't linked."
- **NeuRail joins, filters and totals; the model gets the result** (M39). Today Chat sends at most 200 rows of each table and leaves the matching to the model.
- **Data is read once per run,** so two outputs of one Hub give the same numbers.
- **Without an agent** it joins the linked tables along the Blueprint, for a Spreadsheet, Chart or Calculate, with no AI.
- **Without data** it is an ordinary conversation.
- **Linked to a text input** it answers its Brief in text.
- A project may name a default agent, used when none is linked.

**Joins** (M39): a row without a match stays, with blanks; several rows on one side give one row each, or a total; a link may match on more than one column (employee and year). `OntologyLinkKey` compares values as today: 7 and "007" match, "EMP-007" doesn't. A one-off match without a Blueprint is Calculate's.

**Lead Agent** shares a task among agents. How it draws its helpers once an Agent runs nothing is **[Open: §11, 2]**.

## 6. The Blueprint holds no source
- **The document** loses `neurail.source`, `neurail.table`, `neurail.column` and what depends on them. A thing says what it is; a link says "each Bonus belongs to one Employee, matched by Employee ID".
- **The match** lives with the table description: this table holds Employee, `EmpID` is its ID. NeuRail suggests it from names and aliases; a person confirms it once per table. Two tables may hold the same thing. The model never guesses a match.
- **Sensitivity follows the meaning:** a detail marked Confidential is masked in every matched column, before anything reaches a model. The stricter of the Blueprint's label, the description's tag and the floor wins, as today (DEC-133, DEC-134).
- **The wizard** ("Auto Ontology"): start from tables, documents, a sentence, an imported file or blank; review things, then links, then sensitive details; save. It reads once and keeps no tie. What it learned about a table is saved as that table's match.
- **Features that lean on a source today:** Refresh suggestions becomes Add from data (proposes only what is new); Reset to suggested uses the saved first draft; Check on data asks which table to check.
- **Migration:** each ontology's source details move to the matches of those tables; an imported old document gets the same. Nothing is dropped before the matches are written, in one transaction.

"Ontology" from here on means only the shared definition. The generated ontology of each Data Table (DEC-103) is its table description.

## 7. Shape
An output takes either the Hub (the agent works out the content) or ready data (shaped with no model). What to make, such as a summary, is written on the output. Outputs run the agent's loop: today's `CallLoop`, approvals and budgets move from the Agent widget into a base class for outputs.

| Output | Makes | From |
|---|---|---|
| Conversation | a window to keep asking | the Chat tab |
| Table | rows and columns | Extract |
| Data | JSON or XML with the fields you define, checked before it goes on | Extract |
| Chart, Document, Spreadsheet, Presentation | as today | today's widgets |
| Image | a picture or drawing | new |
| Audio, Video | narration; doodle video first | today's widgets |
| Save to Store | files in a store | as today |

- **Conversation:** what the agent makes stands beside the chat, each version kept. Outputs linked after it run when the person presses **Use this**; today every message starts a run of the whole workflow.
- **Show as result:** every widget has it, with an optional name. On by itself when the widget's main output isn't linked and it doesn't publish already; can be turned on in the middle or off at the end. Steps in a frame don't show by themselves.

## 8. Quality and the automatic model
**Quality** is set on each AI output: **Low**, **Standard** (default), **High**, **Best**.
| Level | What NeuRail does |
|---|---|
| Low | a light model, little effort |
| Standard | a mid-range model, normal effort, the result checked |
| High | more effort first, then a stronger model if the job needs it |
| Best | the strongest model allowed, high effort, and it reviews its own work |

**Auto** is fixed rules, not a model call: (1) what is allowed: Confidential data stays local (FCH5009), the project's allowed assistants, and never from a local assistant to a cloud one unless the project allows it; (2) what the job needs: each output declares its difficulty and abilities (JSON, tools, images); (3) the model and effort for the quality.
- The choice is kept between runs, shown with its reason, and changes only when the workflow or the available models change.
- Outputs of one Hub share a model where they can, so what a provider has already read is reused.
- A result that fails its check is tried once more: with a stronger model, or the same one told what was wrong.
- **One model only:** the level changes the effort alone (thinking effort where there is one, else smaller steps, more checking, a review).
- **Several local models:** the loaded one is preferred.
- A model without an ability the output needs is reported before the run.
- An advanced user fixes a model on the Agent or on one output. The Confidential check applies to that choice too.
- NeuRail ships a list of models with level, abilities and local or not. An unknown model gets a short test when its assistant is set up.

## 9. Credentials, assistants, connections; limits
- **Credentials** become the vault: a name and a secret. **API Keys merge into it;** `$api:Name` works as before, only in properties that send to a server, with its host binding and usage limits.
- **Assistants** gain provider, address and models; the role and prompt they hold today are copied into an agent in each project that uses them.
- **Data connections** hold engine, server and database. Signing in may use a credential, a login typed there (encrypted and left out of exports, as any secret), or none. NeuRail never forces a credential.
- **The guard that must survive the split:** today changing a credential's address asks for its secret again, so a key can't be redirected. A secret is bound to the address it was first used with; a new address asks again.
- **Limits stay as they are** (owner, 2026-12-25): 200 rows of a table for the model, 10,000 rows per table, 120 seconds per widget (600 with tools), 300 for a database read, 1,000 items per For Each, 10 agent steps (50 at most) and its token budget. When one cuts something, the result says so. When they are lifted, the person sets stop rules (time, records, errors; stop, or pause and ask) and NeuRail watches for no progress rather than long work.

## 10. What it means for the code
- **New data types** in Core: `agent`, `hub`, `data`. A `hub` value names what is linked and never holds a secret or a row.
- **`ModelWidgetBase`** gives way to a base class for outputs. Extract, Repeat Until's judge, Presentation and Audio Narration take an agent where they take an assistant today.
- **Ports that follow a property** are new (one output per variable). The roadmap had them as a candidate; Run Tool avoided them (DEC-059).
- **A migration that removes or retypes its node** is new: `WidgetMigrations.Apply` looks the node up by id after migrating it and expects to find it, and it numbers the result `FromVersion + 1` whatever the type.
- **Project file:** `configuration` gains variables and agents; a node gains Show as result and collapsed. All optional, so `formatVersion` stays 1.
- **Upgrades** work as today (DEC-099, DEC-104, DEC-120): shown when a workflow opens, stored only on Save.
- **The capability context (M49 to M51)** follows this work: its `Models` broker resolves an agent.

## 11. Open points
| # | Question | Default |
|---|---|---|
| 1 | The agent's token budget: the owner said nothing stops for cost, then that today's limits stay | It stays, as one of today's limits, until they are lifted |
| 2 | Lead Agent: its helpers are Agent widgets that run in its frame (DEC-145); an Agent will run nothing | Until M41 it works as today; then agents link into it, and the terminal and its card show who did what |
| 3 | What exactly a skill holds, and the first ones | Instructions, examples, checks; first: executive summary, data analysis, proofreading |
| 4 | Which providers make images and video | Images: the OpenAI-compatible images endpoint, no new package. Video: the owner's choice before M45 |
| 5 | The second use case | Chosen by the owner when Iteration 11 is written. The first runs in two passes: Iterations 9 and 10 |

## 12. Approaches considered
| Question | Taken | Not taken, and why |
|---|---|---|
| Where the output type is set | on output widgets linked to a Hub | One output type per Chat: a summary plus a table needs two runs. A list of outputs on one widget: it grows with every type. One widget per type with its own agent: the setup is repeated |
| Where the location of data lives | with the table | In the ontology (today): moving data edits its meaning, one thing has one home. In a separate mapping: one more thing to keep |
| Joining | in the Hub, along the Blueprint | A Join widget: nothing needs it that the Hub or Calculate doesn't do |
| Choosing the model | rules by quality | A model that routes: a call to choose a call, and a different answer each time. A price limit: the owner wants none |
