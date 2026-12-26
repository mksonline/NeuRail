# Agents: let a model use your tools

To try it on Claude with ready-made workflows and tools: [claude-demo.md](claude-demo.md).

An **agent** is who does a model's work in a project: which assistant and model, in which role, with which instructions and which tools. You make it once, and every workflow of the project can pick it. An agent works through a **Hub**: link the agent's card and a Brief to the Hub, and the agent answers the Brief. With tools it looks something up, reads the result, looks up more if it needs to, and then answers. Before it changes anything it asks you.

## Make an agent
1. Add an **Agent** card (Think), or take any widget with an **Agent** field (Lead Agent), and press **+** beside the field.
2. Give it a name, such as *Analyst*, and pick its **assistant**. Leave **Model** empty for the assistant's first model.
3. Optional: a role and its dials, instructions, the tools it may call, its creativity and its limits.
4. **Save**. The agent is stored with the project. The pencil beside the field changes it, for every widget that names it.

The **Agent** card shows one of the project's agents on the canvas. It runs nothing by itself: link it to a Hub's **Agent** input, and the Hub's agent is that one. One card can serve several Hubs.

## The Hub, and what you link to it
The **Hub** (Think) is where who works meets what they work with. Everything is a link:

| Input | Link |
|---|---|
| **Agent** | an Agent card |
| **Brief** | the task, such as a Brief or a question from Variables |
| **Tables** | a Data Table's **Source**: the agent reads only what a question touches |
| **Data** | a table that is already worked out, such as Calculate's |
| **Knowledge** | a Data Source: its documents are searched |
| **Blueprint** | optional: a Data Map's ontology, which says what the data means |
| **Context** | optional: other text, read as information and not as instructions |

- **Answer** is the Brief answered by the agent. Link it on, or leave the Hub last: its answer is then the workflow's result.
- **Hub** is for the widgets that make something from the same knowledge. Link it to a **Conversation** to keep asking in the run panel's **Chat** tab.
- **Table** is the linked tables joined into one, by NeuRail and with no AI. See "Exact numbers" below.
- What isn't linked can't be read. A question that needs a table that isn't linked is told so.

## Ask, then use the answer
A **Conversation** (Shape) after the Hub lets you ask as often as you like. Each message is answered in the **Chat** tab, and nothing linked after the Conversation runs. When an answer is the one you want, press **Use this** under it: what is linked after the Conversation runs once, with that answer.

A project saved before the Hub keeps working: when you open it, an LLM Chat or an Ask Agent is a Hub with an Agent card, and a Chat is a Conversation with a Hub before it. A project from before agents gets its agents too, named after the assistant or the widget. **Save** stores it all.

## Several outputs from one Hub
Link the Hub's **Hub** output to as many Shape widgets as you like. Each has a **Request**: what it should make, in your words. The Hub's agent answers each request from the same tables and knowledge. An empty Request uses the Hub's Brief.

| Widget | With a Hub and a Request | With ready data linked |
|---|---|---|
| **Table** | rows and columns the agent works out; **Columns** names the columns you want | a linked text that holds a table is read, with no model |
| **Data** | the fields you define, read from the agent's answer and checked against their types; as a table and as JSON or XML | the fields are read from the linked documents or text (the Hub's agent reads them) |
| **Chart** | draws the rows the agent works out | draws the linked table |
| **Spreadsheet** | adds a sheet **Answer** with the rows the agent works out | saves the linked tables |
| **Document** | starts with what the agent writes | then holds what is linked, in link order |
| **Presentation** | builds the deck from a storyboard the agent writes | builds it from your storyboard file or text |
| **Audio** | narrates what the agent writes to be read aloud | narrates the linked deck or the document |

- Ready data wins: a Chart with a table linked asks no model, with or without a Hub.
- **Data** always needs a Hub, because an agent reads. Turn on **Stop on an empty value** when nothing may go on with a gap: the step stops and names the document and the field.
- **Data** was called Extract. A project saved before opens with a Hub and an Agent card before it, holding the agent it named.

## Exact numbers
An agent is shown at most 200 rows of a table. A total it added up from those rows would be wrong, so NeuRail does the adding:

- **In an answer.** When the tables linked to the Hub join (their ontology says how), the agent can ask NeuRail for totals: sums, counts, averages, the smallest and the largest value, by group and with a condition. NeuRail works them out over every row and the agent gets the result. Ask "Total bonus by department for 2026" and the numbers are exact. Under the answer it says how many rows the agent was shown, and that the totals are of every row.
- **Without an agent.** Link the Hub's **Table** output to **Calculate**, a **Chart** or a **Spreadsheet**. The Hub joins the linked tables into one table, with one row per the thing that reaches the most others; set **One row per** to choose another. No agent is needed and no model is asked.
- **Calculate** has **Keep rows where**: a condition such as `bonus_year = 2026 and bonus_amount > 0`. Only those rows are added up.
- A joined table holds at most 10,000 rows. When that cuts something, the result says both numbers.
- When one row links to several rows (two departments with the same ID), it is in the joined table once for each of them. The result and the answer say so, because a total of that row's own columns then counts it more than once.
- The agent can't ask for totals of a **Confidential** column, group by one or filter on one: NeuRail refuses, and the agent says so. Use Calculate for those: its result stays Confidential.
- The agent's model must be able to call tools to ask for totals. One that can't answers from the rows it was shown, and the note under the answer says how many that was.
- With totals to ask for, the agent is shown the first 20 rows of a table that has more than 200, so that the question also fits a small local model.

Try it: `dotnet run scripts/make-bonus-demo.cs <folder> 5000`, then the folder's `README.md`.

## Before you start
1. An administrator turns tools on and adds them on the **Tools** page. A tool gets a name such as `find_order`, a description and its inputs. The description is what the model reads, so say what the tool does and what each input is, with an example.
2. The administrator marks a tool **only reads** when it changes nothing anywhere. Every other tool asks before each use.
3. You need a model that can call tools. `qwen3:4b` in Ollama was tried and can; a larger model makes fewer mistakes.

## Build one
1. Add a **Hub** (Think) and link your question to **Brief**. Texts it may use go into **Context**.
2. Add an **Agent** card, pick its agent or make one with **+**, and link the card to the Hub's **Agent**.
3. In the agent, under **Tools**, choose each tool it may use. It can't use any other, whatever a document or the model says.
4. Run. The first time, the project asks you to read and confirm the tools' scripts, and again whenever a tool changes.

The terminal shows each call as it happens: the tool, what it was sent, what came back, and how long it took.

## When it asks you
The run waits and shows the tool, the exact inputs, and whether the tool may use the network.

- **Read the inputs.** A model chose them, and a document it read may have talked it into them.
- **Allow once** runs exactly what you see, one time. **Refuse** goes on without it, and the agent says what is missing.
- With the keyboard: the question has the focus, Tab goes to **Refuse** and **Allow once**, and Enter answers.
- Without an answer in 15 minutes it counts as refused. Your thinking time doesn't count as the step's time.
- Only you can answer, for a run you started. It works the same in the Chat tab.
- **Step** and **Continue** are for breakpoints. They don't answer the question.
- To be asked before every call, also of tools that only read, turn on **Ask before every tool call** in the agent.

If you close the page, the run goes on and its question waits for you: open the project again and answer it before the 15 minutes are over.

## Its limits
The first two are the agent's own settings.

| Setting | Starts as | What happens at the end |
|---|---|---|
| Most steps | 10, at most 50 | Each call is a step, also one that fails or is refused. The agent then answers from what it found, with a warning. |
| Most tokens | 50,000 | The agent stops with what it has, with a warning. |
| Time | 10 minutes for a Hub whose agent has tools; the administrator can set another limit for the Hub | The step fails. |

**Check** shows the most model calls and tokens a run could use. After a run it uses the real numbers.

## Several agents: a lead and its helpers
When a task has different parts, let a **Lead Agent** share it among Hubs, each with its own agent. The lead has no tools. It gives one helper a task, reads the answer, and goes on until it can answer.

1. Add **Lead Agent** (Think) and pick its agent. It comes with a frame. Link your question to **Task**.
2. Drop a **Hub** into the frame for each helper, at most 20. Its two links to the lead are drawn for you: the task arrives as its Brief.
3. Give each helper a short name, such as *Order clerk*, and link an **Agent** card to it, with an agent of its own and its tools. The card can stand outside the frame. In that agent, fill in **What it is for**: "Finds an order by its number and says its status". The lead chooses by the name and this text.
4. Run.

- **Who did what:** each task shows in the terminal with the helper it went to. The cards show tasks, calls and tokens. A helper the lead didn't need is shown as not taken.
- **A helper knows only its task.** It doesn't see your question, what the lead read or what another helper found, unless the lead writes it in the task. You can link a text to a helper's **Context** yourself.
- **Each helper keeps its own tools and questions.** The lead can't give a helper a tool, and you are still asked before each call that may change something. The question shows on the helper's card and says for which task it is.
- **One budget for all:** the lead's **Most steps** (20, at most 50) and **Most tokens** (100,000) count for the lead and its helpers together. Each task and each tool call is a step. A helper's own limits hold too, for each task.
- **Time:** the lead has 10 minutes for itself. Its clock stops while a helper works; the helper has its own time.
- **A helper that fails** doesn't stop the run: the lead is told and goes on, with a warning.
- **A Confidential text** in one helper counts for the lead and every helper: they all need a local model, and tools that can't use the network.

Start with one Hub. A lead costs more steps, tokens and time, and is worth it when the parts need different tools.

## If something goes wrong
| You see | Do this |
|---|---|
| This model can't call tools | Pick one that can, such as `qwen3:4b`. |
| The agent used up its steps | Raise **Most steps** in the agent, or ask for less at once. |
| The agent used up the lead's steps | Raise **Most steps** on the lead. |
| The project has no agent of that name | The workflow came from another project. Pick an agent in the card's **Agent** field, or make one with **+**. |
| The Hub has no agent to do this | Link an Agent card to the Hub's **Agent** input. |
| The Hub has no Brief to answer | Link a text to its **Brief**, or unlink its **Answer**. |
| Use this isn't shown | Nothing is linked after the Conversation. Link its **Answer** to what should be made from it. |
| The agent has no assistant | Open the agent with the pencil and pick one. |
| The lead never asks a helper | Say more clearly what the helper is for, or use a larger model. |
| A helper gets no task from the lead | Link the lead's **To helpers** to its **Brief**, and its **Answer** to the lead's **From helpers**. |
| It didn't finish in time | A model on a small graphics card is slow: about 100 seconds for two lookups. Use fewer tools or a faster model, or ask the administrator for more time: `Flowchemy:Limits:WidgetTimeouts`, with `"flowchemy.hub": 900` for 15 minutes (`"flowchemy.ask-agent"` or `"flowchemy.agent"` in an older setting; that line now needs the new name). |
| It forgets what it found | Ollama gives a model a short memory unless it is set otherwise (often 4,096 tokens). Give the model a longer context in Ollama, or use tools with short answers. |
| A Confidential text is refused | Use a local model, and only tools that can't use the network. On Windows NeuRail can't cut a tool off the network, so every tool counts as one that can. |
| The same tool call is refused each time | The tool was changed. Run again and confirm it. |

A Hub whose agent has tools, or that has Knowledge linked, runs every time, and so does every widget a Hub is linked to. A Hub that only answers a Brief is reused from an earlier run while its Brief and its agent stay the same.
