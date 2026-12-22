---
name: iteration-close
description: Verify the Definition of Done, run the final reviews and record the outcome of an iteration.
argument-hint: "[iteration number]"
disable-model-invocation: true
---
# Close an iteration

Iteration: $ARGUMENTS (default: the one In progress).

1. **Definition of Done** (`docs/iteration/README.md`). Check each item; fix gaps before going on:
   - `dotnet run scripts/check.cs` passes: clean build, all tests green, coverage gates met.
   - Every requirement's acceptance criteria are met, or the gap is a follow-up the owner agreed to.
   - The demo script runs end to end. Run it yourself where possible and list any step that needs a human.
   - Use Superpowers' verification-before-completion skill when the session lists it.
2. **Reviews**: if `/audit` hasn't run since the last change, run the `security-reviewer` and `architecture-reviewer` subagents on the iteration's diff (from the iteration's first commit to HEAD). Fix every **Must**; record the rest as follow-ups.
3. **Docs**: update whatever changed: `docs/ARCHITECTURE.md`, `docs/WIDGET_GUIDE.md` (catalog and samples), `docs/WORKFLOW_FORMAT.md`, `docs/SECURITY.md`, `docs/CONVENTIONS.md`, `docs/DECISIONS.md` and `docs/decisions/` (statuses, packages), `docs/ROADMAP.md`, `README.md`, and the Commands section of `CLAUDE.md`.
4. **Outcome**: fill section 14 of the iteration doc: summary (≤ 5 lines), changes vs plan, decisions (DEC ids), follow-ups, metrics (tests, coverage by area, LOC by project).
5. **Index**: set status **Done** and put a condensed summary (≤ 2 lines) and the key decisions into the index row.
6. Commit `docs: close iteration N`. Suggest the tag `iteration-N` and a PR to `main` (`gh pr create --base main --fill`); don't push or open it unless asked.
7. Reply with the outcome summary, the follow-ups and anything the owner should decide before the next iteration.
