# Architecture review brief

## What I'm asking

Review this codebase as if you were designing it from scratch, knowing what you know now. Tell me what you would do differently and why.

Don't change any code yet. Explore the codebase and any architecture notes before you form opinions, then write your review to `docs/architecture-review.md`.

## How to use this brief

The goals below describe what I'm trying to achieve and why. They are not a specification or a checklist.

- If you see a better way to reach a goal than the one I describe, propose it.
- If a goal conflicts with a higher-priority one, or isn't worth its cost, push back.
- Raise important issues that fall outside this list. Some of the most valuable findings may be things I haven't thought of.
- Treat my examples as illustrations of intent, not as the only cases to support.
- Tell me what is already good and should stay. I'm not looking for change for its own sake.

## The product

This is a visual workflow platform built on .NET/Blazor. Business users design workflows by connecting widgets on a canvas. Each widget takes input, does one job (often with an AI agent), and passes a single output on. Workflows draw on data from many sources, use local or cloud models, and are published to production in a client's cloud or data center.

The long-term vision is a platform others can extend. The community builds widgets within boundaries the platform enforces. Non-technical users get a simple experience, and advanced users get full control when they want it.

## Context

- **Users:** non-technical business users who design workflows; advanced users who tune ontology and write custom Python tools; widget developers, including community developers whose code is untrusted.
- **Deployment:** published workflows run in the client's cloud or on-premises data center. *[Confirm: is a hosted SaaS version also planned?]*
- **Local model hardware:** a single consumer GPU with 16–32 GB VRAM.
- **Fixed constraints:** the core stays .NET/Blazor. Custom tools are written in Python.

## Goals, in priority order

### 1. Security, data protection and auditability

Assume some users and some widget authors are malicious. Community widgets and custom Python tools are untrusted code.

- **Isolation:** untrusted code runs sandboxed, with only the capabilities it is explicitly granted. It has no route to credentials, secrets or data it wasn't given.
- **Leak prevention:** sensitive data must not escape through exports, SQL or Cypher injection, printing to outputs or logs, or custom tools.
- **Sensitive data:** fields in DataTables are tagged as sensitive automatically (personal data, credentials, financial data and similar). Users can override a tag, but an overridden field keeps a visible warning. Sensitive values are masked or redacted wherever someone without the right to see them would see them.
- **Roles and audit:** role-based access control. Record who created, edited, published and ran each workflow, when, and with what privileges. Logs are detailed enough to trace back any incident or suspicious activity.
- **To consider:** should a field's sensitivity limit which models may see it (for example, sensitive fields go only to local models)?

### 2. Widget architecture and reuse

A widget developer writes only the widget's logic. The core handles everything else.

- **No presentation code:** widget developers don't think about how a widget appears on screen. The core renders the widget's UI from what it declares (inputs, output, settings).
- **Security can't be bypassed:** widgets run inside the core's security boundaries (goal 1). The developer focuses on input, processing and output, and has no way around those boundaries.
- **Serialization:** each widget defines how its state is serialized and deserialized, so an exported project can be imported and recreated exactly. Widget types version their serialized format, with migrations, so older exports still import after a widget is updated.
- **Clean abstractions:** shared features live in the core. Use GoF patterns where they genuinely fit, not for their own sake, to cut clutter and duplication.
- **Workflows as widgets:** a saved workflow behaves like a single unit of logic. Every widget has exactly one output. A reusable workflow has exactly one designated output widget, and its inputs are all the unconnected inputs in the workflow. A Workflow widget embeds a copy of a saved workflow, not a live reference, so later edits to the source don't affect it. The copy records its source and version and shows when an update is available; the user decides whether to apply it.
- **Loops:** a workflow whose graph forms a loop is flagged with a clear message showing where the loop is, and stays in an error state (not executable) until fixed.
- **Consolidation:** where several widgets share most of their features, merge them into one configurable widget, as long as it stays simple to configure.

### 3. Workspace and smart reuse

Each project has its own workspace for intermediate data, cache and plans. Don't redo work whose result would be the same as last time.

Example: a presentation widget reads user-provided guidelines and produces a version an agent can use more easily. If the guidelines haven't changed since the last run, the stored version is reused instead of spending tokens to regenerate it.

Generalize this across widgets and workflows. A derived result is reused until something that affects it changes: the source content, the widget's logic or prompt, the model or its settings, or the upstream results it depends on. Only the affected steps re-run. Users can see what was reused and can force a refresh.

### 4. User experience

The interface hides complexity from non-technical users without limiting advanced users.

- **Live terminal:** gives feedback while a workflow is designed and run, helps with debugging, and suggests tweaks for better results.
- **Warnings and errors:** widgets and their properties show clear signs for operations that aren't allowed, settings likely to produce unexpected results, failed validation and similar. Some of this already exists in the widget code. Review it and suggest how to make it consistent everywhere.
- **Findability:** widgets have clear names, are grouped into understandable categories, and are easy to search.

### 5. Ontology

Ontology should be automatic, layered and editable, and should start simple and grow over time.

- **DataTables:** a workflow can include data of many types (CSV, Excel, tables, views, SQL, Cypher, parameterized SQL or Cypher) from many sources (document stores, SQL Server, Snowflake, Oracle, Neo4j, PostgreSQL and others). Each DataTable gets an ontology generated automatically.
- **Advanced editing:** advanced users can adjust a DataTable's ontology (rename fields, add derived fields and similar) within standards and rules the system enforces. The ontology can be viewed and edited as YAML or JSON. Basic users never need to see it.
- **User edits survive:** when the source schema changes and the ontology regenerates, users' edits are kept, and conflicts are flagged rather than silently overwritten.
- **DataMap:** when several DataTables must be combined as input to another widget, a DataMap widget defines how they relate, and its result goes to the target widget.
  Example: an Employee DataTable and a DocumentStore pointing to a local folder of profile pictures. A DataMap links image file names to employee records and feeds the Presentation widget, whose agent can then match each employee to their photo when building resumes.
- **Background processing:** the ontology is generated in the background as the user designs the workflow, so it stays current without the user managing it, and is regenerated only when its source changes (goal 3).
- **Sensitivity:** the ontology carries the sensitivity tags from goal 1, so DataMaps and widgets enforce them automatically.

### 6. Models and agents

Any step in a workflow can be run by the right model for the job.

- Locally hosted models through Ollama.
- Popular cloud models.
- Claude as an agent, including several agents working in parallel or coordinated by a lead agent.
- Different models for different steps in the same workflow, mixing local and cloud models freely.

### 7. Cost

- **Running cost:** the published product is cheap to run.
- **Development cost:** the code is structured so AI-assisted development stays cheap: clear module boundaries, small focused files, and up-to-date architecture notes that let a model work from little context.

## What I want back

1. **Overall assessment:** a few paragraphs on where the codebase stands and its biggest risks.
2. **What to keep:** parts of the current design that are sound and should stay.
3. **Findings:** for each one give the area, what exists now, what you'd do instead, why, impact (H/M/L), cost to change (H/M/L), and risk. Rank them by impact against cost. Point to the specific files or classes involved, and say where you're inferring rather than having verified in the code.
4. **Trade-offs:** where my goals pull against each other, and how you'd resolve each one.
5. **Decisions for me:** questions only I can answer, each with your recommendation.
6. **Roadmap:** phased, from quick wins to structural changes to longer-term work.
