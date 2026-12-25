# Runs and history: what a run is, and how to go back

## A run goes on without you
When you press **Run**, the server saves your request first and then runs it. The run is the server's from then on.

- **You can close the tab or reload the page.** The run goes on. When you open the project again while it still runs, the Run panel opens, catches up from the first event and goes on.
- **A lost connection doesn't lose the run.** The page takes the run up again where it left off. If it can't, it says so; the run itself still finishes, and **Executions** shows how.
- **Cancel stops the run.** It is the only way to stop one, and only you can stop a run you started.
- A run that waits for you (at a breakpoint, or when an Agent asks before it acts) waits for 15 minutes by default, then ends.
- You can have 10 runs waiting or running at once. One more is refused until one ends.

## Executions
**Executions** lists every run of your workspace, newest first. A run says:

| It says | It means |
|---|---|
| **Waiting** | the request is saved and the run hasn't started yet |
| **Running** | it runs now; you can't delete it until it ends |
| **Succeeded**, **Failed**, **Cancelled** | how it ended |
| **Interrupted** | the server stopped or restarted while it ran. Nothing is run again for you: run it again when you need the result |

Each run also says which **version** of the workflow it used, or **unsaved changes** when you ran the canvas before saving. Open a run to replay it in the terminal.

## Versions
Each **Save** that changes the workflow makes a version: 1, 2, 3 and so on, with who saved it and when. A save that changes nothing makes none, and neither does moving or zooming the canvas.

Open **History** from the project's settings menu to:

- **Compare** two versions: which widgets and links were added, removed or changed.
- **Restore** a version. This saves its content as a new version, so nothing is lost: version 2 restored on top of version 5 becomes version 6. If someone saved the workflow since you opened the page, Restore asks you to reload first.

Versions stay with the project in your NeuRail. An export holds the workflow as it is now, without its history.

## What is kept
- The run's request: its options and the run inputs you typed. A Chat message is kept only when **Memory** is on.
- The workflow as it was run. For a run of unsaved changes this is a draft copy, kept as long as a run names it.
- The run's events, as you see them in the terminal. What an Agent showed you when it asked is kept as the names of its inputs, without their values.
