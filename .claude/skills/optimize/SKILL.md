---
name: optimize
description: Behaviour-preserving refactoring pass for reuse and minimalism across widgets, base classes, tests and docs.
argument-hint: "[optional scope: path or area]"
disable-model-invocation: true
---
# Optimize for reuse and minimalism (P10, W5)

Scope: $ARGUMENTS (default: all of `src/` and `tests/`).

1. Measure first and keep the numbers: lines of code per project and per widget; repeated code (similar method bodies, repeated validation or parsing, copy-pasted test setup); public APIs nothing uses; docs that repeat each other.
   If the session lists the GoF patterns skill, run it on the scope as well: it flags over-engineered, misapplied or degraded patterns, which are candidates for simplification.
2. Propose up to 7 changes ranked by lines saved and risk: what moves where (base class, helper, TestKit, shared doc section), expected LOC delta, public API impact. Wait for the owner's pick unless they said "go".
3. Apply one change at a time; tests stay green after each. Core public APIs stay stable unless the owner approved a change (then follow `.claude/rules/core.md`).
4. Re-measure and report before/after: LOC by project, widgets using shared helpers, coverage. Log the result in the current iteration's progress log, and add an **Amendments** line to older iteration docs whose descriptions moved.
