---
paths:
  - "docs/**/*.md"
  - "README.md"
  - "CONTRIBUTING.md"
---
# Documentation rules
- Living docs describe the current state, in the present tense, and stay short: people and Claude both read them (tokens).
- `docs/PRINCIPLES.md` belongs to the owner. Propose changes; don't make them unasked.
- Closed iteration docs never change except dated lines under **Amendments**.
- Keep the index in `docs/iteration/README.md` in sync whenever an iteration's status or summary changes.
- One file per decision (DEC-123): a new decision gets the next id as `docs/decisions/DEC-NNN.md` (the shape of the latest one: title, date, status, area, decision, why) and one row in the index, `docs/DECISIONS.md`. Superseded decisions are marked in both, never deleted; an id never changes. Read the one decision you need, not the folder.
- `docs/ARCHITECTURE.md` is the map; detail goes to `docs/architecture/<part>.md`, and each project keeps its short note (`src/NeuRail.*/README.md`: purpose, entry points, invariants, tests to run) current. The don'ts stay in `.claude/rules/`.
- `DocsLinkTests` (Core.Tests) checks links, decision ids, the index and the map; run it after moving or renaming a doc.
- Code samples in `docs/WIDGET_GUIDE.md` must match the current API: copy them from real code or tests.
