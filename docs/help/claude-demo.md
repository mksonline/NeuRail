# The Claude demo: your key, three runs

Three ready-made workflows on Claude, for the Claude steps of Iteration 7's demo: Claude in a **Hub**, an agent with two tools in a **Hub**, and a **Lead Agent** with two helpers. Each Hub gets its agent from the **Agent** card linked to it. Everything is prepared; the one thing missing is your key.

**The key has one place:** the credential named `Claude_demo`, in the vault. The assistant `Claude demo` uses it, and the project's four agents (Claude, Order agent, Order clerk, Note writer) use that assistant by name. NeuRail keeps a key only in its vault, so no file of the demo holds one, and none should: where this page shows `PASTE-YOUR-CLAUDE-KEY-HERE`, you paste your own.

You need: a Claude API key (from the Claude Console; the runs are short, and Anthropic bills them to the key's account), PowerShell 7 (`pwsh`) for the two tools, and an administrator's sign-in.

## 1. Make the files
```
dotnet run scripts/make-claude-demo.cs C:\neurail-claude-demo
```
Use a new, empty folder: the script refuses a folder that holds other files. The folder gets `claude-demo.flowchemy.json` (the project), `tools/find_order.ps1` and `tools/add_note.ps1`, `notes.txt` (where `add_note` writes) and `README.md` (the two tools' fields, ready to copy). A second run into the same folder keeps `notes.txt`.

## 2. Start NeuRail with tools turned on
```
dotnet run --project src/NeuRail.Web -- --Flowchemy:Tools:Enabled=true --Flowchemy:Tools:AllowWithoutNetworkIsolation=true
```
Open https://localhost:7080 and sign in as the administrator. The second setting is for Windows, which can't cut a tool off from the network; on Linux leave it out. Both hold for this start only.

**For your own computer only.** While NeuRail runs like this, every tool on its Tools page can run, as your account, and on Windows with the network even where a tool says "no network". Start it the usual way again after the demo.

## 3. Put your key in its place
1. **Credentials** → **Add New**. **Name:** `Claude_demo`. **Value:** `PASTE-YOUR-CLAUDE-KEY-HERE` ← replace this with your key. **Hosts:** `api.anthropic.com`. **Save**. The key goes nowhere but that host.
2. **Assistants** → **Add New**. **Name:** `Claude demo`, exactly so. **Provider:** Claude (Anthropic). **Base URL:** leave it as it is. **Credential:** `Claude_demo`.
3. **Models:** `claude-sonnet-5-6`, or press **List the provider's models** and keep the ones you want.
4. **Save**. Open it again with **Edit** and press **Test saved setup**: it shows the model's answer. A refused key says so and what to do.

To change the key later: **Credentials** → `Claude_demo` → **Edit**. The questions, what the tools return and the answers go to Anthropic, under the terms of the key's account. When you are done, delete the assistant and the credential, or revoke the key in the Claude Console.

## 4. Add the two tools
**Tools** → **Add tool**, twice, with the fields from the folder's `README.md`:

| | `find_order` | `add_note` |
|---|---|---|
| Language | PowerShell 7 | PowerShell 7 |
| Script | the text of `tools/find_order.ps1` | the text of `tools/add_note.ps1` |
| Inputs | `number` | `number`, `note` |
| Outputs | `result` | `result` |
| Allow the network | off | off |
| Only reads | **on** | **off** |

`find_order` knows three orders (1042 is late). `add_note` writes one line to `notes.txt` in the demo folder, so it changes something, and an agent asks you before each use.

## 5. Import the project
Open any project, then its menu → **Import** → `claude-demo.flowchemy.json`. With the assistant and the tools in place it imports with nothing to say. If you import first, it names what is missing (FCH5001, FCH5012) and waits: add them, or choose **Import anyway** and add them after.

The project **Claude demo** has three workflows; pick one in the workflow menu beside the project's name. Its four agents come with the file. **Check** on each should find no error and no warning.

## 6. Run them
| Workflow | Do | You should see |
|---|---|---|
| **1 Claude in a Hub** | **Run** | "Claude's answer" under Results, and the Claude step shows its tokens, in and out. |
| **2 An agent with tools** | **Run**. The first time, the project shows the two scripts: read them and **Confirm and run**. | The terminal shows the call to `find_order` with `1042` and what came back, with no question. Then the run waits and shows `add_note` with the exact number and note: **Allow once**. `notes.txt` has a new line, and the answer says what the agent found and did. Run again and **Refuse**: no line is written, and the agent says what is missing. |
| **3 A lead with helpers** | **Run**, and **Allow once** when the Note writer asks. | The terminal shows each task with the helper it went to. The Order clerk uses `find_order`; the Note writer asks, on its own Hub, before `add_note`. The cards show tasks, calls and tokens, and the answer says who did what. |

Every agent names the model `claude-sonnet-5-6`. To try another, open the agent with the pencil beside an Agent card's **Agent** field and change **Model**.

## If something goes wrong
| You see | Do this |
|---|---|
| Test or a run says the key was refused | Paste the key again under **Credentials** → `Claude_demo` → **Edit**. |
| The model isn't known | Set **Model** in the agent to one your account has. |
| FCH5011, tools are turned off | Start NeuRail as in step 2. |
| A tool without network permission is refused | On Windows, start with `AllowWithoutNetworkIsolation` as in step 2. |
| The tool stops because `pwsh` isn't found | Install PowerShell 7, or write the two scripts in Python on the Tools page. |
| The agent adds no note | Models differ. Ask it plainly in the Question, or use a larger model. |

More on agents: [agents.md](agents.md).

## What was tried without a key
The script, the two tool scripts under PowerShell, and `ClaudeDemoTests`: the project imports with nothing to say, each workflow passes Check, and each runs to its end through the real Claude provider against a server on the test's own computer that speaks Claude's format, with the question before `add_note`. **The run against Claude itself, with a real key, is yours:** nobody but you has entered a key.
