# NeuRail.Core

**Purpose.** The SDK shared by the browser and the server: the workflow model, the widget contracts and base class, descriptors, data types and converters, the serializers, validation, references, ontologies, run event records and the service contracts widgets use. Map: `docs/ARCHITECTURE.md` §2–§5; widget authors: `docs/WIDGET_GUIDE.md`.

**Entry points.**
- `Widgets/WidgetBase.cs` (the sealed run lifecycle), `Widgets/IWidgetContext.cs`, the attributes in `Widgets/`.
- `Descriptors/` (what the UI renders from), `Catalog/` (`AddNeuRailWidgets`).
- `Serialization/ProjectSerializer.cs` and `WorkflowSerializer.cs` (the file format, `docs/WORKFLOW_FORMAT.md`).
- `Validation/` (issue codes, `ValidationIssue` with its target, and the rules the browser and the server share: `PropertyRules`, `WidgetRules`, `ReferenceRules`, `LinkRules`, `WorkflowLoops`, DEC-146, DEC-148), `Runs/` (the run events: the contract with the browser), `Security/SecretText.cs`.

**Invariants.**
- WebAssembly-safe: no ASP.NET Core, EF Core, UI library or provider SDK (`DependencyRulesTests`).
- Public types are a contract: a change needs a reason in the iteration doc and a decision (`CLAUDE.md` golden rule 1). Additions are optional in the file, so `formatVersion` stays 1.
- Everything a user configures round-trips through the serializer, with a test.
- Readers never throw on bad input: they return issues with codes.

**Tests to run.** `dotnet test tests/NeuRail.Core.Tests` (folders mirror the namespaces; `Architecture/` holds the dependency rules).
