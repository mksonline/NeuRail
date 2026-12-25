# Runs and history: what a run is, and how to go back

## A run goes on without you
When you press **Run**, the server saves your request first and then runs it. The run is the server's from then on.

- **You can close the tab or reload the page.** The run goes on. When you open the project again while it still runs, the Run panel opens, catches up from the first event and goes on.
- **A lost connection doesn't lose the run.** The page takes the run up again where it left off. If it can't, it says so; the run itself still finishes, and **Executions** shows how.
- **Cancel stops the run.** It is the only way to stop one, and only you can stop a run you started.
- A run that waits for you at a breakpoint waits for 15 minutes by default, then ends. A question an Agent asks before it acts waits as long; without an answer it counts as refused, and the run goes on.
- You can have 10 runs waiting or running at once. One more is refused until one ends.

## Pause, step and continue
- **Pause** in the terminal's toolbar asks the run to wait before its next widget. The step that runs now finishes first. Any run can be paused, with or without breakpoints.
- At a pause, **Step over**, **Step into**, **Continue** and **Stop** work as at a breakpoint.
- These are commands on the run, not on the page. Pause in one tab and continue in another: every tab of yours follows the same run.
- Only you can pause, step, continue or stop a run you started.

## When a run waits for a place
NeuRail runs a limited number of runs at once, so one person or one workspace can't keep the others waiting.

- By default 5 of your runs run at once, 15 in your workspace and 30 on the server. Of those, 3 of yours (9 in the workspace, 18 on the server) may wait for a person: runs that stop at breakpoints, runs where an Agent may ask before it acts, and runs you paused.
- A run over a limit isn't refused. The Run panel says **Waiting for a place** and whose limit it is, and the run starts by itself when one of the others ends. **Cancel** takes it out of the line.
- **Pause** needs one of the places for runs that may wait for you. With none free, the run goes on and NeuRail says so.
- Your administrator can change these numbers in the server's settings.

## Executions
**Executions** lists every run of your workspace, newest first. A run says:

| It says | It means |
|---|---|
| **Waiting** | the request is saved and the run hasn't started yet; the line under it says what it waits for |
| **Running** | it runs now; you can't delete it until it ends |
| **Paused** | it waits for the person who started it, at a pause or with a question |
| **Succeeded**, **Failed**, **Cancelled** | how it ended |
| **Interrupted** | the server stopped or restarted while it ran. Nothing is run again for you: run it again when you need the result |

A run of yours that still waits or runs has a **Stop** button in the list. Other people's runs show where they are, without the button.

Each run also says which **version** of the workflow it used, or **unsaved changes** when you ran the canvas before saving. Open a run to replay it in the terminal.

## Versions
Each **Save** that changes the workflow makes a version: 1, 2, 3 and so on, with who saved it and when. A save that changes nothing makes none, and neither does moving or zooming the canvas.

Open **History** from the project's settings menu to:

- **Compare** two versions: which widgets and links were added, removed or changed.
- **Restore** a version. This saves its content as a new version, so nothing is lost: version 2 restored on top of version 5 becomes version 6. If someone saved the workflow since you opened the page, Restore asks you to reload first.

Versions stay with the project in your NeuRail. An export holds the workflow as it is now, without its history.

A version holds everything that was saved, also a password or key that was typed into a field. If Check warned about one (FCH3011) and you moved it to an API key, the earlier versions still hold it: change the key at its provider too.

## What is kept
- The run's request: its options and the run inputs you typed. A Chat message is kept only when **Memory** is on.
- The workflow as it was run. For a run of unsaved changes this is a draft copy, kept as long as a run names it.
- The run's events, as you see them in the terminal. What an Agent showed you when it asked is kept as the names of its inputs, without their values.
