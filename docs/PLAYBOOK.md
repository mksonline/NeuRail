# Playbook: building NeuRail with Claude Code

For the owner and contributors: how this repo is set up for Claude Code, how a working session runs, and how to change the instructions as the project grows.

## 1. How the kit is organised
| File | Loaded | Purpose | Change it when… |
|---|---|---|---|
| `CLAUDE.md` | every session | project map, stack, commands, golden rules | a rule applies to all work (keep it under 200 lines) |
| `.claude/rules/*.md` | when Claude touches matching files | area rules: widgets, core, UI, server/security, tests, docs | a rule applies to one area |
| `.claude/skills/*/SKILL.md` | when invoked | procedures: `/iteration-new`, `/iteration-run`, `/iteration-close`, `/widget-new`, `/optimize`, `/audit` | a procedure changes, or a new one repeats 3+ times |
| `.claude/agents/*.md` | when delegated | read-only reviewers: architecture and security | you want a new kind of review |
| `.claude/settings.json` | every session | shared permissions (allow / ask / deny) and environment | a team-wide permission changes (personal ones go in `.claude/settings.local.json`, which git ignores) |
| `docs/PRINCIPLES.md` | on demand | your requirements | your intent changes |
| other `docs/*.md` | on demand | living architecture, guides, policies, decisions | the system changes (Claude keeps these current) |
| `docs/iteration/` | index every iteration | protocol, index, iteration specs | every iteration |
| `.editorconfig`, `Directory.Build.props`, `Directory.Packages.props`, `global.json` | every build | style, quality gates, package versions, SDK pin | a convention should be enforced by tooling |

Why this shape: whatever is always loaded costs tokens on every message, so only the essentials sit in `CLAUDE.md`. Everything else loads when it's relevant (P13).

## 2. First-time setup
1. Install the .NET 10 SDK, Git and Claude Code. Optional: Docker Desktop, and Ollama with a small model (for example `ollama pull llama3.2`).
2. `git clone https://github.com/mksonline/Flowchemy && cd Flowchemy` (the repository and folder keep the Flowchemy name for now, DEC-061). The kit (`CLAUDE.md`, `.claude/`, `docs/`) is already in the repo.
3. Owner: answer "Owner decisions" at the top of `docs/iteration/iteration_1_2026-11-15.md`, or keep the defaults. The licence (DEC-012) is one of them.
4. Run `claude` in the repo root. Check `/context all` (CLAUDE.md is listed under Memory files), then type `@` and confirm that `architecture-reviewer` and `security-reviewer` are offered.

## 3. The iteration loop
```
/iteration-new <iteration details>    creates docs/iteration/iteration_N_<date>.md (describing it in chat works too)
   …review and edit the doc…
/iteration-run N                      revisit + plan → you approve → milestone M1 is built
/clear
/iteration-run N M2                   next milestone in a fresh, cheap context
   …one milestone per session…
/audit                                architecture + security review of the iteration
/iteration-close N                    Definition of Done, docs, outcome, index
git push, gh pr create --base main, tag iteration-N
```
Iteration 1 skips `/iteration-new` because its doc already exists: start with `/iteration-run 1`.

Any time: `/widget-new <Name> <Category> <what it does>` · `/optimize [area]` · `/audit [git range]`.

## 4. Changing instructions
| You want to… | Do this |
|---|---|
| Change a requirement or priority | Edit `docs/PRINCIPLES.md`, and mention the change in the next iteration doc |
| Add a rule for all code | One line in `CLAUDE.md` under Golden rules or Working agreement |
| Add a rule for one area | Edit or add `.claude/rules/<area>.md` with `paths:` globs |
| Change a procedure | Edit that skill's `SKILL.md` |
| Add a repeatable command | New `.claude/skills/<name>/SKILL.md`; add `disable-model-invocation: true` if only you should trigger it |
| Add a reviewer | New `.claude/agents/<name>.md` with read-only tools (and a smaller model if the review is routine) |
| Allow or block a command | `.claude/settings.json` (team) or `.claude/settings.local.json` (just you) |
| Record a decision | New row in `docs/DECISIONS.md` |
| Have Claude re-read every iteration doc in full | Set `Revisit mode: full` in `docs/iteration/README.md` |

After changing instructions, start a fresh session (`/clear`) so they load. Now and then run `/doctor prompt-audit` (recent Claude Code versions) to catch contradictions and stale references.

If other AI coding tools should share these instructions later, rename `CLAUDE.md` to `AGENTS.md` (recent Claude Code versions read it directly), or keep a `CLAUDE.md` that contains only the line `@AGENTS.md`.

## 5. Saving tokens (P13)
- One milestone per session, with `/clear` in between. The iteration doc's progress log carries the state across sessions.
- In a long session, `/compact <what to keep>`; `/context` shows what's using the space.
- Choose the model per task with `/model`: a stronger model for planning, Core design and reviews; a faster one for routine widgets, tests and docs. The architecture reviewer is pinned to Sonnet in its frontmatter (`model: sonnet`); the security reviewer follows the session model.
- Ask for summaries rather than dumps ("list the failing tests", not "paste the output").
- Point Claude at files with `@path` instead of describing where things are.
- Keep `CLAUDE.md` short. Move detail into rules (loaded by path) or skills (loaded on use).

## 6. Permissions
- Shared defaults in `.claude/settings.json`, written twice: as `Bash(...)` rules and as `PowerShell(...)` rules, because on Windows Claude Code may run commands in PowerShell, which Bash rules don't cover. Build, test, format, `dotnet run`, `docker compose up` and local git (add, commit, new branches, tags) are allowed; adding packages, pushing, destructive git (including discarding uncommitted changes) and EF database commands ask first. PowerShell rules match case-insensitively, so there only `git switch --create` is pre-approved for new branches (`-c` would also match `-C`, which resets an existing branch).
- Claude's file tools can't read secret files (`.env` files, keys and certificates, `secrets/`, `App_Data/keys`, user secrets, `appsettings.*.local.json`). Shell commands aren't fully covered by those rules, so keep real secrets out of the repo folder (user secrets or environment variables).
- Personal settings go in `.claude/settings.local.json` (git ignores it), for example the SSH client Claude uses to push (`env.GIT_SSH_COMMAND`).
- Plan mode (Shift+Tab) suits the planning step; accept-edits mode speeds up routine milestones.

## 7. When Claude drifts
- **Ignores a rule:** check that its file loaded: `/context all` lists `CLAUDE.md` under Memory files, while a rule in `.claude/rules/` isn't listed there and loads only when Claude reads or edits a matching file; make the rule concrete and checkable; move area-specific rules into `.claude/rules/`.
- **Repeats a mistake:** add a test or an analyzer rule (tooling beats prose), or one clear line in the right rule file.
- **Over-engineers:** point to golden rule 3 (rule of two) and run `/optimize`.
- **Loses the thread in a long session:** have it update the progress log, then `/clear` and `/iteration-run N M<x>`.
