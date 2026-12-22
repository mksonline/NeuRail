# NeuRail.Web.Client

**Purpose.** The Blazor WebAssembly UI: the shell, the list and settings pages, the project editor (canvas, widget panel, cards, property editors, Step Inspector, Live Terminal), and the typed API client. Map: `docs/ARCHITECTURE.md` §8; detail: `docs/architecture/client.md`; UI rules: `docs/CONVENTIONS.md` § UI.

**Entry points.**
- `Program.cs` and `ClientServiceCollectionExtensions.AddNeuRailClient`; `Routes.razor`; `Layout/`.
- `Api/` (`INeuRailApi`, `IEditorApi`, `NeuRailApi`, the `*Dto` types).
- `Editor/` (`EditorModel`, `EditorSession`, `WorkflowCanvas` with `wwwroot/js/canvas.js`, `WidgetPanel`, `WidgetSearch`, `NodeCard`, `RunMonitor`, `LiveCheck`); `Ontologies/` (`OntologyGraphView` with the same `canvas.js`, `OntologyPicture`, `OntologyGraph`, `OntologyPanel`, `OntologyMapEdits`, `OntologyEditorModel`, `OntologySuggestions`, `QuestionPreview`); `Pages/` (`ApiPageBase`, `PagedListPageBase`).

**Invariants.**
- Renders widgets from descriptors only: no widget-specific UI.
- References Core and Blazor only: never Web, Engine, Widgets or Infrastructure (`DependencyRulesTests`).
- JavaScript only in the canvas and shortcuts modules; no inline script (CSP).
- Never holds a secret: keys stay on the server.
- Every interactive element is labelled and reachable by keyboard; text keeps WCAG contrast in both themes.

**Tests to run.** `dotnet test tests/NeuRail.Web.Client.Tests` (bUnit over a fake API; folders mirror the namespaces).
