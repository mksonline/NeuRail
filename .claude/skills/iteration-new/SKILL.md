---
name: iteration-new
description: Create the next iteration document in docs/iteration from iteration details the owner gives in chat. Use whenever the owner describes a new iteration, even without the command.
argument-hint: "[iteration details]"
---
# Create the next iteration document

Owner's input: $ARGUMENTS
(If empty, use the iteration details from the conversation.)

1. Find the next number N: list `docs/iteration/iteration_*_*.md` and add 1 to the highest. Get today's date as YYYY-MM-DD (`date +%F` in Bash, `Get-Date -Format yyyy-MM-dd` in PowerShell).
2. Read `docs/iteration/README.md` (protocol and index) and `docs/iteration/_TEMPLATE.md`. Skim `docs/PRINCIPLES.md`, `docs/ROADMAP.md` and the **Outcome → Follow-ups** of the latest closed iteration.
   If the session lists Superpowers' brainstorming skill, use it to shape the goal and milestones before writing.
3. Write `docs/iteration/iteration_N_<date>.md` from the template:
   - Keep the owner's intent and wording. Turn it into a goal, a demo script, in/out scope and requirements with acceptance criteria (ids `RN.x`).
   - Pull relevant follow-ups and roadmap items into scope or into "Revisit and refactor"; mark pulled roadmap items "→ Iteration N" in `docs/ROADMAP.md`.
   - Propose milestones that each end in something demoable.
   - Put anything unclear under "Owner decisions" with the default you would assume. Ask the owner (at most 3 questions) only if a wrong guess would waste a milestone.
   - Aim for ≤ 200 lines. No code.
4. Add a row to the index in `docs/iteration/README.md` with status **Planned**.
5. Reply with the file path, a 5-line summary, open questions with your defaults, and: "Next: review the doc, then `/iteration-run N`."
