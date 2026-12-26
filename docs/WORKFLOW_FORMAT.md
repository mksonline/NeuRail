# Workflow file format (`*.flowchemy.json`)

> Target for Iteration 1, format version 1. Any change to the structure needs a format version bump and a migration (§6).

## 1. Goals (P8)
- **Readable and editable** in any text editor (Notepad++, VS Code): stable property order, indentation, short human-readable ids.
- **Complete:** everything the user configured on the canvas, and nothing secret.
- **Forgiving on import:** comments and trailing commas are accepted; every problem is reported with a location, an explanation and a fix.

## 2. Example
Comments are explanatory: exports contain none, imports accept them. Exports write one property per line; the layout below is compacted for the page.
```jsonc
{
  "$schema": "https://raw.githubusercontent.com/mksonline/NeuRail/main/docs/schema/flowchemy-project.schema.json",
  "format": "flowchemy.project",
  "formatVersion": 1,
  "name": "Hello World",
  "description": "My first NeuRail workflow",
  "configuration": {
    "agents": [ { "name": "Greeter", "assistant": "Local Ollama", "model": "llama3.2", "temperature": 0.7 } ]
  },
  "exportedAt": "2026-11-15T22:00:00Z",   // informational, ignored on import
  "exportedBy": "NeuRail 0.1.0",        // informational, ignored on import
  "workflows": [
    {
      "id": "main",
      "name": "Main",
      "widgets": [
        { "id": "name", "type": "flowchemy.start", "version": 2, "label": "Name",
          "position": { "x": 80, "y": 120 }, "properties": { "rows": [ { "name": "Name", "value": "World" } ] } },
        { "id": "greeting", "type": "flowchemy.brief", "version": 2,
          "position": { "x": 380, "y": 120 },
          "properties": { "brief": "Write a cheerful one-line hello to {input}." } },
        { "id": "agent", "type": "flowchemy.agent", "version": 2,
          "position": { "x": 380, "y": 340 },
          "properties": { "agent": "Greeter" } },
        { "id": "hub", "type": "flowchemy.hub", "version": 1,
          "position": { "x": 680, "y": 120 },
          "properties": {},
          "result": { "outputs": { "answer": "Greeting" } } }
      ],
      "links": [
        { "from": "name.name", "to": "greeting.input" },
        { "from": "greeting.prompt", "to": "hub.brief" },
        { "from": "agent.out", "to": "hub.agent" }
      ],
      "viewport": { "x": 0, "y": 0, "zoom": 1 }
    }
  ]
}
```

## 3. Structure
| Level | Field | Required | Notes |
|---|---|---|---|
| Project | `$schema` | no | editor validation hint |
| | `format` | yes | always `flowchemy.project` |
| | `formatVersion` | yes | integer; current = 1 |
| | `name` | yes | 1–100 characters |
| | `description` | no | |
| | `category` | no | up to 50 characters; groups projects on the Projects page (Q16) |
| | `configuration` | no | the project's Configuration (R1.24, DEC-058): `defaultAssistant` (up to 100 characters), `widgetTimeoutSeconds` (1–3600; a run uses the lower of it and the server's limit), and `credentials`, `assistants`, `stores` (at most 200 names each of up to 100 characters; absent = all the workspace's), and `variables` (DEC-169): at most 100 of `{ "name", "type", "value" }`, read as `$var:Name` by the project's workflows before the workspace's. They are in the file in clear: a value that looks like a secret stops the import (FCH3011). And `agents` (DEC-172), the project's agents, below. Absent when nothing is set |
| | `exportedAt`, `exportedBy` | no | informational |
| | `workflows` | yes | at least one |
| Workflow | `id` | yes | unique in the project; same rules as widget ids |
| | `name` | yes | |
| | `widgets`, `links` | yes | may be empty |
| | `frames` | no | at most 50 (FCH1004); absent when the workflow has none (R2.17, DEC-074) |
| | `viewport` | no | `{ x, y, zoom }` |
| Widget | `id` | yes | unique in the workflow |
| | `type` | yes | widget type id, e.g. `flowchemy.llm-chat` |
| | `version` | yes | widget version, integer |
| | `label` | no | display name; defaults to the widget name |
| | `position` | yes | `{ x, y }` |
| | `properties` | no | only declared properties; omitted ones take their defaults |
| | `inputs` | no | by input port id: `{ names, combine, ifSourceFails }` for an input that takes several links (R1.48) |
| | `result` | no | what the widget shows as a result: `{ show, name, outputs }` (R9.4, DEC-168); absent when it follows the default |
| | `collapsed` | no | `true` when the card is collapsed on the canvas (DEC-170); absent when it isn't. Part of the view, like `viewport`: it makes no new version |
| Result | `show` | no | `true` or `false`; absent: the main output shows while nothing is linked to it, never inside a frame, nor on a Data Table linked only by Source or a Data Source linked only by Knowledge |
| | `name` | no | up to 200 characters; may use `$var:Name`, `{{item}}`, `{{index}}` and `{{round}}`, never `$api:` |
| | `outputs` | no | at most 51: a name (may be empty) by output port id, to show those outputs instead of the main one, such as `{ "yes": "Approved", "no": "Needs review" }` |
| Input settings | `names` | no | the named inputs added with "+ input", in card order; each like a port id (`tone`), unique in the input |
| | `combine` | no | `list` (default), `concatenate`, `mergeByName` or `zip` |
| | `ifSourceFails` | no | `wait` (default), `continue` or `stop` |
| Link | `from`, `to` | yes | `"<widgetId>.<portId>"` |
| | `name` | no | the named input of the target it feeds; must be one of that input's `names` (FCH2004 otherwise) |
| Frame | `id` | yes | unique among the workflow's frames; same rules as widget ids |
| | `owner` | yes | the frame widget that runs it, such as For Each (once per item), Repeat Until (once per round, DEC-094) or Lead Agent (each helper when its model asks, DEC-145); owns at most one frame (FCH2009) |
| | `position` | yes | `{ x, y }` of the box on the canvas |
| | `size` | yes | `{ width, height }`, each above 0 and at most 100,000 |
| | `widgets` | yes | the ids of the widgets inside; each in at most one frame, never the owner, and no frame inside a frame (FCH2008, FCH2009) |

Rules:
- Ids: lowercase letters, digits and `-`, 1–64 characters. Generated from the label when a widget is added (`llm`, `llm-2`) and editable.
- A link goes from an output port to an input port; the data types match or have a converter; an input takes one link unless its port allows multiple; no cycles.
- An input that takes several links receives their values in the order of the `links` array (DEC-045); the editor writes links in the order the card shows them. `inputs`, `names` and a link's `name` are optional additions under `formatVersion` 1 (Q22): older files simply lack them.
- Property values are plain JSON: string, number, boolean, object or array.
- Variables are referenced by **name** inside text: `$var:Name` (owner decision Q18, DEC-041). The name runs to the first character that isn't an ASCII letter, digit or `_`, so `"Hello $var:Audience!"` refers to `Audience`. `$var:` is reserved in any case: it always starts a reference, there is no escape, and `$var:` without a valid name after it is an error. API keys are referenced the same way, `$api:Name` (Q19, DEC-042), with the same name rule and the same reservation, and only in properties that a widget marks as sending the value to a server. Document stores are referenced as `$store:Name` (Q20, DEC-043) in a widget's store field, with the path of a file inside the store in a field of its own. The engine fills references in from M6; the file stores them as written, never a key's value or a store's server path, so `formatVersion` stays 1.
- **Variables' rows** (DEC-169) are a list under `rows`: `{ "name": "Year", "type": "number", "from": "run", "required": true, "value": "2026" }`. `type`: `text` (default), `longText`, `number`, `yesNo`. `from`: `here` (default), `run` (asked before a run; `value` is then the default), `project`, `workspace` (both without a `value`). A link leaves a row from the output named after it, in camelCase without `_`: `start.year`, `start.hireYear` for `Hire_year`.
- API keys are referenced as `$api:Name`, only in properties that send their value to a server (FCH3008 elsewhere). The engine fills keys in on the server after validation, only for a host the key is bound to and within its limits (FCH5006); an export keeps `$api:Name`.
- Expression properties (R1.49) hold NeuRail's expression language: numbers, text, `true`/`false`, `+ - * / %`, comparisons, `and`/`or`/`not`, `$var:Name`, `steps.<label>.<port>` and the allow-listed functions `abs`, `avg`, `ceiling`, `coalesce`, `concat`, `contains`, `count`, `floor`, `format`, `if`, `len`, `lower`, `max`, `min`, `now`, `pow`, `round`, `sqrt`, `sum`, `today`, `trim` and `upper`. A run evaluates them in a sandbox with limits on length, depth, steps and time.
- Assistants are referenced by **name** (`"assistant": "Reviewer"`), like credentials, and so are tools (`"tool": "WordCount"`, DEC-033; a tool name is letters, digits and `_`). Run Tool's named inputs follow the tool's declared inputs and are kept in `inputs.<port>.names` like any named input. A list of tools is an array of such names (`"tools": ["find_order", "add_note"]`, DEC-140): at most 20, each once.
- A widget's connection is referenced by **name** (`"credential": "Local Ollama"`): since M35 (DEC-171) a model's connection names an assistant, and a data widget's names a database connection; the property name didn't change, so older files import as they are. Files are referenced by `{ "id": "…", "name": "sample.md" }`. Exports never contain secret values, run history or pinned sample data (pins live beside the workflow, DEC-091).
- Query properties (type `query`, such as Data Table's `query`) are plain strings, written with `{{item}}`, `{{index}}` and `$var:` as the user typed them. The engine binds those fills as named parameters (`@p1`, `@p2`, …) when the widget runs, so the file never holds a bound value, and QueryGuard checks the query at Check and Run (FCH74xx errors, FCH75xx warnings). `formatVersion` stays 1.
- Corrections properties (type `overrides`, such as Extract's `overrides`, DEC-093) hold the user's corrections to the widget's guesses, made in the Decisions tab: an array of at most 200 objects `{ "subject", "kind", "action", "basedOn", "value"?, "hint"? }`. `subject` and `kind` name the decision (`acme-md.client`, `value`); `action` is `confirm`, `choose`, `edit`, `regenerate` or `reject`; `basedOn` is the SHA-256 hash of the input the correction was made against; `value` (at most 1,000 characters) is required for `choose` and `edit`; `hint` (at most 500) goes with `regenerate`. Any other key, or a value that breaks these rules, is FCH3003 on the property. A correction applies only while its `basedOn` matches the decision's input; otherwise it is stale (FCH6006) and isn't applied until the user re-attaches or drops it. An empty list isn't written. `formatVersion` stays 1.

```json
"overrides": [
  { "subject": "acme-md.client", "kind": "value", "action": "edit", "basedOn": "9f2c…", "value": "Acme Incorporated" },
  { "subject": "acme-md.end-date", "kind": "value", "action": "regenerate", "basedOn": "41d0…", "hint": "the date in the signature block" }
]
```
- Ontologies are referenced as `$onto:Name` (DEC-069, M11.2b) in a widget's ontology field, such as Data Table's `ontology` (Advanced group). The file stores the reference as written, never the ontology itself; the ontology lives in the workspace, in YAML or JSON, a LinkML subset with `neurail.*` annotations (`source`, `table`, `column`, `status`, `match`, `sensitivity`). With one, QueryGuard lets the query read only confirmed things, details and links (FCH7407, FCH7408), and a whole-table read selects the confirmed columns only. `formatVersion` stays 1.
- Three keys say what one table really holds (M18.1, DEC-124). On a class, `neurail.values_of: <column>` makes the thing from a column: one per distinct, non-empty value of that column of `neurail.table`, with one detail that reads the column and is its identifier (FCH7114, FCH7209). On a slot, `title` is what a link's arrow says, 1 to 60 characters on one line (FCH7210), and `aliases` lists other words for a detail or a link. They are written after `description`; a document without them is written as before.
- `neurail.table: photos/`, a path of a store that ends in a slash, makes a folder a thing (M21, DEC-134): one per file directly in it, with the text columns `name` (without its ending), `file` and `link` (`$store:HR/photos/101.jpg`). A document without one is read and written as before.
- Files a widget makes have the data type `file` (DEC-099, M13.4): a link to the file kept in the project's workspace (its artifact, name and family), never its bytes. Presentation (`deckFile`, `handoutFile`), Video (`video`, `captionsFile`, `renderPlan`), Audio (`audio`, `transcriptFile`), Document (`wordFile`, `pdfFile`, `markdownFile`) and Spreadsheet (`file`) output links and have a `fileName` property instead of Save as, If the file exists and an output-only Store. Save to Store's optional `files` input (many) saves linked files to a store by family, under one free name per family. A `file → text` converter gives the name and size. Version 1 of those widgets is upgraded on read (§6). `formatVersion` stays 1.
- Presentation's `Deck` output has the data type `deck` (DEC-086, DEC-096): the deck file's link (DEC-099) and the deck manifest, with a `deck → text` converter (the title, the path, then each slide's title and spoken notes). The package itself (manifest, each chart's rows, pictures) is kept as artifacts, never in the workflow file. `formatVersion` stays 1.
- Data Table's optional `sheet` names the sheet to read from an `.xlsx` file; empty or absent is the first one (DEC-129, M18). `formatVersion` stays 1.
- The Data Map widget (`flowchemy.data-map`, M11.2c) stores `ontologyName` (`$onto:Name`, required) and, since M21, `rowsOf` (optional: the thing its `joined` output has a row for each of). A workflow without them runs as before. Its optional inputs take Data Tables' `Source` output (data type `table-source`: what a table reads, without its rows) and Data Sources' Knowledge; Data Source has an Advanced `ontology` field too. A Data Table linked only through `Source` reads no rows. A CSV read under an ontology returns only confirmed columns. `formatVersion` stays 1.
- A widget may carry `"breakpoints": ["before", "before-query"]` (DEC-070, M11.2d): where a run pauses, as `before` (every widget) or a checkpoint the widget names, such as the Hub's and the Conversation's `before-query`. At most 20 different names of lower-case letters, digits and dashes (FCH2007 otherwise); left out when none is set. An editor run sent with `stopAtBreakpoints` pauses at them and reports `runPaused` (`{"type":"runPaused","widgetId":"chat","breakpoint":"before-query","item":0}`, `item` only inside a For Each) and `runResumed` (`"how"`: `continue`, `stepOver`, `stepInto`, `stop` or `timedOut`); other runs ignore them (DEC-081). Runs report each widget's trace as `traceRaised` events (`{"type":"traceRaised","widgetId":"chat","entry":{"kind":"query","message":"…","details":{"query":"…"}}}`; kinds `step`, `input`, `output`, `decision`, `query`, `warning`, `needsYou`, `info`), at most 2,000 per run plus one warning, with the run's secrets redacted. A widget that lists tools for its model also reports `toolCallReported` (each call when it starts and when it ends: tool, inputs, state, result, time), `approvalRequested` (the tool, the exact inputs, `onlyReads`, `mayUseNetwork`, `item` only inside a For Each) and `approvalAnswered` (`allowed`, `refused` or `timedOut`) (DEC-141). A stored run keeps the names of a question's inputs, not their values.
- Data Table's Advanced `floor` (`public`, the default, `internal` or `confidential`, M11.2d) is the source's sensitivity floor: no column is labelled below it, so with `confidential` every value is masked in previews, traces and prompts. The Hub's optional `Tables` input takes Data Tables' `Source` output and its optional `Blueprint` input a Data Map; its `Knowledge` input is optional too. Until M37 these were inputs of Chat and LLM Chat; a workflow that has them opens with a Hub (DEC-173).
- Unknown fields are ignored with warning FCH2006, for forward compatibility. Unknown widget properties are FCH3002.
- Flow (R2.15–R2.18, DEC-074): an output marked as a branch, such as If / Else's `yes` and `no`, carries the run on only when the widget sets it. A widget fed only by outputs that weren't taken, or whose required input has only such links, is skipped as **not taken** (`widgetSkipped` with `"kind": "notTaken"`), and so is everything after it; a widget where branches meet runs with the links that were taken. A frame's owner runs its widgets once per item, one item at a time (`iterationStarted`/`iterationCompleted` events); inside, `{{item}}` and `{{index}}` (from 1) fill templates and `item`/`index` work in expressions. Links between the frame and the outside go only through the owner: the item output into the frame, the loop-back link from the frame into the owner's result input, and the owner's other outputs out (FCH4010 otherwise). The loop-back link isn't a cycle. A Lead Agent's frame has no items: each helper has its own link from the lead's `toHelpers` and back into `fromHelpers`, runs when the lead asks it, and its `iterationStarted` names it in `widgetId`; helpers that were never asked are `notTaken`. Start's `inputs` declare run inputs as `"name": "type[, required][= default]"` with `text`, `number` or `yes/no`; names are unique ignoring case (FCH2010).

### The project's agents (`configuration.agents`, DEC-172)
An agent is who does a model's work: the widgets of every workflow of the project name one in a property (`"agent": "Greeter"`), and the agent holds what the widget used to hold itself. At most 200 agents; names are unique in the project, ignoring case. The whole Configuration is stored in at most 64,000 characters.

| Field | Required | Notes |
|---|---|---|
| `name` | yes | up to 100 characters on one line; a widget names the agent by it |
| `purpose` | no | what it is for, up to 500 characters; a Lead Agent chooses among its helpers by it |
| `assistant` | no | the workspace assistant it talks through; an agent without one can't run (FCH5016) |
| `model` | no | one of the assistant's models, up to 200 characters; absent = the assistant's first |
| `role`, `roleDials` | no | a role's id and its dial levels (`"1"`–`"5"`), as on a Brief |
| `instructions` | no | up to 20,000 characters, sent to the model before the task. In the file in clear: text that looks like a secret stops the import (FCH3011) |
| `temperature` | no | 0–2; absent = the provider's own default |
| `tools` | no | at most 20 names of workspace tools it may call |
| `maxOutputTokens`, `maxSteps`, `maxTokens` | no | the longest reply (at least 1), the most tool calls of one piece of work (1–50; 10 when absent) and the most tokens of one piece of work (1,000–10,000,000; 50,000 when absent) |
| `askBeforeEveryCall` | no | `true` asks the user before every tool call, not only before tools that may change something |

An agent holds no key and no address: those are the assistant's and the vault's, which no file carries. On import, an agent's assistant and tools are looked up by name in the target workspace.

## 4. Import pipeline
1. **Read:** size limit (5 MB by default), JSON parse with comments and trailing commas allowed, maximum depth 64. Syntax errors carry line and column.
2. **Version:** check `format` and `formatVersion`; migrate older versions in memory.
3. **Structure:** required fields, id rules, duplicate ids, link syntax.
4. **Widgets:** known types (suggest close matches), known properties (suggest close matches), value types and ranges, widget-specific checks (`Validate()`).
5. **Graph:** ports exist, direction, type compatibility, multiplicity, cycles.
6. **References:** credentials and files exist in the target workspace.

The result is a report. Errors block the import; warnings allow "Import anyway". Import never executes anything. Line and column are reported for every issue, using a path → position index built while reading.

An issue is one record everywhere: in the editor, an import's report, Check and a run (`ValidationIssue`, DEC-146). Beside its code, level, words and `path` in the file it can carry two more fields; neither is part of a project file:
- **`target`:** what it is about, for a click: `widgetId`, `property`, `port`, `link` and `frame`, each when it applies.
- **`fix`:** a one-click fix (DEC-148): `label`, `widgetId`, `property` and a number in `value`, or no `value` to clear the property.

Report line format:
```
FCH3001 · error · line 17, col 22 · workflows[0].widgets[1].type
Unknown widget type "flowchemy.promt-template".
→ Did you mean "flowchemy.brief"? If it comes from a plugin, install the plugin first.
```

## 5. Issue codes
| Code | Severity | Meaning | Typical recommendation |
|---|---|---|---|
| FCH1001 | error | Not valid JSON | "Expected ',' or '}' — check for a missing comma after the previous property." |
| FCH1002 | error | Not a NeuRail file (`format` missing or different) | Export from NeuRail, or add `"format": "flowchemy.project"`. |
| FCH1003 | error | `formatVersion` newer than this app supports | Update NeuRail. |
| FCH1004 | error | File too large or nested too deeply, more than 100 workflows, 500 widgets or 2000 links in a workflow, or more problems than are listed (the last issue sums up the rest) | Split the project or remove unused workflows. |
| FCH2001 | error | Required field missing | Add the field, e.g. `"name": "…"`. |
| FCH2002 | error | Duplicate id | Rename one of them. |
| FCH2003 | error | Invalid id | Use lowercase letters, digits and `-`. |
| FCH2004 | error | Link not in `widgetId.portId` form | e.g. `"llm.prompt"`. |
| FCH2005 | error | Link refers to an unknown widget | Check the widget ids in this workflow. |
| FCH2006 | warning | Unknown field (ignored) | Remove it, or check its spelling. |
| FCH2007 | error | Field has the wrong JSON type or is out of bounds | e.g. "`position.x` must be a number." |
| FCH2008 | error | A frame names a widget that isn't in the workflow (owner or member) | Check the widget ids in the frame. |
| FCH2009 | error | Frames overlap: a widget in two frames, an owner inside a frame or of two frames, or an owner listed as its own member (frames inside frames aren't supported) | Move the widget out of one frame. |
| FCH2010 | error | Two Variables widgets set the same variable when the run starts (names compare ignoring case) | Rename one of them, or keep the variable in one widget. |
| FCH3001 | error | Unknown widget type | Did you mean …? Or install the plugin that provides it. |
| FCH3002 | warning | Unknown property (ignored) | Did you mean …? |
| FCH3003 | error, info | Property value has the wrong type, is out of range, is too long or isn't one of the file types, or two settings that exclude each other are both set (DEC-148), or it holds `$store:` outside a store field (in the editor, Check and a run; an import doesn't ask). As info, in Check only: a temperature someone set for Claude, which takes none (DEC-137) | e.g. "Expected a number from 0 to 2." |
| FCH3004 | error | Required property missing or empty, also when another setting makes it required (DEC-148) | Set it in the widget or in the file. |
| FCH3005 | info | Older widget version, migrated; the message says what changed, such as the Save to Store added beside it (DEC-099), or that the widget was removed and which one shows its result now (DEC-168). A warning when the upgrade would pass the 500-widget limit, which leaves the widget as it was | None needed; save or export to keep the new version. |
| FCH3006 | warning | Template placeholder without a value | Add a named input with that name and link it, or remove the placeholder. |
| FCH3007 | error | An Expression field can't be read; on a run, also an expression that fails (R1.49) | Fix the expression; the message names the position and the problem. |
| FCH3008 | error | `$api:` in a property that doesn't send its value to a server (R1.39) | Move the key to a property such as HTTP Request's Authorization. |
| FCH3009 | error | Replaced by FCH7401–FCH7413 in M11.2a (DEC-075); no longer reported | — |
| FCH3010 | error | A Calculate formula, match or group by can't be read (R2.12) | The message names the formula or line and the problem, such as an unknown column or a missing `)`. |
| FCH3011 | warning (Check) · error (export) | A property value looks like a secret, such as an API key pasted into a field (DEC-109); the message names the widget and property, never the value. An export of the project is refused | Keep it as an API key and write `$api:Name`, or as a variable. Versions saved with it keep it (History): change the key at its provider too |
| FCH3012 | warning | A widget was saved by a newer version of its type than this server has (DEC-120); it is read and saved as it is, and settings the newer version added are reported as unknown | Update NeuRail, or the package the widget comes from. |
| FCH4001 | error | Unknown port | Lists the widget's ports. |
| FCH4002 | error | Link goes from an input or to an output | Swap `from` and `to`. |
| FCH4003 | error | Incompatible data types | Link a compatible port or add a converting widget. |
| FCH4004 | error | Too many links into a single-value input | Remove the extra links or use a widget that accepts several. |
| FCH4005 | error | The links form a loop (shows its route by the widgets' labels, e.g. `Brief → Hub → Brief`; one loop at a time). The editor marks every widget and link of the route (DEC-119) | Remove one link of the loop. To repeat steps, put them in a frame: add For Each or Repeat Until. |
| FCH4006 | warning | Required input not linked | Link an upstream widget to it. |
| FCH4007 | error | More widgets than a run allows (runs only) | Split the workflow, or raise `Flowchemy:Limits:MaxWidgetsPerRun`. |
| FCH4008 | warning | A widget ran without a source that failed, because its input is set to `continue` (runs only); also an item of a For Each that failed while "Continue when an item fails" is on, and a helper that failed while its lead went on (DEC-145) | Fix the source, or set the input to `wait`. |
| FCH4009 | error | A For Each got more items than a run allows (1,000 by default), a lead gave its helpers more tasks than that, or the run would pass the cap on widget runs (10,000) (runs only) | Split the list, or raise `Flowchemy:Limits:MaxItemsPerFrame` / `MaxWidgetRunsPerRun`. |
| FCH4010 | error | A frame doesn't fit: its owner isn't a frame widget, or a link crosses the frame other than through the owner's item output, result input or other outputs. In a Lead Agent's frame also: no helper or more than 20, a widget that can't be a helper, a helper without its link in or out, or a link between two helpers; a helper that doesn't say what it is for is a warning (DEC-145) | Link widgets inside the frame through the owner. In a lead's frame, use Agents, each with its two links. |
| FCH5001 | warning | The connection a widget names isn't in this workspace: no assistant or database connection has that name | Add it under Assistants or Credentials, or pick another one in the widget. |
| FCH5002 | warning | File not found in this workspace | Upload the file in the Data Source. |
| FCH5003 | warning | Assistant not found in this workspace | Create the assistant on the Assistants page, or pick another one. |
| FCH5004 | warning | `$var:` names a variable that neither the project nor the workspace has and no widget sets, or a row of Variables takes one from where it isn't | Add it in the project's Configuration or on the Variables page, or set it earlier in the workflow. |
| FCH5005 | warning | `$api:` names an API key that doesn't exist in this workspace | Add the key on the Credentials page. |
| FCH5006 | error | An API key was refused for a step: its target host isn't bound to the key, or the key reached a usage limit (runs only, R1.51) | Add the host to the key, use another key, or wait for the limit to reset. |
| FCH5007 | warning | The project's Configuration doesn't allow a credential, assistant or store the workflow uses | Allow it in Configuration, or pick an allowed one. |
| FCH5008 | error | A widget needs a component the server doesn't have, such as Python for a Run Tool step (runs only, `[Requires]`, R1.54) | Install it as the Environment page says, or use another widget. |
| FCH5009 | error | Content from a Confidential store would reach a model, assistant, tool or address that isn't local (runs only, R1.55) | Use a local credential or assistant, a tool without network, or change the store's label. |
| FCH5010 | error | The project hasn't confirmed a tool as it is now: its first run, or the tool changed since (runs only, DEC-033) | Read the script in the confirmation dialog and confirm it. |
| FCH5011 | error | The workflow runs a tool while tools are turned off on this server (runs only) | The administrator sets `Flowchemy:Tools:Enabled` to `true`. |
| FCH5012 | error | A Tool property names a tool that doesn't exist in this workspace | Add the tool on the Tools page, or pick another one. |
| FCH5013 | error | A store field names a store that doesn't exist in this workspace | Add the store on the Document Stores page, or pick another one. |
| FCH5016 | error | An Agent property names an agent the project doesn't have, or the agent names no assistant (DEC-172) | Pick or make the agent in the widget's Agent field, and give it an assistant. |
| FCH5015 | error | Save to Store got a file labelled higher than the store, such as a Confidential deck for an Internal store (runs only, DEC-099); a store's unknown label counts as Public | Choose a store labelled at least as high as the file. |
| FCH5014 | error | A widget's ontology field (`$onto:Name`) names an ontology that doesn't exist in this workspace (M11.2b) | Add it on the Ontologies page, or pick another one. |
| FCH5901 | error | The server stopped or restarted while the run waited or ran, so it didn't finish (runs only, DEC-154). The run service's own code, not in Core's `IssueCodes` | Run it again. |
| FCH5902 | error | The run stopped on an unexpected error on the server (runs only, DEC-154). The run service's own code | Run it again. If it stops again, the server's log has the reason, by run id. |
| FCH6001 | info | A step took at least `Flowchemy:Limits:SlowStepSeconds` (runs only) | Use a smaller or local model, or send it less text. |
| FCH6002 | warning | A step sent empty text on an output (runs only) | Check its inputs and properties. |
| FCH6003 | info | A step's output only repeats its input, as the Echo test model does (runs only) | Pick the credential of a real model: Ollama, Claude or an OpenAI-compatible server. |
| FCH6004 | warning | A table whose cells cite their sources, such as Extract's, has empty values: the documents didn't state them; the message counts them (runs only, R2.11) | Check that the fields' descriptions match the documents' words, or fill the gaps by hand. Empty values are never guessed. |
| FCH6005 | warning | A table built from input tables, such as Calculate's, has empty values in the columns it added (its formulas'), because a cell they use is empty; the message counts them (runs only, DEC-075, M12e) | Fill the gaps in the source. An empty cell gives an empty result, never 0; rows kept without a match have empty cells too. |
| FCH6006 | warning | A correction of yours no longer applies: the document or input behind it changed, or its decision is gone, so it isn't applied (runs only, DEC-093) | Open the Decisions tab to re-attach it to the decision as it stands, or drop it. |
| FCH6007 | error | You rejected a guess, and its input hasn't changed since: the step stops instead of using it (runs only, DEC-093) | Fix the input so the value can be found, or drop the rejection in the Decisions tab. |
| FCH6008 | warning | A loop used up its budget: Repeat Until its rounds or tokens before its condition was met (it returns the last round's result, or the best one's, DEC-094), or an Agent or Lead Agent its steps or tokens before it was done (it answers from what it found, DEC-140, DEC-145); runs only | Raise the rounds, steps or tokens, loosen the condition, or ask for less at once. In a draft, which runs one round, render the final. |
| FCH6010 | error | Save to Store got a link to a file that isn't in this project's workspace any more (swept, or made in another workflow) (runs only, DEC-099) | Run the widget that makes it again, in this workflow. |
| FCH6011 | error | A widget made a file but the workspace couldn't keep it: over the artifact size cap or the run's budget (runs only, DEC-099) | Ask the administrator to raise `Flowchemy:Artifacts:MaxArtifactMegabytes`, or make a smaller file. |
| FCH6012 | error | A widget failed without a code of its own; its message says what happened (runs only, DEC-118). Also what a failure reads as in a run stored before failures carried codes | Follow the message's advice. |
| FCH6013 | error | A widget didn't finish within the time limit of a step (runs only, DEC-118) | Try again, or allow more time per widget in the project's Configuration. |
| FCH6014 | warning | Cells of an Excel sheet were read as empty: they hold an error, or a formula with no saved value; the message names the cells (runs only, DEC-129) | Open the workbook in Excel, fix the cells that show an error, and save it. |
| FCH6009 | warning | Document left something out of the document: raw HTML, images, links that aren't http, https or mailto, rows past the limit, or characters the PDF's standard fonts can't show (runs only, DEC-094) | Nothing to do if the rest is right; the Word and Markdown files keep accents and other scripts. |
| FCH7001 | error | An ontology can't be read as YAML or JSON; the message gives the line and column (M11.2b, DEC-069) | Fix the syntax at that place. |
| FCH7002 | warning | An ontology key NeuRail doesn't use; it is kept and written back unchanged | Check the spelling, or leave it for other LinkML tools. |
| FCH7003 | error | An ontology uses a YAML anchor, alias, merge key or tag, which JSON can't hold | Write the value out in full. |
| FCH7004 | warning | An ontology has a comment, which isn't kept when it is saved | Put the note in a `description`. |
| FCH7005 | error | An ontology value has the wrong type for its key, such as a list where text belongs | Write the value the key takes. |
| FCH7006 | error | An ontology is over a limit: 512 KB, 500 things, 2,000 slots, nesting, import depth, or issues listed | Split it, or import a smaller ontology. |
| FCH7007 | error | An ontology mapping names the same key twice | Keep one. |
| FCH7008 | error | An ontology is empty, holds more than one YAML document, or isn't a mapping | Write one mapping with `id` and `name`. |
| FCH7009 | error | An ontology `pattern` isn't a valid regular expression | Fix the pattern. |
| FCH7101 | error | A `range` (or `default_range`, `typeof`) names no class, type or enum | Pick a thing, a LinkML type such as `integer`, or an enum. |
| FCH7102 | error | A class lists a slot that isn't defined under `slots` | Define the slot, or remove it from the class. |
| FCH7103 | error | An `is_a` names no class | Name a class of this ontology. |
| FCH7104 | error | An import is neither `linkml:types` nor an ontology of this workspace | Import `linkml:types` or a workspace ontology by name. |
| FCH7105 | error | Two names clash: a class, type or enum with the same name, or two that differ only in case | Rename one. |
| FCH7106 | warning | A link points to a thing with no identifier, so it can't be matched | Mark one of the target's details `identifier: true`. |
| FCH7107 | warning | `neurail.source` names no database credential or `$store:` of this workspace | Pick a source that exists, or add it first. |
| FCH7108 | warning | `neurail.table` or `neurail.column` isn't in the source NeuRail found when it last suggested; not said of a folder in a guess made before folders could be read | Check the name, or read the sources again. |
| FCH7109 | error | A value looks like a connection string, credential or secret, which an ontology never holds | Remove it; connections live in Credentials. |
| FCH7110 | error | An ontology name is empty, too long or holds control characters | Use a short name of letters, digits and `_`. |
| FCH7111 | warning | A `slot_usage` narrows a slot its class doesn't have | Add the slot to the class, or remove the usage. |
| FCH7112 | error | `neurail.status` or `neurail.sensitivity` has a value NeuRail doesn't know | Use `draft` or `confirmed`; `public`, `internal` or `confidential`. |
| FCH7113 | warning | A list names the same item twice, a slot's `aliases` included | Keep one. |
| FCH7114 | error | A thing made from a column (`neurail.values_of`) names no `neurail.source` or no `neurail.table` (M18.1, DEC-124) | Give it the source and table of the thing whose column it is. |
| FCH7201 | error | A slot's cardinality disagrees with itself or with a class's `slot_usage` | Make `required`, `multivalued` and the cardinalities agree. |
| FCH7202 | error | Classes form an `is_a` cycle | Break the cycle. |
| FCH7203 | error | Imports form a cycle | Break the cycle. |
| FCH7204 | error | A slot's `minimum_cardinality` is above its `maximum_cardinality` | Swap or fix them. |
| FCH7205 | error | A link joins a number to text: its column and the target's identifier have different kinds of type; a link into a folder is left out, since file names are always text | Give both the same kind of type. |
| FCH7206 | error | A class has more than one identifier | Keep one `identifier: true`. |
| FCH7207 | error | An alias is used by two things, or is another thing's name; or, within one thing, by two of its details and links | Give each word to one thing, or to one detail or link of a thing. |
| FCH7208 | error | An identifier holds many values, so it can't identify one thing | Remove `multivalued` from it. |
| FCH7209 | error | A thing made from a column isn't exactly one detail that reads that column and is the identifier | Follow the advice: keep the one detail, set its `neurail.column`, or mark it `identifier: true`. |
| FCH7210 | error | A slot's `title` is empty, longer than 60 characters or more than one line | Write a few words, such as `reports to`, or remove it. |
| FCH7301 | warning | Check on data (M11.2c): a required detail is empty in some of the first 1,000 rows | Fill the values in the source, or make the detail optional. |
| FCH7302 | warning | Check on data: fewer than half of a link's values find their target | Pick the detail that holds the match, or remove the link. |
| FCH7303 | warning | Check on data: a thing's table couldn't be read, or the check stopped at 10,000 details | Check the source and the table name; split a very large ontology. |
| FCH7304 | warning | Check on data (M11.2d): an unlabelled detail's sample values look personal (emails, phone or card numbers, government ids) | Mark it confidential; the message never shows the values. |
| FCH7305 | warning | Check on data: a thing's identifier repeats or is empty in some of the rows read, so a link may find the wrong row; the message gives counts only | Pick another detail as the identifier, or fix those rows. |
| FCH7306 | warning | Check on data: rows lead back to themselves through a link from a thing to itself, such as two people who report to each other; the message gives counts only | Check that column in the source. |
| FCH7601 | warning | A detail's sensitivity was lowered (`neurail.sensitivity_override` with `from` and `reason`); can't be suppressed while the override stands. Also, from the server only, a detail labelled below `confidential` whose values looked personal in an earlier read (DEC-147) | Raise it again, or keep the reason current. Also in the SARIF export and first in Chat's trace. |
| FCH7602 | error | A lowered sensitivity has no `reason`, or a detail whose name looks personal (email, phone, card…) is labelled below `confidential` with no override | Add `reason` under `neurail.sensitivity_override`, or untick Confidential on the detail in the ontology graph, which asks why. |
| FCH7603 | info (run) | A Data Table read has columns that no ontology labels and NeuRail tagged Confidential by their names, their values or an earlier read of the same source, so they are masked (DEC-108, DEC-132); the message lists them and why | To show a column, press Ontology on the widget and untick Confidential for it, with a reason |
| FCH7604 | warning (run) | The source changed since someone last looked through its ontology: an edited column has another kind or is gone, or the server, database or folder is another (DEC-133). The edits still count. Info when the read can't place a column someone allowed | Press Ontology on the widget and save, or keep it as it is; the reminder then stops |
| FCH7605 | warning, info (run) | A joined table (Data Map) may hold less than it seems (DEC-134). Warning: a source had more rows than were read, IDs repeat so none was picked, or columns are left out. Info: links of the map that couldn't be followed, and why | Press Check on data on the map to see what each link finds; link every source the joined table needs, or none to use them all |
| FCH7401 | error | A query that isn't a read: a write, a schema change, a transaction, a setting, `SELECT … INTO` or `NEXT VALUE FOR` (R2.24) | Write one statement that only reads: a `SELECT`, or `WITH … SELECT`. |
| FCH7402 | error | A query that runs another query or code (`EXEC`, `sp_executesql`, `CALL`) | Write the query itself, as one `SELECT`. |
| FCH7403 | error | More than one statement, also one glued on without `;` | Keep one statement: a `;` may only end it. |
| FCH7404 | error | A comment that holds code, an operator, a `;`, another comment mark or a hint (`/*!`, `/*+`) | Delete the comment, or keep only words in it. |
| FCH7405 | error | A value written into a query that must take its values as parameters (a query a model wrote) | Use a parameter, such as `@p1`. |
| FCH7406 | error | A query reads the system catalog (`sqlite_master`, `pragma_*()`, `sys.*`, `sysobjects`, `@@VERSION`); `INFORMATION_SCHEMA` is allowed | Read your own tables. |
| FCH7407 | error | With an ontology (`$onto:`): the query reads a table or column that isn't a confirmed thing or detail, or reads every column (`*`, `t.*`); drafts don't count (M11.2b). Also a query the check can't place every name of: a three-part column, two tables with one alias, `NATURAL JOIN`, a table name that fits two schemas (DEC-130), an index it picks, or a full-text `MATCH`. At a run also when the database engine itself would read something unconfirmed, or on SQL Server when the query calls a function that isn't about the values it is given (DEC-131) | Confirm it on the Ontologies page, or name confirmed columns only. |
| FCH7408 | error | With an ontology: the query joins two tables with no confirmed link between their things, or a table to itself with none between its rows (DEC-124) | Confirm the link on the Ontologies page. |
| FCH7409 | — | Reserved for Confidential data to a cloud model (M11.2d) | — |
| FCH7410 | error | `{{item}}`, `{{index}}` or `$var:` inside a quoted name, where it would name a table or column | Use the fill as a value, as in `WHERE client = {{item}}`. |
| FCH7411 | error | A query reaches outside the database: `OPENROWSET` and other `OPEN*` or bulk sources, another database or server by name, `load_extension`, `readfile`, `xp_`/`sp_`/`fn_`, `WAITFOR` | Read only tables of this database. |
| FCH7412 | error | The dialect can't read the query: an unclosed comment, text or name, a `--` comment ended by a lone carriage return, or a T-SQL syntax error (with line and column) | Close it, or fix the syntax. |
| FCH7413 | error | The query is empty, only comments, or longer than 20,000 characters | Write one `SELECT`, or shorten it. |
| FCH7501 | warning | The query has no row limit and its reader doesn't cap rows | Add `LIMIT` (SQLite) or `TOP` (SQL Server). |
| FCH7502 | warning | `SELECT *` | Name the columns you need. |
| FCH7503 | warning | A join with no `WHERE` or row limit | Add a `WHERE`, or a row limit. |
| FCH7504 | warning | A cross product: `CROSS JOIN`, `FROM a, b` without `WHERE`, or `ON 1 = 1` | Join on a column both tables share. |
| FCH7505 | warning | A number written as text and compared with a value (`amount = '42'`) | Write the number without quotes. |
| FCH7506 | warning | A date filter with only one bound | Give both bounds, or use `BETWEEN`. |
| FCH8001 | error | Presentation: the storyboard still has an OPEN ITEMS list (runs only, DEC-095) | Answer the open items, delete the list and run again. |
| FCH8002 | error | A storyboard line can't be read: a SLIDE, SCENE, BEAT, DATA, ON, IMAGE, SOURCES or IMAGES line in the wrong form; the message starts with its line number (runs only) | Fix the line as the recommendation shows, such as `DATA: Sales › Orders: Quarter, Revenue › Actual`. |
| FCH8003 | error | Presentation has no storyboard, or both a storyboard file and linked storyboard text, or the file isn't in the folder (runs only) | Set the Storyboard file or link storyboard text, not both. |
| FCH8004 | warning | A storyboard label NeuRail doesn't know, or text outside any label; kept as context (runs only) | Check the spelling, or leave it: it is passed on as context. |
| FCH8005 | warning | Presentation: slide numbers with gaps or duplicates; document order is kept (runs only) | Renumber the slides. |
| FCH8006 | warning | Presentation: the header's Slides differs from the number of SLIDE blocks (runs only) | Fix the count, or add or remove slides. |
| FCH8101 | error | A DATA line uses a short name that isn't under SOURCES (runs only) | Add it under SOURCES, such as `Sales = Sales_Ops_2026.xlsx`. |
| FCH8102 | error | A SOURCES file isn't in the widget's folder, isn't a plain file name there, or isn't a workbook (.xlsx, .xlsm, .csv) (runs only) | Copy the file into the folder, or fix its name. |
| FCH8103 | error | No sheet, Excel Table or named range by that name, no reasonable column match (the message lists the real headers and a close spelling), or MATCH ON names a missing column (runs only) | Write the name as it is in the workbook; sub-columns are written `Revenue › Actual`. |
| FCH8104 | error | A formula cell in a column used has no calculated value (often a link to another workbook); the message names the sheet and cell (runs only) | Open the workbook in Excel, recalculate and save it. |
| FCH8105 | warning | A DATA column was matched to a header by its words (`Region` → `Region Name`); a decision in the Decisions tab (runs only) | Write the header as it is, or confirm the match. |
| FCH8106 | warning or error | Two sources joined on their one shared column without MATCH ON (warning, a decision), or with no single shared column (error) (runs only) | Add `MATCH ON: Quarter`, or `MATCH ON: Quarter = Period`. |
| FCH8107 | warning | Join keys found in one source only, counted each way (runs only) | Check that both sources write the key the same way. |
| FCH8108 | warning | Total, Subtotal or Grand total rows were left out (runs only) | Nothing to do: totals are computed from the rows. |
| FCH8109 | warning | A rate or percentage was averaged with weights to join, not summed (runs only) | Add its numerator and denominator if it should be recomputed. |
| FCH8201 | error | A beat's ON names a part the slide doesn't have: a point past the last bullet, a category the chart doesn't show, an image not on the slide, or a box without a Redraw diagram (runs only) | Use title, chart, chart › a category, point N, an image's short name, or box › label on a Redraw diagram. |
| FCH8202 | warning | A headline over 12 words, a bullet over 12 words or a sixth bullet was shortened to fit; the manifest keeps the originals (runs only) | Shorten it in the storyboard. |
| FCH8203 | warning | The speaker notes quote a number that the slide's data, chart or labels don't show (runs only) | Check the number against the workbook, or fix the SAY text. |
| FCH8204 | info | Speaker notes were written by rules or by the assistant because the slide has no NOTES; an agenda listed the other slides; or the notes are kept as written for a language other than English (runs only) | Add NOTES with SAY to use your own words. |
| FCH8205 | info or warning | No handout PDF: a draft run makes none (info), or the store refused it, such as a store that offers no .pdf files (warning; the deck is saved) (runs only) | Run as final; let the store offer .pdf files, or turn Handout PDF off. |
| FCH8206 | warning | The template has no layout of that name, so the closest one was used (runs only) | Name a layout in the template after it, or change LAYOUT. |
| FCH8207 | warning | A pivot over 8 rows × 6 columns shows the largest on the slide and the full table on an appendix slide (runs only) | Filter the data, or ask for fewer rows in CHART. |
| FCH8208 | warning | A Redraw picture was kept as it is: redrawing diagrams as shapes isn't available yet (runs only) | Keep it, or redraw it yourself and use the new picture. |
| FCH8301 | warning | The doodle video or narration misses its target length by more than 5 % even after the ±10 % speaking-rate change (runs only) | Shorten or lengthen the SAY text (for a narration, choose Summary), or change Target minutes. |
| FCH8302 | error | FFmpeg isn't installed on the server, so Video or Audio can't encode (runs only) | Install FFmpeg and put it on the PATH (Environment page). |
| FCH8303 | error | FFmpeg has no H.264 or no AAC encoder (runs only) | Install an FFmpeg build with an H.264 encoder (libx264, OpenH264 or the system's) and AAC. |
| FCH8304 | warning or error | The voice engine can't speak the deck's or document's language, or has no voice of the chosen gender, so the nearest voice speaks; an error for a Confidential deck or document (runs only) | Choose another voice or voice source. |
| FCH8305 | info | The voice engine gave no word timings, so captions and highlights are timed from the text (runs only) | Nothing to do. |
| FCH8306 | warning | A scene had more than 7 parts, so its trailing points are drawn together (runs only) | Split the slide, or accept the grouping. |
| FCH8307 | error | The video storyboard names a slide the deck doesn't have (runs only) | Fix the slide number, or build the deck again. |
| FCH8308 | warning | A beat's ON names a part the slide doesn't have; the previous part stays on screen (runs only) | Use title, chart, point N or an image's short name. |
| FCH8309 | warning | The music can't be read, or is too large or too long, so the video or narration has no music (runs only) | Use an MP3, WAV or M4A under 50 MB and 30 minutes. |
| FCH8310 | error | No installed TrueType font was found to letter the text (runs only) | Install a TrueType font, or set Media:FontFolders. |
| FCH8311 | error | A Confidential deck or document (or Sensitivity floor) with a voice source that isn't local; nothing was sent (runs only) | Choose Local, or a speech server at a local address. |
| FCH8312 | info | A pivot or table was reduced to the rows the narration names, or to a bar chart of totals (runs only) | Nothing to do; name the cells you want in the notes. |
| FCH8313 | info | No built-in doodle matches a SHOW phrase, so it is lettered in a box (runs only) | Use a word such as growth, check, people, clock, money or warning. |
| FCH8314 | warning | An unknown SPECIAL instruction was kept as a note and ignored, or a "Say it like this" line isn't "word = respelling"; the message gives its line (runs only) | Use Skip, Slow down, Pause after, Hold N seconds, No music or Say it like this. |
| FCH8315 | error | No voice: no local voice (Flite) is installed and no voice source is chosen (runs only) | Install Flite, or choose an OpenAI-compatible speech credential. |
| FCH8316 | info | The video storyboard's Length differs from Target minutes; the storyboard wins (runs only) | Change one of them. |
| FCH8401 | error | Audio has nothing to narrate (no deck linked and no Document), or got both (runs only) | Link Presentation's Deck output, or set a Document, not both. |
| FCH8402 | error | The document can't be read (no reader for its type, over 64 MB), or the narration would be over about two hours, or nothing is left to say (runs only) | Use a PDF, Word, PowerPoint, text, Markdown or web page file; narrate a part, or choose Summary. |
| FCH8403 | warning or error | Part to narrate names slides, pages or chapters the input doesn't have (an error when it names none it has), or the unit doesn't fit the input (runs only) | Check the numbers and the unit in Part to narrate. |
| FCH8404 | error | FFmpeg has no MP3 encoder (runs only) | Install an FFmpeg build with the LAME MP3 encoder (libmp3lame). |
| FCH8405 | info | Tables, figures, code or formulas were described in a sentence or two instead of read (runs only) | Nothing to do. |
| FCH8406 | info | What clean-up left out for listening: running headers and footers, page numbers, contents lines, footnotes, web addresses, repeated paragraphs, pictures without a description (runs only) | Nothing to do. |
| FCH8407 | warning | Narration notes: a label NeuRail doesn't know, or a Skip name that matches no chapter (runs only) | Use Audience, Skip, Say it like this, End with, Author or Language; use a chapter's title as written. |
| FCH8408 | warning | The assistant's version of a chapter states a number the chapter doesn't, so the rules' version is used (runs only) | Nothing to do; change the chapter or the assistant to try again. |
| FCH8409 | info | The document has no headings NeuRail recognizes, so the narration is one chapter (runs only) | Use heading styles, # headings or numbered headings. |

On **run**, FCH4006, FCH5001–FCH5005 and FCH5007 are errors too; FCH5009–FCH5013 and the FCH74xx query errors stop a run before it starts (FCH75xx warnings show on Check only), and FCH5008 fails the one step that needs the component. FCH4008 and the FCH6xxx recommendations come from the run itself and reach the Step Inspector's Issues tab as `issueRaised` events. The engine's checks (`WorkflowValidator`) report paths relative to the workflow, such as `widgets[1].properties.template`; import adds the `workflows[i].` prefix. New codes are added here in the same change that introduces them, each with a test.

## 6. Versioning and migrations
- **Kept Flowchemy names (DEC-061).** NeuRail was called Flowchemy until iteration 1, M8.1. The file format keeps that name on purpose, so every older export imports unchanged: the `.flowchemy.json` extension, `"format": "flowchemy.project"`, the schema file `docs/schema/flowchemy-project.schema.json`, the built-in widget type ids `flowchemy.*`, the FCH issue codes and `formatVersion` 1. Renaming any of them needs a new `formatVersion` with a migration.
- **`$schema` after the repository rename (DEC-062).** Exports write the URL of the `mksonline/NeuRail` repository. Import doesn't check `$schema`, so files that point to the old `mksonline/Flowchemy` repository import unchanged, and GitHub redirects their link.
- `formatVersion` describes the document structure. Version 1 is the only one so far, and the writer always writes it. A version 2 will come with a migration in the reader and a test that imports a fixture of version 1; widget upgrades inside a version are the next point.
- Each widget node carries its widget `version`; an `IWidgetMigration` for that type upgrades the node from the previous version (DEC-099). The server applies the migrations the widget assemblies register when it opens a stored workflow, on import and on a run or Check request, one version at a time (at most 20), with one FCH3005 per node; a node of the current version is left alone, so reading twice changes nothing. No version change is silent (DEC-120): opening a stored workflow returns the FCH3005 notes with it (`upgrades`), the editor shows them on the cards and offers Save, and the stored copy changes only when the upgraded workflow is saved. A node of a version above the server's is kept as it is, with the warning FCH3012. A migration may change the workflow around the node, as the file widgets' version 1 → 2 does: it adds a Save to Store beside the widget (320 px to the right, id `<widget>-save`) with the old store, place and If the file exists, links the file outputs to it, and moves links from the old Path output to its Path; without a store, the old Path links are dropped and the message says so. A migration may also remove the node or give it another type (DEC-168): Text Output and End go, and the widget that fed one keeps its title in `result`; Prompt Template becomes Brief version 2, with its variables written into the text; Document Loader becomes Data Source. Old files are kept as fixtures (`tests/NeuRail.TestKit/Fixtures/Migrations`) with a test that reads them.
- **Agents made by an upgrade (DEC-172).** A migration can also read and add to the project's agents (`MigrationContext`). The model widgets' upgrade (LLM Chat, Chat, Extract and Lead Agent 1 → 2, Repeat Until 1 → 2, Presentation and Audio Narration 2 → 3) turns each node's own model settings (`credential` or `assistant`, `model`, `role`, `roleDials`, `systemPrompt`, `temperature`, `maxOutputTokens`, and an Agent's `tools`, limits and `purpose`) into an agent and leaves `"agent": "<name>"` on the node. Two nodes with the same settings share one agent, and an agent the project has already for the same work is named again. The agent is named after the assistant when the node only named one, and after the node's label or widget otherwise (`LLM Chat`, `LLM Chat 2`). `flowchemy.agent` version 1, which ran a loop, becomes `flowchemy.ask-agent` version 1; `flowchemy.agent` version 2 is the Agent card, which names an agent and runs nothing. An import stores the made agents with the project; a stored workflow shows them on open and Save stores them. A made agent keeps the limits of §3: a setting out of range is brought into it, a prompt that looks as if it holds a secret is left out, and the upgrade note (FCH3005) says so; a project that already holds 200 agents gets none, and the node is left for the user to pick one.
- **The Hub's upgrades (DEC-173).** After the upgrade above, `flowchemy.llm-chat` 2 and `flowchemy.ask-agent` 1 become `flowchemy.hub` 1: `prompt` or `question` → `brief`, `ontology` → `blueprint`, `response` → `answer` (a result name and a formula that read `steps.<name>.response` follow), with no property left. `flowchemy.chat` 2 → 3 is the Conversation: a Hub `<id>-hub` is added before it, in its frame when it has one, the links to `knowledge`, `tables`, `ontology` and `brief` move to the Hub (`ontology` → `blueprint`), and `<id>-hub.hub` is linked to its `hub` input; a linked `question` stays. Each Hub gets `"<id>-agent"`, an Agent card (`flowchemy.agent` 2) that names the agent the widget named, linked `out → agent`; two widgets that named one agent share a card, unless the card stands in a frame. A widget that named no agent gets no card, and the note says to link one. One read takes a file from before agents all the way, in one note per widget.
- **Extract becomes Data (DEC-174).** `flowchemy.extract` 2 → 3: a Hub `<id>-hub` is added before it, in its frame when it has one, `<id>-hub.hub` is linked to its new `hub` input, and an Agent card linked to the Hub's `agent` gives it the agent the `agent` property named; the property goes. `documents`, `fields`, `rowPer`, `entity`, `name` and `overrides` stay, and so does every link after it. New and optional: the `text` input, the `data` output, and the properties `request`, `format` (`json` or `xml`) and `requireAll`. `flowchemy.table` 1 is new. Chart, Spreadsheet, Document, Presentation and Audio keep their versions: their `hub` input and `request` property are additive.
- **Exact numbers (DEC-175).** New and optional, so no version changes: the Hub's `rowsOf` (the thing its `table` output has a row for each of; empty: the one that reaches the most others) and its `table` output; Calculate's `where` (a condition on a row, as a formula). A file without them reads and runs as before.
- **The data type `hub`** (DEC-173) is what a Hub gives the outputs linked to it: the agent's name, the Brief and where the tables and knowledge are. It links only to a `hub` input; no converter turns it into text. Nothing of it is stored in the file.
- A file newer than the app is rejected with FCH1003; nothing is guessed.

## 7. JSON Schema
[`docs/schema/flowchemy-project.schema.json`](schema/flowchemy-project.schema.json) (JSON Schema 2020-12) describes the document structure so editors such as VS Code can validate as you type; exports reference it in `$schema`. Widget-specific property rules aren't in the schema; the import pipeline checks them. Unknown fields are allowed, as the reader only warns about them (FCH2006). `ProjectSchemaTests` keeps the schema's fields, choices, limits and id patterns in step with the model and the reader.
