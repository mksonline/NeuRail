---
name: audit
description: Run the architecture and security reviewers on recent changes and merge their findings into one ranked list.
argument-hint: "[optional: git range or path]"
disable-model-invocation: true
---
# Audit

Target: $ARGUMENTS (default: everything changed since the current iteration's first commit, including uncommitted work; if that commit can't be found, the last 10 commits).

1. Run the `architecture-reviewer` and `security-reviewer` subagents in parallel. Give each the target and the path of the current iteration doc.
   If the session lists the GoF patterns skill, run it on the target too and merge its Over-engineered and Misapplied verdicts as findings.
2. Merge their reports: drop duplicates, rank **Must** → **Should** → **Could**, keep `path:line` references.
3. Reply with the ranked list (≤ 30 lines) and a suggested fix order. Change no code unless the owner says so; then fix Must items first, with tests, and re-run only the reviewer whose findings you fixed.
