# Agents: let a model use your tools

To try it on Claude with ready-made workflows and tools: [claude-demo.md](claude-demo.md).

An **Agent** answers a question by using tools you chose. It looks something up, reads the result, looks up more if it needs to, and then answers. Before it changes anything it asks you.

## Before you start
1. An administrator turns tools on and adds them on the **Tools** page. A tool gets a name such as `find_order`, a description and its inputs. The description is what the model reads, so say what the tool does and what each input is, with an example.
2. The administrator marks a tool **only reads** when it changes nothing anywhere. Every other tool asks before each use.
3. You need a model that can call tools. `qwen3:4b` in Ollama was tried and can; a larger model makes fewer mistakes.

## Build one
1. Add **Agent** (Models) and link your question to **Question**. Texts it may use go into **Context**.
2. Pick the connection and the model, as in LLM Chat.
3. Under **Tools**, add each tool it may use. It can't use any other, whatever a document or the model says.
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
- To be asked before every call, also of tools that only read, set **Ask before** to every call.

If you close the page, the run goes on and its question waits for you: open the project again and answer it before the 15 minutes are over.

## Its limits
| Setting | Starts as | What happens at the end |
|---|---|---|
| Most steps | 10, at most 50 | Each call is a step, also one that fails or is refused. The agent then answers from what it found, with a warning. |
| Most tokens | 50,000 | The agent stops with what it has, with a warning. |
| Time | 10 minutes; the administrator can set another limit for Agents | The step fails. |

**Check** shows the most model calls and tokens a run could use. After a run it uses the real numbers.

## Several agents: a lead and its helpers
When a task has different parts, let a **Lead Agent** share it among Agents. The lead has no tools. It gives one helper a task, reads the answer, and goes on until it can answer.

1. Add **Lead Agent** (Models). It comes with a frame. Link your question to **Task**.
2. Drop an **Agent** into the frame for each helper, at most 20. Its two links to the lead are drawn for you.
3. Give each helper a short name, such as *Order clerk*, its own tools, and fill in **What it is for**: "Finds an order by its number and says its status". The lead chooses by the name and this text.
4. Run.

- **Who did what:** each task shows in the terminal with the helper it went to. The cards show tasks, calls and tokens. A helper the lead didn't need is shown as not taken.
- **A helper knows only its task.** It doesn't see your question, what the lead read or what another helper found, unless the lead writes it in the task. You can link a text to a helper's **Context** yourself.
- **Each helper keeps its own tools and questions.** The lead can't give a helper a tool, and you are still asked before each call that may change something. The question shows on the helper's card and says for which task it is.
- **One budget for all:** the lead's **Most steps** (20, at most 50) and **Most tokens** (100,000) count for the lead and its helpers together. Each task and each tool call is a step. A helper's own limits hold too, for each task.
- **Time:** the lead has 10 minutes for itself. Its clock stops while a helper works; the helper has its own time.
- **A helper that fails** doesn't stop the run: the lead is told and goes on, with a warning.
- **A Confidential text** in one helper counts for the lead and every helper: they all need a local model, and tools that can't use the network.

Start with one Agent. A lead costs more steps, tokens and time, and is worth it when the parts need different tools.

## If something goes wrong
| You see | Do this |
|---|---|
| This model can't call tools | Pick one that can, such as `qwen3:4b`. |
| The agent used up its steps | Raise **Most steps**, or ask for less at once. |
| The agent used up the lead's steps | Raise **Most steps** on the lead. |
| The lead never asks a helper | Say more clearly what the helper is for, or use a larger model. |
| A helper gets no task from the lead | Link the lead's **To helpers** to its **Question**, and its **Answer** to the lead's **From helpers**. |
| It didn't finish in time | A model on a small graphics card is slow: about 100 seconds for two lookups. Use fewer tools or a faster model, or ask the administrator for more time: `Flowchemy:Limits:WidgetTimeouts`, with `"flowchemy.agent": 900` for 15 minutes. |
| It forgets what it found | Ollama gives a model a short memory unless it is set otherwise (often 4,096 tokens). Give the model a longer context in Ollama, or use tools with short answers. |
| A Confidential text is refused | Use a local model, and only tools that can't use the network. On Windows NeuRail can't cut a tool off the network, so every tool counts as one that can. |
| The same tool call is refused each time | The tool was changed. Run again and confirm it. |

An agent with tools runs every time; its step is never reused from an earlier run.
