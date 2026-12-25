# NeuRail: objectives and principles

> **Owner:** the repository owner (mksonline). This file is the source of truth for *what* we build and *why*. Claude may propose changes but never changes the intent on its own. Other docs cite these IDs (P3, DV6, W5…).

## Vision
NeuRail is a Flowise-style application on a pure .NET stack: .NET 10 on the back end, Blazor (WebAssembly inside a Blazor Web App) on the front end for a lag-free experience. Users chain **widgets** on a canvas into workflows that analyse inputs and produce the outputs they need: presentations, professional documents, tabular data and more. Widgets and workflows will keep growing. The app must adapt quickly to workflow changes and show results clearly, so users can make informed decisions about the output.

## Core principles (P)
| ID | Principle | In practice |
|---|---|---|
| P1 | Modular code with base classes and well-organized design patterns, so new features, widgets and capabilities need minimal change to the core. | Extension points (`ARCHITECTURE.md` §9) instead of edits; template-method base classes; registries; dependency injection. |
| P2 | Highly secure; follows security best practices and legal constraints. | `SECURITY.md` baseline; safe defaults; package licence policy. |
| P3 | The community can add front-end or back-end features without circumventing the core principles. | UI registries (editors, node renderers, output renderers) and back-end contracts; nobody needs to fork the core. |
| P4 | The community can add features easily, with minimal code change, through reusable interfaces. | A widget is one class plus tests; one line registers a widget assembly. |
| P5 | Runs on Windows and Linux, directly or in Docker; no macOS for now (owner, 2026-12-24, DEC-150). | No OS-specific APIs; CI on both OSes; one container image. |
| P6 | One public code repository: https://github.com/mksonline/NeuRail. | Code, docs and iteration history all live in the repo. |
| P7 | Very easy local installation and setup, standalone or with Docker. | `dotnet run` or `docker compose up` with zero configuration; first-run setup in the browser. |
| P8 | Users can import and export projects as JSON (or a similarly simple template) that is easy to read and edit in Notepad++. Imports show detailed errors and recommendations. | `WORKFLOW_FORMAT.md`; every issue has a code, a location and a suggested fix. |
| P9 | Runs locally and in the cloud (AWS, Azure, …). | Configuration via environment variables, containers, pluggable storage. |
| P10 | Optimize reusability and minimalism on every iteration, or as the owner defines. | Revisit step in every iteration; `/optimize`; rule of two. |
| P11 | Sovereign AI: can run local LLMs when required. | Ollama and OpenAI-compatible local servers are first-class; works offline; no telemetry. |
| P12 | Like Claude Desktop, the app can remember chats, but only if the user opts in in settings. | Off by default; users can view and delete what is remembered (roadmap). |
| P13 | Optimize token usage to save cost during planning and development. | Lean `CLAUDE.md`, docs read on demand, iteration index, subagents, one milestone per session. |
| P14 | Building a workflow is ultra fast, helpful and cheap for the person developing it. | The shortest edit-run-check loop: reuse what didn't change, draft renders and samples while building, estimates before costly runs, *Why did this run?*; a speed and cost section in every milestone plan and an audit in M14 (DEC-089, DEC-090). |

## Development objectives (DV)
| ID | Objective |
|---|---|
| DV1 | Every development iteration and feature addition is demoable. |
| DV2 | Start with the fewest widgets, then keep adding widgets and features. |
| DV3 | Adjust boilerplate code whenever a feature, capability or widget is added, so the core principles stay met. |
| DV4 | Use code comments so documentation can be generated easily. |
| DV5 | Unit tests with close to 100% code coverage. |
| DV6 | Iteration documents in `docs/iteration` drive development. Before working on the latest iteration, Claude revisits all iterations to maximize reuse, abstraction and minimalism, and optimizes earlier iterations' base classes, widgets, documents and tests as needed. |
| DV7 | When iteration details are given in chat, Claude creates `docs/iteration/iteration_N_<date>.md` (N = next natural number, date = today). |
| DV8 | Iteration 1 stands up the Flowise-like interface with security, project workspace, canvas and widget panel, and demos a "hello world" workflow. |

How DV6 stays affordable: `docs/iteration/README.md` keeps a condensed index of every iteration that Claude reads each time; the switch `Revisit mode: full` makes Claude read every iteration doc in full instead.

## Widget objectives (W)
| ID | Objective |
|---|---|
| W1 | Every widget extends the core classes and interfaces so the core principles hold. |
| W2 | Widgets expose public properties that users configure. |
| W3 | Widgets are serializable (P8). |
| W4 | Widgets can take input from other widgets and produce output for others in a declared format. Whether this is fixed by the developer or configurable by the user depends on the widget. |
| W5 | As widgets are added, common features move into the base widget, and child widgets are optimized to need fewer lines of code and reuse more. |
| W6 | Widgets appear in a dockable widget panel, grouped into categories as in Flowise. The developer sets the category as a property. |
| W7 | The base widget provides linkable input and output ports, common properties, serialization and common error handling. |

## Workflow objectives (F)
| ID | Objective |
|---|---|
| F1 | A mostly Flowise-like UI: drag, link, edit properties, and so on. |
| F2 | Start from a blank-slate interface resembling Flowise with minimal widgets, e.g. document loader, prompt template and LLM. |
| F3 | Later iterations add more widgets and workflow capabilities. |

## When principles pull in different directions
Default order (the owner may reorder):
1. Security, privacy and legal (P2)
2. Correctness and data integrity, including round-trip fidelity (P8)
3. Extensibility and stable contracts (P1, P3, P4)
4. Minimalism and reuse (P10)
5. Performance and user experience
6. Token and compute cost (P13) and developer speed (P14), never at the expense of 1–3
