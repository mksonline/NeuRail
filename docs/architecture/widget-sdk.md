# Architecture: Widget SDK

> The detail of `docs/ARCHITECTURE.md` §4, kept current like the map. A bare §n here is a section of the map. Rationale: `docs/decisions/DEC-nnn.md`.

Built in Iteration 1 · M1; names recorded in DEC-007. Namespaces under `NeuRail.Core`: `Widgets` (base class, attributes, ports, context, `CredentialRef`, `FileRef`, `Editors`, `WidgetPropertyBinder`, `WidgetValidator`), `Descriptors`, `Catalog`, `Data`, `Services`, `Model`, `Runs`, `Serialization`, `Validation`, `References` (the shared parser of the reserved signs `$var:`, `$api:` and `$store:` and their name rule, M3.5 and M3.6, DEC-042, DEC-043), `Variables` (the type inference, M3.4, DEC-041), `Roles` (the starter roles and the system-prompt assembly, M6, DEC-049) and `Expressions` (the parser and sandboxed evaluator of Expression fields, M6, DEC-046). M6 also adds `AssistantRef` to `Widgets` and `IAssistantProvider` and `IWidgetHttp` to `Services` (DEC-058). M36 adds the project's agents (DEC-172): `Model/AgentDefinition` (a row of `ProjectConfiguration.Agents`, with its limits, `Problem`, `SameWorkAs` and `FreeName`), `Widgets/AgentRef` (editor `agent`, data type `agent`), `Services/IProjectAgents` (the engine serves it from `RunOptions.Agents`), `Serialization/MigrationContext` (the agents and the assistants' saved setups a migration may read, and `Adopt` to name or make an agent), and `Descriptors/NamedAgent` with `WidgetDescriptor.NamedAgents` and `NamedTools(properties, agents)`, which the host's checks read.
```csharp
public abstract class WidgetBase
{
    // Sealed lifecycle (DEC-044, DEC-056): required-input and property checks, logging scope, timing,
    // cancellation, error wrapping and disposal happen here once, for every widget.
    public Task RunAsync(IWidgetContext context, CancellationToken cancellationToken);
    protected abstract Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken);
    public virtual IEnumerable<ValidationIssue> Validate();   // checks beyond what attributes express
}

public interface IWidgetContext
{
    T? Get<T>(Input<T> port);                          // first linked value, or default
    IReadOnlyList<T> GetAll<T>(Input<T> port);         // every linked value (Multiple = true), as the input's Combine says
    IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port); // named links' values, joined per name
    void Set<T>(Output<T> port, T value);
    void Publish<T>(T value, string? title = null);    // a result shown in the run's output panel
    void SetVariable(string name, string value);       // a runtime variable for later widgets (default: not supported)
    bool IsLinked(Port port);                          // whether an output of this widget is linked (default: true)
    IServiceProvider Services { get; }                 // IChatClientProvider, IAssistantProvider, IWidgetHttp, IFileStore, parsers…
    ILogger Logger { get; }
    RunInfo Run { get; }                               // run id, workspace id, widget id
    IArtifactStore Artifacts { get; }                  // kept artifacts by key (DEC-092; default: ArtifactStore.None)
    void ReportIssue(ValidationIssue issue);           // the widget's own advice for the Issues tab (default: ignored)
    Sensitivity? Sensitivity { get; }                  // the step's label so far: its stores' and upstream steps' (default: null, DEC-099)
    ValueTask<ApprovalAnswer> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken); // a yes for one call (default: NobodyToAsk, DEC-141)
    void ReportToolCall(ToolCallEntry call);           // a model's call and its result, for the terminal (default: ignored)
    IFrameHelpers? Helpers { get; }                    // the widgets in its frame, to call one at a time (ICallingFrameWidget, DEC-145; default: null)
    CallBudget? Budget { get; }                        // the budget shared with the widget that called this one (default: null)
}
```
- **Declared with attributes:** `[Widget]` on the class (type id, name, category, icon, description, version); `[Input]` and `[Output]` on `Input<T>` and `Output<T>` properties; `[Property]` on settable properties. The editor is inferred from the property type (string → text, number → number, bool → toggle, enum → select, `CredentialRef` → credential picker, `FileRef` → file picker, `Dictionary<string, string>` → key/value table); `Editor =` only overrides it.
- **Descriptors:** built once per widget type by reflection and cached: ports, properties, defaults, groups. The browser receives descriptors as JSON and never loads widget assemblies, so a back-end-only widget shows up in the UI with no front-end code (P3, P4).
- **Plain objects:** widgets have parameterless constructors and get services from the context, so the serializer can create and populate them and tests can simply `new` them (DEC-007).
- **Catalog:** `services.AddNeuRailWidgets(assembly)` scans an assembly; duplicate type ids fail at startup. Plugin folders and packages come later (ROADMAP).
- **Search metadata (DEC-121):** `[Widget(Keywords = "excel, xlsx", Audience = WidgetAudience.Expert)]`; the descriptor carries `Keywords`, `Audience` and `CategoryOrder` (`WidgetCategories.OrderOf`: Gather, Think, Shape, Steer, then unlisted categories by name).
- **Flow contracts (DEC-074):** `[Output(Branch = true)]` marks a branch output, carried on only when the widget sets it (If / Else). `[Widget(VariablesProperty = …)]` names the property listing the run variables a widget sets (Set Variable, Variables), so Check and the reference checks find them through `WidgetDescriptor.VariableNames` without knowing the widget. A widget with no inputs and such a property is a **starter**: it runs first and reads the run's inputs from `IRunInputs` (in `Services`), which a run gets from `RunOptions.Inputs`. With `VariableOutputs = true` each variable is an output too (DEC-169): `WidgetDescriptor.OutputsOf(properties)` gives a node's outputs to the editor, Check, import and the engine, `OutputIdOf(name)` the id, and the widget sets one with `SetVariableOutput`. `RunInputs(properties)` gives what a run asks for, `VariableRows` the rows. `IFrameWidget` (For Each) owns a frame: it hands out the items, names its item output and result input (`WidgetDescriptor.Frame` tells the editor), and collects one `FrameItemResult` per item.
- **Results (DEC-168):** a widget needs no code to show its result. `ShownResults.Of(descriptor, node.Properties, node.Result, isLinked, insideFrame)` says which outputs a node shows and under which name; the engine and the card's switch both read it. `[Widget(PublishesResult = true)]` marks a widget that publishes one itself. `IPlaceholderWidget` names the `{placeholders}` of a widget's text and gives its preview.
- **Data types:** a port's CLR type maps to a data type id (`string` → `text`, `IReadOnlyList<Document>` → `documents`). An `IDataConverter` makes two types linkable, at most one per pair. The built-in `BuiltInDataTypes.DocumentsToText` joins the documents' contents with a blank line and is part of `DataTypeRegistry.Default`. The compatibility table goes to the browser with the descriptors, so the canvas refuses bad links instantly.
- **Errors:** `WidgetException(message, recommendation)` for expected failures. `WidgetBase` wraps anything else in a generic error for the user; the details go to the server log only.
- **Cleanup:** a widget that holds something to release implements `IAsyncDisposable` or `IDisposable`; `RunAsync` disposes it after every run, failed or cancelled ones too, and logs a failing dispose instead of hiding the run's outcome.
- **Widget classes are checked once** (attribute, type id, ports, property types, unique ids, a public parameterless constructor) and the result is cached; a broken widget fails at startup with a message naming the class and the rule.
- **Property values** move between node JSON and widgets through `WidgetPropertyBinder` (FCH3002, which suggests a close property name; FCH3003); `WidgetValidator` checks required values and ranges (FCH3004, FCH3003) plus each widget's `Validate()`. `Suggestions.Closest` finds "Did you mean …?" candidates.
- **Service contracts used by widgets** (in Core): `IChatClientProvider` (credential → `IChatClient`; the provider owns the clients), `IFileStore`, and `IDocumentParser` with `DocumentParserRegistry`, which finds a parser by file extension. Core's built-in `PlainTextDocumentParser` reads `.md` and `.txt` (DEC-021); Infrastructure adds PDF (PdfPig: text per page, a note for a scanned page), DOCX, PPTX (slides with shapes, their geometry and speaker notes) and XLSX (sheets as Markdown tables) through DocumentFormat.OpenXml, and CSV/TSV, each within `ParserLimits` (characters, zip entries and unzipped size). Also `IToolRunner` (a named tool with named inputs → its outputs, DEC-033), `IToolCatalog` (a confirmed tool's description, inputs, "only reads" and "may use the network", for a model, DEC-139) and `IDocumentStores` (list, read and add files of a `$store:` by name, scoped to the run's workspace), and `[Requires]` with `WidgetDescriptor.Requirements` (DEC-051).
