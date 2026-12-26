# Widget guide

> How to build a NeuRail widget. The samples are copied from the built-in widgets (`src/NeuRail.Widgets`) and their tests; every change to them updates the samples here.

## 1. What a widget is
A widget is one .NET class that:
- appears in the widget panel under a **category**;
- has typed **input** and **output ports** that users link on the canvas;
- has **properties** that users set on the node card;
- does its work in `ExecuteCoreAsync`.

Everything else (panel entry, node card, property editors, link checks, serialization, validation, error handling) comes from the base class and the generated descriptor. No front-end code is needed.

## 2. Smallest example
The built-in Set Variable (`src/NeuRail.Widgets/Logic/SetVariableWidget.cs`), without its check of the name:
```csharp
/// <summary>
/// Sets a runtime variable for the rest of the run (R1.38): widgets after it read the value as <c>$var:Name</c>. The value
/// is an expression (R1.49), such as <c>round($var:Minutes * 60)</c> or <c>steps.Summary.response</c>; the linked text
/// passes through unchanged, so the widget can sit inside a chain.
/// </summary>
[Widget(TypeId, "Set Variable", WidgetCategories.Steer, Icon = "DataObject", Keywords = "assign, expression, var, value", VariablesProperty = nameof(Name),
    Description = "Sets a runtime variable to the value of an expression for the widgets after it.")]
public sealed class SetVariableWidget : WidgetBase
{
    /// <summary>The widget's type id, for the server's checks that know which variables a workflow sets.</summary>
    public const string TypeId = "flowchemy.set-variable";

    /// <summary>Text that passes through unchanged, to place the widget in a chain.</summary>
    [Input("Input", Required = false)]
    public Input<string> Input { get; } = new();

    /// <summary>The input, unchanged, or the value when nothing is linked.</summary>
    [Output("Output")]
    public Output<string> Output { get; } = new();

    /// <summary>The variable's name, without <c>$var:</c>.</summary>
    [Property("Variable", Required = true, Placeholder = "e.g. Answer", Description = "The name widgets after this one read as $var:Name.")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The value, as an expression; the engine evaluates it before the widget runs.</summary>
    [Property("Value", Editor = Editors.Expression, Required = true, Placeholder = "e.g. steps.Summary.response")]
    public string Value { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.SetVariable(Name.Trim(), Value);
        context.Set(Output, context.Get(Input) ?? Value);
        return Task.CompletedTask;
    }
}
```
One of its tests (`tests/NeuRail.Widgets.Tests/Logic/SetVariableWidgetTests.cs`):
```csharp
public sealed class SetVariableWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NothingLinked_SetsTheVariableAndPassesTheValueOn()
    {
        var harness = new WidgetTestHarness<SetVariableWidget>(w =>
        {
            w.Name = " Answer ";
            w.Value = "42";
        });

        await harness.RunAsync(Token);

        Assert.Equal("42", harness.Context.Variables["Answer"]);
        Assert.Equal("42", harness.Output(w => w.Output));
    }
}
```
`WidgetTestHarness` gives chat widgets the Echo client, and file widgets an in-memory store (`harness.Files`) and the plain-text parser. Engine and host tests can use the TestKit's fake widgets in `NeuRail.TestKit.SampleWidgets` (`test.failing`, `test.refusing`, `test.waiting`).

## 3. Ports
- `[Input("Label")] public Input<T> Name { get; } = new();` with options `Required` (default true), `Multiple` (default false), `Description`.
- `[Output("Label")] public Output<T> Name { get; } = new();`. `Branch = true` makes it a branch output (DEC-074): the run goes on from it only when the widget sets it, and widgets fed only by branches that weren't set are skipped as not taken. If / Else: `[Output("Yes", Branch = true, Description = "Taken when the condition is true.")]`.
- A widget that sets run variables names the property that lists them, `[Widget(..., VariablesProperty = nameof(Name))]` (Set Variable; Variables uses `nameof(Rows)`), so Check counts them as known variables. With `VariableOutputs = true` each is an output of the card too, named after it (DEC-169): set it with `context.SetVariableOutput(name, value)`, and read a node's outputs with `WidgetDescriptor.OutputsOf(properties)`, never `Outputs` alone. Never compare type ids for this.
- A widget that repeats widgets per item implements `IFrameWidget` (For Each): the editor draws a frame for it and the engine runs the frame's widgets once per item (`ARCHITECTURE.md` §6). A frame that runs rounds until something is good enough implements `IRepeatFrameWidget` (Repeat Until, DEC-094): the engine runs one round at a time, gives the owner each round's result in `AfterRoundAsync` and stops when the owner's `RoundDecision` says so or `MaxRounds` is reached; `round` (1-based) can be read in expressions and `{{round}}` in text. An owner that decides itself which widget works next implements `ICallingFrameWidget` (Lead Agent, DEC-145): it names its two ports and calls `context.Helpers.AskAsync(id, task, budget, cancellationToken)` while its step runs. A widget that can be called implements `IFrameHelperWidget`: its required input takes the task, its first output gives the answer, and it counts what its model does in `context.Budget`.
- A widget whose several inputs must keep the order the user linked them in calls `context.LinkOrder(ports)` (DEC-094); a host that doesn't know returns an empty list, so fall back to the declared order.
- The port id is the property name in camelCase (`Prompt` → `prompt`). Ids are part of the file format, so renaming a port is a breaking change (§7).
- Built-in data types: `text` (`string`) and `documents` (`IReadOnlyList<Document>`). Linking different types needs a registered converter; documents → text exists and joins the contents with a blank line, so a widget with a text input never sees documents. New types and converters are registered, never hard-coded (`ARCHITECTURE.md` §9). Two types carry names and no content: `agent` (an Agent card's agent, DEC-172) and `hub` (`HubValue`: what a Hub links, DEC-173). Neither has a converter to text. A widget that takes a `hub` input derives from `OutputWidgetBase` (§12).
- Read inputs with `context.Get(port)` (one value) or `context.GetAll(port)` (`Multiple = true`); write outputs with `context.Set(port, value)`; show a result to the user with `context.Publish(value, title)`.
- **A widget needs no code to show its result** (R9.4, DEC-168): the engine publishes its main output, the first one declared, when nothing is linked to it, and people turn that on or off and name it under Output on the card. Call `Publish` only for something that isn't an output as it stands, and then say so with `[Widget(..., PublishesResult = true)]`, so the card's switch reads true. An output that costs work is made only when `context.IsLinked(port)`, which also holds when someone asked to see it.
- An input with several links gets their values as its **Combine** setting says (list, concatenate, merge by name, zip), so `GetAll` may return fewer values than there are links. Links to a named input ("+ input") also arrive through `context.GetNamed(port)`, as name and value pairs; Brief fills `{name}` placeholders from them: `foreach (var (name, value) in context.GetNamed(Input)) { values[name] = value; }`. In the harness: `.WithInput(w => w.Input, "who", "Ada")`.

## 4. Properties
- `[Property("Label")]` on a public get/set property. Its initial value is the default.
- Options: `Required`, `Description`, `Placeholder`, `TargetHostProperty` (with `SendsToServer`: the property that holds the URL the value goes to, so a bound API key is filled in only for that host), `Group = PropertyGroup.Advanced` (shown under "Additional parameters" in Expert view and as an Auto chip in Designer view), `Min`/`Max` for numbers, `MaxLength` and `Extensions` for text (§6), `Editor` to override the inferred editor, and `SendsToServer` for a text property whose value the widget sends to a server (only such a property may hold `$api:` references, and only its picker offers API keys).
- Editor by type: `string` → text · numbers → number · `bool` → toggle · `enum` → select · `CredentialRef` → credential picker · `AssistantRef` → assistant picker · `AgentRef` → agent picker (the project's agents, DEC-172) · `ToolRef` → tool picker · `FileRef` → file picker · `QueryText` → multi-line query field (a database query: its `{{item}}` and `$var:` fills arrive as parameters in `Parameters`, never in `Text`, and Check runs QueryGuard on it) · `Dictionary<string, string>` → key/value table · `IReadOnlyList<VariableRow>` → rows of variables. Override with, for example, `Editor = Editors.MultilineText`. On a `string` property, `Editors.Expression` makes an Expression field for math and conditions (DEC-046) and `Editors.Store` a document store field holding `$store:Name`, with the path in a property of its own (`Editors.Path`). A widget that reads a table marks the field that names it with `Editors.Table`, and a workbook's sheet with `Editors.Sheet`: both are text boxes, and a `table-source` output then gives the card its Ontology button (DEC-132).
- **Requirements** (R1.54, DEC-051): a widget that needs something outside .NET says so on its class, for example `[Requires("ocr", Optional = true, Purpose = "Reads the text of scanned PDF pages.", Alternative = "Use PDF files with a text layer; scanned pages load with a note that they need OCR.")]` on Data Source. A required component that the server lacks fails the step with FCH5008 before it runs; the Environment page lists the widget under the component. Known ids: `python`, `pwsh`, `ocr`, `libreoffice`, `network-isolation`.
- **No secrets in properties.** Use a `CredentialRef`; the server resolves the secret at run time.
- The property id is the property name in camelCase; it's the key in the workflow JSON.

## 5. Doing the work
The built-in HTTP Request (`src/NeuRail.Widgets/Tools/HttpRequestWidget.cs`), abridged; XML docs are omitted here for brevity, real widgets need them.
```csharp
[Widget("flowchemy.http-request", "HTTP Request", "Tools", Icon = "Http",
    Description = "Calls a web address, optionally with an API key, and returns the response as text.")]
public sealed class HttpRequestWidget : WidgetBase
{
    [Input("Body", Required = false)]
    public Input<string> BodyInput { get; } = new();

    [Output("Response")]
    public Output<string> Response { get; } = new();

    [Property("URL", Required = true, Placeholder = "e.g. https://api.openai.com/v1/models")]
    public string Url { get; set; } = string.Empty;

    [Property("Method")]
    public HttpMethodChoice Method { get; set; } = HttpMethodChoice.Get;

    // $api: keys may go here, and only to the host of Url that the key is bound to (R1.51).
    [Property("Authorization", SendsToServer = true, TargetHostProperty = nameof(Url), Placeholder = "e.g. Bearer $api:OpenAIKey")]
    public string? Authorization { get; set; }

    [Property("Headers", Group = PropertyGroup.Advanced)]
    public Dictionary<string, string> Headers { get; set; } = [];

    [Property("Body", Editor = Editors.MultilineText, Group = PropertyGroup.Advanced)]
    public string? Body { get; set; }

    // Any method but GET writes, so it is sent on every run.
    public override bool ActsOutsideRun => Method != HttpMethodChoice.Get;

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw new WidgetException("The URL isn't a web address.", "Write an address that starts with https://.");
        }

        var headers = new Dictionary<string, string>(Headers, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(Authorization))
        {
            headers["Authorization"] = Authorization.Trim();
        }

        var request = new WidgetHttpRequest
        {
            Method = Method.ToString().ToUpperInvariant(),
            Url = url,
            Headers = headers,
            Body = Method is HttpMethodChoice.Get or HttpMethodChoice.Delete ? null : context.Get(BodyInput) ?? Body,
        };
        var response = await context.Services.GetRequiredService<IWidgetHttp>().SendAsync(request, cancellationToken);
        if (!response.IsSuccess)
        {
            throw new WidgetException(
                $"{url.Host} answered {response.StatusCode}.",
                response.StatusCode is 401 or 403 ? "Check the key in Authorization and what it may do." : "Check the URL, the method and the body.");
        }

        context.Set(Response, response.Body);
    }
}
```
- The engine has already filled `$var:` and `$api:` references into the properties and evaluated Expression properties before `ExecuteCoreAsync` runs; the widget sees plain values.
- `context.IsLinked(output)` says whether an output is linked to another widget. Skip work that only an unlinked output needs, as Data Source skips reading files when only Knowledge is linked; contexts that can't tell answer `true`.
- Services come from `context.Services`: `IChatClientProvider`, `IAssistantProvider`, `IProjectAgents` (the project's agents by name, DEC-172), `IWidgetHttp` (HTTP through the outbound guard), `IFileStore`, `DocumentParserRegistry`, `IDocumentStores` (a store's files by `$store:` name, within its rules), `IToolRunner` (a confirmed tool, DEC-033) and `IToolCatalog` (what that tool is for, DEC-139). Don't create `HttpClient`s or touch the file system: the build fails if you do (see below). `context.SetVariable(name, value)` sets a runtime variable for the widgets after this one. The chat client provider owns its clients, so don't dispose them. Chat and embedding clients from `context.Services` count the tokens each call reports, so the Step Inspector shows them (DEC-091) with no code in the widget; a client made any other way isn't counted.
- **Any chat model may be behind a connection.** A temperature may not be sent (Claude takes none; Check says so), and on Claude a small `MaxOutputTokens` gets room for its thinking, so a reply can be longer than you asked. Never cut your own reply to fit and never count on the limit. A Claude answer that was cut off or declined throws a `WidgetException`: let it through.
- **Tools for a model (R7.3, DEC-139; built-in widgets only, the classes are internal):** use `CallingConversation` in `Shared/ModelCalls`, never the library's own loop. Offer each tool with `CallableTool.FindAsync`, from a name in the widget's settings. After `AskAsync`, give `Answer` one result per call: `ModelCall.RunAsync` runs a call that fits and returns the error of one that doesn't. For a last answer without calls, ask with `mayCall: false`.
- **A model through an agent (R10.8, DEC-172):** a widget that calls a chat model derives from `ModelWidgetBase` and holds one property, `Agent` (an `AgentRef`): the project's agent says which assistant and model, the role, the instructions, the creativity, the reply length and the tools. `ResolveAsync` gives the chat client, its options and the system prompt; `FindAgent` gives the agent itself. Don't add a connection, model, role or prompt property of your own: two places for the same setting is what agents removed. The host checks that the agent exists and has an assistant (FCH5016), that the project allows the assistant, the tools' confirmation and the Confidential guard, all through `WidgetDescriptor.NamedAgents`; write no check of your own.
- **A list of tools (R7.6, DEC-140):** a property of type `IReadOnlyList<ToolRef>` gets the `tools` editor and is saved as an array of names, at most `ToolRef.MaxPerWidget` (20). The project's confirmation, the Confidential guard and a tool's usage read it through `WidgetDescriptor.NamedTools`, which also gives the tools of the agents a widget names; write no check of your own. A widget whose agent has tools, or that has such a list, is never cached and gets the longer time limit of a loop (DEC-142).
- **A loop over tools (built-in widgets only):** `CallLoop` in `Shared/ModelCalls` with a `CallBudget` asks, approves, runs, reports and counts. Don't write a second one.
- **Ask before you change something (R7.7, DEC-141):** `await context.RequestApprovalAsync(new ApprovalRequest(…), cancellationToken)` and go on only with `ApprovalAnswer.Allowed`. Use the inputs you showed, not a new copy from the model. Nobody to ask is a no. A run started in the editor or the Chat tab has somebody when a widget in it lists tools (`tools` editor) or it stops at breakpoints, whether its page is still open or not (the question waits for its starter, DEC-154, DEC-156); a widget without such a list is told no in any other run. Every call a model makes is told to the terminal with `context.ReportToolCall`; the engine redacts, cuts and masks it. Tests answer with `TestWidgetContext.OnApproval` and read `Asked` and `ToolCalls`; `ObedientChatClient` plays a model that obeys any document.
- Only listed services resolve (DEC-106): `context.Services` gives the widget services the host lists (`src/NeuRail.Web/Hosting/WidgetServices.cs`) and `IRunInputs`; any other type is `null`. A widget that needs a new service gets a contract in Core, an implementation in Infrastructure and one line in that list. `context.Logger` redacts secrets and adds the run and widget ids; log ids and counts, never values.
- Pass `cancellationToken` to every async call.
- Expected failures throw `WidgetException` with a message and a recommendation, as Data Source does: `throw new WidgetException($"The file \"{File.Name}\" isn't in this project anymore.", "Upload it again, then pick it in the Data Source.");` A failure may carry an issue code (DEC-118), so the card, the terminal and the docs name the same problem: `throw new WidgetException(message, recommendation) { Code = IssueCodes.FileLinkBroken };`. Use a code from `IssueCodes` or your package's own prefix; without one the run reports FCH6012, a plain widget failure. A failure about one field names it (R7.12, DEC-157), so a click on it opens that field, as Repeat Until does: `throw new WidgetException($"\"Best by\" gave no number on round {round}.", "Write an expression that gives a number, such as len(result).") { Property = "bestBy" };`. The id must be one of the widget's own properties; anything else opens the widget. Keep a code fixed and short: up to 32 letters, digits, dots, dashes and underscores; a code built from data reads as FCH6012 too.
- Unexpected exceptions are caught by `WidgetBase`. The user sees "Hub failed unexpectedly (reference: …)"; the details stay in the server log.
- The engine owns the rest of a run (DEC-044): caching a step by its inputs, properties and store reads (DEC-092), the output-size quota, redacting secrets in previews, and the recommendations in the Step Inspector. A widget doesn't cache or redact by itself, and should give the same output for the same inputs and properties, or users turn off "Reuse cached steps" to see a new answer.
- A property with the agent editor holds a name, never a reference: the engine doesn't fill `$var:` or `{{item}}` there (DEC-173). Conversation overrides `ActsOutsideRun` too: what it gives comes from the Chat tab, which no step key holds.
- A step that acts on something outside the run (sends a write, runs a tool) overrides `WidgetBase.ActsOutsideRun` (DEC-136), so it runs every time and is never answered from the step cache. Answer from the settings: HTTP Request says `Method != HttpMethodChoice.Get`.
- A widget that holds something to release implements `IAsyncDisposable` or `IDisposable`; `WidgetBase.RunAsync` disposes it after every run, also after a failure or cancellation.

### Keeping artifacts and reporting issues (DEC-092)
Work that is slow or costs tokens can be kept and reused across runs through `context.Artifacts` (`IArtifactStore`). Build an `ArtifactKey` from an operation name, a version, the parameters and the hashes of the input content, look it up, and keep what you made under it. The Chart (`src/NeuRail.Widgets/Outputs/ChartWidget.cs`) keeps its SVG:
```csharp
        var key = ArtifactKey.Create("chart-svg", DrawingVersion, inputs: [CanonicalJson.Hash(ArtifactJson.Chart(spec))]);
        var svg = await context.Artifacts.TryGetTextAsync(key, cancellationToken);
        if (svg is null)
        {
            svg = ChartSvg.Draw(spec);
            var drawing = ArtifactDraft.Text(ArtifactFolder.Renders, ArtifactNames.Subject(spec.Title, "chart"), "preview", svg, "image/svg+xml");
            await context.Artifacts.PutAsync(drawing with { Key = key, Sensitivity = ArtifactJson.Highest(table) }, cancellationToken);
        }
```
- Pick the folder by what the artifact is: `Sources` (what was read, such as a parsed file), `Inferences` (a model's answer, never evicted by the quota), `Renders` (a drawing or preview) or `Packages`. Subjects and kinds are lowercase slugs; `ArtifactNames.Subject` makes one from any text.
- Raise the version when the same inputs would now give a different artifact. Put everything the result depends on in the key, never a secret. The engine adds the widget's type, version and filled properties, so a changed property never reuses.
- `PutAsync` returns `null` when the artifact isn't kept (too large, the run's budget is spent, text that looks like a secret, or a context without a project, such as a test); carry on with what you made. A bad subject or kind throws.
- A widget that reads through `IDocumentStores` needs no key for the step itself: the engine records its reads and reuses the step while they are unchanged (`read:<store>/<path>` in *Why did this run?*). A step that adds files or reads a database runs every time.

`context.Sensitivity` is the step's label so far (DEC-099): the highest of the stores it read and the steps linked into it, or null when unknown. The engine raises every artifact the step keeps to it, so a widget reads it only to decide something before it acts, such as refusing a hosted voice or assistant for Confidential text (read it after the reads it should cover, or add the store's own label with `IDocumentStores.SensitivityAsync`).

`context.ReportIssue(issue)` adds the widget's own advice to the Issues tab. The engine names it after the widget, masks secrets, keeps at most 20 per step and replays them with a cached step; it replaces the engine's advice with the same code. The Extract widget (`src/NeuRail.Widgets/Data/ExtractWidget.cs`) counts empty values per field:
```csharp
        var total = empty.Sum(field => field.Count);
        context.ReportIssue(ValidationIssue.Warning(
            IssueCodes.EmptyCitedValues,
            $"{total} of {fields.Count * table.Rows.Count} values in \"{table.Name}\" came back empty, because the documents didn't state them ({string.Join(", ", empty.Select(field => $"{field.Name}: {field.Count}"))}).",
            "Empty values are never guessed. Check that the fields' descriptions match the documents' words, or fill the gaps by hand."));
```

#### Guesses the user can correct (DEC-093)
A widget that infers a value (a model's answer, a rule's pick) can let the user confirm or correct it in the Decisions tab. Give it a corrections property, `IReadOnlyList<Override>`; the descriptor gives it the `overrides` editor, the card hides it, and the engine leaves it out of the widget's definition so corrections keep its frozen answers. The Extract widget declares:
```csharp
    [Property("Corrections", Group = PropertyGroup.Advanced, Description = "Your corrections of the values Extract found, made in the Decisions tab. Each applies on the next run while its document is unchanged.")]
    public IReadOnlyList<Override> Overrides { get; set; } = [];
```
For each guess, build an `Inference` with a stable `Subject` and `Kind`, an `Anchor` (a hash of the input it was read from) and, where you have them, a `Confidence`, `Alternatives` and `Evidence`. `Overrides.Resolve(inference, Overrides)` gives the inference with its status and the correction that applies, if any; a correction whose `BasedOn` no longer matches the anchor is stale and not applied. Keep the inferences with `Inferences.Draft(subject, inferences)` so the Decisions tab can show them, raise `Overrides.Trace(...)` for the terminal, report stale corrections as FCH6006 and stop with FCH6007 on a rejected guess. Extract applies each one:
```csharp
                var resolution = Corrections.Resolve(ExtractDecisions.Infer(name, lines, fields[i], values[i], found[r].Lines[i], perEntity ? r : null, modelId), Overrides);
                inferences.Add(resolution.Inference);
```

### Draft and final runs (DEC-089, DEC-094)
`context.Run.Mode` is `Final`, `Draft` or `PlanPreview`. A widget that does something cheaper in a draft says what, in words, with `[Widget(..., DraftProfile = "...")]`; the editor then offers the mode menu and starts in Draft, and the engine keys the widget's step by mode, so a draft never reuses a final's cache. Repeat Until runs one round in a draft; Document writes Markdown only. In a plan preview, publish what you would make and save nothing. Saves through `StoreFileSaver` add `.draft` to the name outside a final run, so a draft never reaches a store under a final name. `context.Run.Sample` holds the share and strategy for widgets that sample (`Sampling.Pick`); `QualityProfile<T>` picks a draft or final setting.

### What a widget may not do
A widget runs inside the server, with the server's rights, and .NET has no in-process sandbox. So the SDK rules are checked when the widget is built (R1.57, DEC-052): the analyzer in `src/NeuRail.Analyzers` turns each of these into a build error.

| Rule | Blocks | Use instead |
|---|---|---|
| NR1001 | the network: `HttpClient` and its handlers, `WebClient`, `WebRequest`, `Dns`, and `System.Net.Sockets`, `.WebSockets`, `.Mail`, `.NetworkInformation`, `.Quic` | `IWidgetHttp`, which applies the outbound rules (SSRF guard, private networks setting) |
| NR1002 | files: `File`, `FileInfo`, `Directory`, `DirectoryInfo`, `FileStream`, `DriveInfo`, `FileSystemWatcher`, `ZipFile`, `System.IO.MemoryMappedFiles`, and `StreamReader` or `StreamWriter` opened from a path | `IFileStore` for the project's files, `IDocumentStores` for a store, `DocumentParserRegistry` to read them |
| NR1003 | processes: `Process`, `ProcessStartInfo` | `IToolRunner`, which runs a tool from the Tools page after the user confirms it |
| NR1004 | emitting or loading code and native code: `System.Reflection.Emit`, `Assembly.Load*`, `System.Runtime.Loader`, `AppDomain`, `NativeLibrary`, `[DllImport]` and `[LibraryImport]` | the code the widget was built with |
| NR1005 | `Environment` (except `Environment.NewLine`): variables, folders, the command line | properties, `$var:` and `$api:` references |

- Any assembly that defines a `WidgetBase` subclass is checked whole, helper classes included, because they run with the widget's rights.
- The check works on what the code calls, not on names: Data Source's `File` property is fine; `File.ReadAllText` isn't. Streams over other streams and `Path` are fine; they don't touch the disk by themselves.
- The message says what to use instead, for example `error NR1002: 'File.ReadAllText' reads or writes files directly; a widget uses the project's files and document stores through IWidgetContext`.
- Built-in widgets get the analyzer through `NeuRail.Widgets.csproj`. A widget assembly of your own adds the same reference:
  ```xml
  <ProjectReference Include="..\NeuRail.Analyzers\NeuRail.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  ```
  A NuGet package of the analyzer for outside authors is on the ROADMAP.
- Don't suppress these errors. If a widget truly needs something the context doesn't offer, add a brokered service in Infrastructure behind a Core contract (golden rule 1), with the owner's OK.

## 6. Validation
Declare the usual rules (DEC-148). They travel in the descriptor, so the browser checks them while the user types, with no request, and the server checks them again in the same code:

| To say | Declare | Code |
|---|---|---|
| required, a number's range | `[Property(…, Required = true, Min = …, Max = …)]` | FCH3004, FCH3003 |
| the longest text, the file types a path may end in | `[Property(…, MaxLength = 200)]`, `[Property(…, Extensions = [".mp3", ".wav", ".m4a"])]` | FCH3003 |
| required while another property has a value (an enum or a switch) | `[RequiredWhen(nameof(Other), value)]` | FCH3004 |
| required unless one of the others is set | `[RequiredUnless(nameof(Other), …)]` | FCH3004 |
| two ways to set the widget up, never both | `[OneOf(nameof(One), nameof(Other), …)]` on the class | FCH3003 |

`Message` and `Recommendation` replace the sentence made from the labels. Data Table takes a database, or a file in a store (`src/NeuRail.Widgets/Data/DataTableWidget.cs`):
```csharp
[OneOf(nameof(Connection), nameof(Store), nameof(Path), nameof(Sheet),
    Message = "Choose a database or a file in a store, not both.", Recommendation = "Clear the database, or clear the store, the file and the sheet.")]
public sealed class DataTableWidget : WidgetBase
{
    [Property("Database")]
    [RequiredUnless(nameof(Store), nameof(Path), nameof(Sheet),
        Message = "Choose a database, or a CSV or Excel file in a store.", Recommendation = "Pick a database credential, or a store and a file.")]
    public CredentialRef Connection { get; set; }
```
and Extract asks for its entity only while it makes one row per entity (`src/NeuRail.Widgets/Data/ExtractWidget.cs`):
```csharp
    [Property("Entity", Placeholder = "e.g. invoice line", Description = "For one row per entity: what each row is.")]
    [RequiredWhen(nameof(RowPer), ExtractRows.Entity,
        Message = "Say what an entity is, for one row per entity.", Recommendation = "Type what each row is, such as invoice line.")]
    public string? Entity { get; set; }
```
`[OneOf]` and a range offer a one-click fix by themselves. Your own issue can too: `issue with { Fix = new IssueFix("Clear the title", string.Empty, "title") }` clears one property, or sets a number with a fourth argument. The engine fills in the widget, always the one that is checked. A fix's value can't be a text; it runs only on the user's click and is one step in Undo.

Override `Validate()` for what needs code. A widget sees only its own properties there; what depends on the links is the engine's to check. So a widget whose text has `{name}` placeholders implements `IPlaceholderWidget`, as Brief does (`src/NeuRail.Widgets/Prompts/BriefWidget.cs`): it names the placeholders and gives the text as it will read, and the engine warns of one that nothing fills (FCH3006) while Check returns the text for the card's **Preview the text**.
Issue paths are property ids; the engine places them under `widgets[i].properties.` (`docs/WORKFLOW_FORMAT.md` §4). For a "Did you mean …?" hint, use `Suggestions.Closest(value, candidates)`.

## 7. Versions and migrations
- Bump `[Widget(..., Version = 2)]` when ports or properties change incompatibly (rename, removal, type change). Adding an optional port or property isn't breaking.
- A widget that goes for good leaves a migration too: it may remove its node (`TakenOverBy` says which widget the note shows at) or give it another type and version. Set `AfterOthers` when it hands something to another widget, as `ShownResultMigration` does (DEC-168).
- Ship an `IWidgetMigration` that upgrades the node from the previous version (`FromVersion`), plus a test that imports a saved fixture of the old version (`tests/NeuRail.TestKit/Fixtures/Migrations`). A public, non-abstract migration with a parameterless constructor in a widget assembly is registered by `AddNeuRailWidgets`; the server applies it when it opens a stored workflow, on import and on a run or Check request (DEC-099). `Migrate` gets the whole workflow and may change it around the node, as `StoreOutputMigration` does for the file widgets (it adds a Save to Store and moves links); return a short message for the FCH3005 notice. A widget whose version is above 1 must have a migration from every earlier version (`BuiltInWidgetsTests` checks).
- Files a widget makes go to the workspace (DEC-099): keep them with `FileOutputs.KeepAsync` (or `TryKeepAsync` for an optional extra) in the Files folder, output a `FileLink`, and let Save to Store deliver them. Give the widget a `fileName` property, checked with `FileOutputs.Check`, never an output store.

## 8. Categories, icons and search
- Built-in categories (`WidgetCategories`, DEC-159, DEC-170): **Gather** (bring data and values in), **Think** (a model works), **Shape** (make something to look at, send or keep) and **Steer** (decide, repeat, act outside). Use the constants, `[Widget(TypeId, "Chart", WidgetCategories.Shape, …)]`. Any other string works too: a package's own category appears in the panel after these, by name.
- `Keywords = "excel, xlsx, csv"`: words people search for that the name doesn't hold, separated by commas. Only true ones: what the widget really reads, writes or does. The search matches every typed word against the name, the keywords, the category and the description, in that order of rank (DEC-122).
- `Audience = WidgetAudience.Expert` offers the widget in Expert view only, for a widget a simpler one replaces in Designer view. A workflow that holds it shows and runs it in either view.
- `Icon` is a Material icon name as used by MudBlazor (`TextFields`, `Description`, `Notes`, `SmartToy`, `Output`).

## 9. Front-end extensions (optional)
- New property editor: a Blazor component registered under an editor key; widgets use it with `Editor = "<key>"`.
- Custom node look: a node renderer registered for a widget type.
- New output viewer: an output renderer registered for a data type.

The UI registry names are finalized in Iteration 1 · M4.

## 10. Checklist
- [ ] `[Widget]` with a stable type id, name, category, icon, description and true keywords
- [ ] XML docs on the class, ports and properties
- [ ] No secrets in properties; services from the context, no NR10xx errors; cancellation passed through
- [ ] Shared logic moved to the base class or a helper when another widget has it (rule of two)
- [ ] Usual rules declared, `Validate()` only for what needs code (§6)
- [ ] Tests: descriptor, JSON round-trip, happy path, expected failures, cancellation
- [ ] Row added to the catalog below

## 11. Built-in widget catalog
| Type id | Name | Category | Inputs | Outputs | Since |
|---|---|---|---|---|---|
| `flowchemy.brief` | Brief | Think | `input`: text, multiple, optional | `prompt`: text (v2) | It 1, It 9 · M32 |
| `flowchemy.hub` | Hub | Think | `agent`: agent, optional; `brief`: text, optional; `tables`: table-source, multiple, optional; `data`: table, multiple, optional; `knowledge`: knowledge, multiple, optional; `blueprint`: ontology, optional; `context`: text, multiple, optional | `hub`: hub (what is linked, by name); `answer`: answer (the Brief answered by the agent); `table`: table (the linked tables, joined; no model) | It 10 · M37, M39 (takes over from `flowchemy.llm-chat` and `flowchemy.ask-agent`, which upgrade to it) |
| `flowchemy.agent` | Agent | Think | none | `agent`: agent (v2: the card names an agent of the project and runs nothing) | It 7 · M23, It 10 · M36 |
| `flowchemy.lead-agent` | Lead Agent | Think | `task`: text; `context`: text, multiple, optional; `fromHelpers`: text, multiple, optional (the helpers' answers) | `answer`: text; `toHelpers`: text (the task for a helper) | It 7 · M24 |
| `flowchemy.set-variable` | Set Variable | Steer | `input`: text, optional | `output`: text | It 1 |
| `flowchemy.http-request` | HTTP Request | Steer | `body`: text, optional | `response`: text | It 1 |
| `flowchemy.run-tool` | Run Tool | Steer | `inputs`: text, multiple, optional (named) | `result`: text | It 1 · M7 |
| `flowchemy.save-to-store` | Save to Store | Shape | `text`: text, optional; `files`: file, multiple, optional (DEC-099) | `savedPath`: text | It 1 · M7, It 3 · M13.4 |
| `flowchemy.data-source` | Data Source | Gather | none | `documents`: documents, `knowledge`: knowledge | It 2 · M10 |
| `flowchemy.chat` | Conversation | Shape | `hub`: hub, optional; `question`: text, optional | `answer`: answer, a branch: set for a linked Question or by Use this (a Chat tab message is answered in the tab) | It 2 · M10, M11.2d, It 10 · M37 (v3: was Chat) |
| `flowchemy.data-table` | Data Table | Gather | none | `table`: table; `source`: table-source (M11.2c) | It 2 · M11 |
| `flowchemy.data-map` | Data Map | Gather | `tables`: table-source, multiple, optional; `documents`: knowledge, multiple, optional | `ontology`: ontology; `joined`: table | It 2 · M11.2c, It 6 · M21 |
| `flowchemy.calculate` | Calculate | Gather | `tables`: table, multiple (named) | `result`: table | It 2 · M11 |
| `flowchemy.extract` | Data (version 3; was Extract) | Shape | `hub`: hub; `documents`: documents, optional; `text`: text, multiple, optional | `table`: table; `data`: text (JSON or XML) | It 2 · M11a, It 10 · M38 |
| `flowchemy.table` | Table | Shape | `hub`: hub, optional; `text`: text, optional | `table`: table | It 10 · M38 |
| `flowchemy.chart` | Chart | Shape | `hub`: hub, optional; `table`: table, optional; `question`: text, optional | `chart`: chart (publishes it) | It 2 · M11a, It 10 · M38 |
| `flowchemy.spreadsheet-writer` | Spreadsheet | Shape | `hub`: hub, optional; `tables`: table, multiple, optional | `file`: file (v2, DEC-099) | It 2 · M11a, It 3 · M13.4, It 10 · M38 |
| `flowchemy.start` | Variables (version 2; was Start) | Gather | none | one text output per row; `values`: text (`name: value` lines) | It 2 · M11.1, It 9 · M33 |
| `flowchemy.if-else` | If / Else | Steer | `input`: text, optional | `yes`, `no`: text, branches | It 2 · M11.1 |
| `flowchemy.for-each` | For Each | Steer | `list`: text, `documents`: documents, `rows`: table (one of them); `result`: text (the loop-back) | `item`: text, `results`: table | It 2 · M11.1 |
| `flowchemy.repeat-until` | Repeat Until | Steer | `input`: text, optional; `result`: text (the loop-back) | `item`: text, `final`: text (the last or best round), `rounds`: table | It 3 · M12.2 |
| `flowchemy.presentation` | Presentation | Shape | `hub`: hub, optional; `storyboardText`: text, optional | `deck`: deck; `deckFile`, `handoutFile`: file (v2, DEC-099) | It 3 · M13.1a, M13.1b, M13.4, It 10 · M38 |
| `flowchemy.doodle-video` | Video | Shape | `deck`: deck; `videoStoryboardText`: text, optional | `video`, `captionsFile`, `renderPlan`: file (v2, DEC-099) | It 3 · M13.2, M13.4 |
| `flowchemy.audio-narration` | Audio | Shape | `hub`: hub, optional; `deck`: deck, optional (or the `document` property) | `audio`, `transcriptFile`: file; `transcriptText`: text (v2, DEC-099) | It 3 · M13.3, M13.4, It 10 · M38 |
| `flowchemy.document-writer` | Document | Shape | `hub`: hub, optional; `text`: text, `tables`: table, `charts`: chart, `answers`: answer (all multiple, optional, in link order) | `wordFile`, `pdfFile`, `markdownFile`: file (v2, DEC-099) | It 3 · M12.2, M13.4, It 10 · M38 |

**Trace and checkpoints (DEC-070, DEC-079, M11.2d).** A widget says what it did with the protected `Trace(context, kind, message, details)` (kinds: Step, Input, Output, Decision, Query, Warning, NeedsYou, Info), and marks a place a run may pause with `await CheckpointAsync(context, "before-query", cancellationToken)`. Every widget has the breakpoint `before` (`WidgetBase.BreakpointBefore`). Details must never hold secrets or Confidential values: mask them first (`SensitivityHints.Mask`); the engine also redacts the run's secrets and caps the run at 2,000 entries. Tests read `WidgetTestHarness.Traces` and `TestWidgetContext.Checkpoints`. In an editor run that stops at breakpoints the run pauses there (DEC-081): `CheckpointAsync` returns when the user steps or continues, the widget's timeout doesn't count the pause, and a stop throws `OperationCanceledException`, so let it propagate and don't catch it as a failure. The Hub's answer (`HubAnswers`, for the Hub, the Conversation and every output on a Hub) traces the context pack (Info), the things and links it chose (Decision), each read (Query, with the statement) and its rows (Output, masked); `ContextPacks.Build` does the pack and the FCH7601 warnings.

- **Run Tool** (R1.37) runs a tool from the Tools page. Picking the tool adds a named input for each of its inputs; an unnamed link fills its first input. `output` picks one of several outputs; empty passes the only output, or all of them as a JSON object. The runner's refusals (tools off, not confirmed, no interpreter or isolation, a key refused) fail the step with their advice.
- **Agent** (R10.6, DEC-172) is the card of one of the project's agents: it names the agent, shows what it is, and gives it out on its `agent` port for the widgets that take one (the Hub, from M37). It runs nothing. An agent is made and changed in the Agent field of any widget that names one; it is stored in the project's Configuration, so every workflow of the project picks from the same list.
- **Hub** (R10.9, R10.10, DEC-173) brings together who works and what they work with. Everything is a link (its one setting, `rowsOf`, is for the `table` output): link an Agent card to `agent`, a text such as a Brief to `brief`, Data Tables' `Source` to `tables`, worked-out tables to `data`, Data Sources to `knowledge`, a Data Map's ontology to `blueprint` and other text to `context`. Its `hub` output is a `HubValue`: the agent's name, the Brief and the sources, with no secret and no row of a source; only a `hub` input takes it. Its `answer` is worked out when it is linked or shown as a result, or when nothing is linked after the Hub and it has a Brief (without an agent that fails, and says what to link): the agent answers the Brief with its tools (R7.5–R7.9, DEC-140: the agent's `maxSteps` and `maxTokens` bound the loop, FCH6008 says when one ran out, and it asks before a tool that may change something, DEC-141), reading the linked tables and knowledge as the Conversation does. Without sources it is an ordinary conversation. In a lead's frame the Hub is the helper. Help: `docs/help/agents.md`.
- **The Hub's numbers** (R10.16 to R10.19, DEC-175). Its `table` output is the linked tables joined along the ontology (`HubTables.JoinAsync`, the join Data Map uses: `JoinedTables`, `JoinedRows`), worked out only when linked, with no agent and no model: one row per the thing that reaches the most others, or the one `rowsOf` names; a row without a match stays, a row whose link finds several rows is given once for each, up to 10,000 rows, and a cut says both numbers. When the agent answers and the linked tables join, it is offered the tool `totals` (`HubTotals`: `formulas`, and optionally `group_by`, `where`, `one_row_per`), which reads every row and gives the result as a table; it reads no Confidential column (a call that names one in a formula, a group or the condition is refused before anything is worked out), and its result carries the join's notes (rows given more than once, a cut); a table that was cut is then shown to the agent as its first 20 rows, and the answer's note says "… were shown to the agent; the totals are of every row". A model that can't call tools is asked again without the tool, with the rows that were read. These reads are marked `ShareInRun`: a run reads the same rows once.
- **Output widgets** (R10.11, DEC-173) derive from `OutputWidgetBase`: an optional `hub` input, `LinkedHub`/`RequireHub`, and `AskAsync(context, hub, request, cancellationToken)`, which lets the Hub's agent answer a request over what the Hub links. Use it instead of writing another answer path. The agent is found by its name among the project's agents; a Hub without an agent fails with "Link an Agent card to the Hub's Agent input."
- **Lead Agent** (R7.10, DEC-145) shares a task among the Hubs in its frame, each with its own Agent card. Its model sees each helper as something to call: a name made from the label (`order_clerk`), what the helper's agent is for (its `purpose`) and one input, `task`. `maxSteps` (20, at most 50) and `maxTokens` (100,000) are for the lead and all helpers together. It has no tools of its own. Help: `docs/help/agents.md`.
- **Save to Store** adds its text as a new file at `path` in a store that reads and adds, or the files linked to `files` (DEC-099: at most 50, 256 MB each, read from the run's workspace; FCH6010 when one isn't there). Files are saved by family under one free name (`steering-q3.pptx` and `steering-q3.handout.pdf` together); `path` is their folder, or with one family a name ending in the first file's extension, which renames the family. A file labelled above the store stops it (FCH5015; a store without a label counts as Public). It never overwrites: `ifExists` adds a number (`summary (2).md`, up to 100) or stops; outside a final run `.draft` goes before the extension. It outputs the first path it saved and publishes them all.
- **Data Table** (R2.10) reads a table or runs one read-only `SELECT` through a database credential (`connection`: SQLite in a store, or SQL Server), or reads a CSV file or one sheet of an `.xlsx` file from a store (`store`, `path`, `sheet`: empty is the first; row 1 names the columns, DEC-129). Rows are capped by `maxRows` (default 1,000, at most 10,000) and the read by `timeoutSeconds`; `@name` parameters in a query come from Advanced settings in a later milestone. The output Table keeps typed columns and says when rows were left in the source, with both numbers when the source could be counted (`Table.TotalRows`, `Table.Cut`: "200 of 5,000 rows"). Its `Source` output says what it reads without reading it (`TableSource`: the table, the file and sheet, or the SELECT): a widget linked to it may read that and nothing else (DEC-167). Its **Ontology** button shows what NeuRail knows of the source by itself and lets people correct it; a column tagged in one read stays masked in every other until someone lowers its tag there with a reason (DEC-132, DEC-133).
- **Data Map** (C6, M11.2c) is a view onto a workspace ontology (`ontologyName`, `$onto:Name`): link Data Tables' `Source` and Data Sources' Knowledge, then Open the map in its Ontology field to draft things from those sources, rename them by typing ("call cust_mstr Customer"), drag from one thing's circle to another to draw a link, check the match on up to 1,000 real rows, and confirm it. At run time it outputs the ontology under the name it is saved as (not the document's own `name`), so Chat checks its reads against it when no linked Data Table names one. Any widget with an Ontology field (`Editors.Ontology`) gets the `$onto:` picker, New ontology and Open the map, and a health dot on its card. A Data Table linked only through `Source` reads no rows (DEC-067). The joined table reads a thing only when its own table is linked (DEC-167); a linked Data Source opens the map's things in its store or folder, and with nothing linked the map reads every source it names. **Joined table** (`joined`, M21, DEC-134) gives one row per thing (`rowsOf`, **One row per**; empty for the thing whose links reach the most others) with what its confirmed links find in other tables, files and folders, as `department_name`; a link to a folder gives the file's place in the store. It is read only when linked, with no model, and each column keeps its strictest label.
- **Calculate** (R2.12) takes named Table inputs (the link's name, else the table's name). `matches` holds one `A.x = B.y` per line, joined in order (`join`: inner or left; text keys match ignoring case and outer spaces); `formulas` are `Name = expression` pairs in the expression language with column references (`Invoices.amount`, or `amount` when only one table has it) and the aggregates `sum`, `avg`, `min`, `max`, `count` over a group; `groupBy` lists the columns to group on. A formula can use an earlier one. Errors name the formula and the row or group. An empty cell gives an empty result (DEC-075); the run's FCH6005 warning counts the empty results in the formulas' columns. `where` ("Keep rows where", R10.20, DEC-175) is a condition on a row, checked before the rows are grouped: `year = 2026 and amount > 0` (`and`, `or`, `not` and `<>` are read as `&&`, `||`, `!` and `!=`; a comparison after `not` goes in brackets). A value that isn't true or false fails the step and names the row; an empty one drops the row.
- **Outputs with a request** (R10.15, DEC-174): Table, Data, Chart, Spreadsheet, Document, Presentation and Audio each have a `request` property. `OutputWidgetBase.MakeAsync(context, Request, form, cancellationToken)` asks the Hub's agent for it (empty: the Hub's Brief; neither: "There is nothing to make from the Hub."), with `form` saying how to write an answer the widget reads as data; it returns `null` when no Hub is linked. `MakeTableAsync` asks for rows and reads them with `TableText`. The rule for a new output: ready data linked wins and asks no model; only without it is the Hub asked.
- **Table** (R10.14, DEC-174) gives rows and columns. With a Hub its agent works them out from `request`, with a linked `text` passed as quoted information; without a Hub the linked text's own table is read with no model. `TableText` reads a JSON list of objects anywhere in the text, or a Markdown table: a column of numbers is a number column, of true and false a yes/no column, else text. `columns` (names separated by commas) keeps those columns in that order; `name` is the table's name in formulas. An answer or a text without a table fails the step.
- **Data** (R10.14, DEC-174; Extract until its version 2, R2.11) derives from `OutputWidgetBase`: the agent of the linked Hub reads. It reads the documents linked to `documents` and each text linked to `text` as one document; with neither, the Hub's agent answers `request` (empty: the Hub's Brief) from what the Hub links, and the fields are read from that answer as from a document named `Answer`. Outputs: `table`, and `data`, the same rows as JSON or XML (`format`): a list with an entry per row, numbers as numbers, dates as `yyyy-MM-dd`, a missing value `null` or an empty element. `requireAll` (Stop on an empty value) fails the step, naming the document and the field, before any output is set. `fields` holds one field per row: its name, then `text`, `number`, `date` or `yes/no` and what to look for (`number: the contract's value in CAD`), or an example the type is read from (`e.g. 12000`). `rowPer` is `document` (one row each) or `entity` (one row per `entity`, such as an invoice line). Each document (at most 100, the first 40,000 characters) goes to the model with numbered lines inside a `<document>` tag, as data; the reply must be JSON (`ChatResponseFormat.Json`) with a value and a line per field. A value of the wrong type, on a line out of range, or a number not written on the line it cites is a problem; with problems the model is asked once more, then broken values stay empty. The table has a `document` column and the fields; each value cites its line in `Table.Sources` (`Line 3`), and FCH6004 counts the empty values. With the Echo model every value is empty.
- **Chart** (R2.13) draws a table: `kind` (auto, line, bar, stacked, scatter, pie), `title` (else the linked question, else "values by x"), `x` (a text or date column, or a number column for a scatter) and `values` (number columns separated by commas; empty: all). Auto picks a line over dates, bars over text and a scatter of two number columns. At most 500 labels and 8 series (one per palette colour); a pie keeps 7 slices and adds the rest as "Other". The output is a `Chart`: the `ChartSpec` (the data, as JSON) and an SVG built from escaped text only, which the run panel shows as an `<img>`.
- **Spreadsheet** (R2.14) saves `tables` as an Excel workbook (`format: xlsx`, one sheet per table, through `ISpreadsheetWriter`) or a CSV file of one table (`csv`, UTF-8 with a byte-order mark). Text cells and column names starting with `=`, `+`, `-`, `@`, a tab or a carriage return get a leading `'`, so a spreadsheet app can't run them (CSV injection); every CSV field is quoted. The file is kept in the workspace as `fileName` (default the first table's name) and linked from `file` (DEC-099); link it to Save to Store to put it in a store. At most 20 tables and 20 MB.
- **Variables** (R9.9, DEC-161, DEC-169) holds the values a workflow starts from, one row each: typed here, asked before a run, or taken from the project or the workspace. Each becomes a run variable (`$var:Region`) and an output that can be linked. Types: text, long text (100,000 characters), number, yes/no; a missing required value or a wrong type fails the step. A value may use `$var:` of a row above or of a shared variable. It runs first. Text Input and Start merged into it.
- **If / Else** (R2.16) evaluates `condition` (the expression language) to true or false and sets `yes` or `no` to its input (or to `yes`/`no` without one); the other branch's widgets are skipped as not taken.
- **For Each** (R2.17) takes one list: `list` (one item per line), `documents` (one per document) or `rows` (one per row, as `column: value` lines). Dragging it in creates its frame; widgets dropped in the frame run once per item, reading `item`/`index` in expressions or `{{item}}`/`{{index}}` in templates, and may read widgets outside. Link the frame's last widget back into `result`; `results` is a table with `item`, `ok` and `result`. At most 1,000 items, one at a time; with `continueOnFailure` a failed item leaves its result empty instead of failing the run. Frames inside frames aren't supported.
- **Repeat Until** (R3.2) gives `item` (the `input` in round 1, then the round before's result) to its frame's first widget and takes the frame's last widget's output on `result`, round after round, until `stopWhen` holds: an expression `condition` (reading `round` and `result`, written with `&&` and `||`) or plain `words` judged by the `judge` agent (DEC-172). `maxRounds` (default 3, at most 10) and an optional `tokenBudget` cap it, and it stops early when a round changes nothing. `return` is the last round or the best by `bestBy` (an expression; the highest wins) on `final`; `rounds` has one row per round. Each round's result is an artifact with a `round-N` qualifier; the judge's verdicts are frozen and can be corrected in the Decisions tab (`overrides`). Used-up rounds or budget is FCH6008. A draft runs one round.
- **Document** (R3.3) turns its linked text (a safe Markdown subset: headings, paragraphs, lists, bold, italic, code, links, tables), tables, charts and answers with citations, in link order, into a `DocumentPlan`, then writes the chosen formats (`word` with native charts, `pdf` with vector charts in the standard fonts, `markdown`) under one family name (`fileName`, default the title) in the workspace, linked from `wordFile`, `pdfFile` and `markdownFile` (DEC-099); Save to Store puts them in a store (`renewal-risks.docx/.pdf/.md`), never overwriting. Raw HTML and images are dropped and links that aren't http, https or mailto keep only their text, noted as FCH6009; so are characters the PDF can't show. Renders are artifacts reused while the plan is unchanged. A draft writes Markdown only (`.draft.md` once saved); a plan preview publishes the Markdown and makes no file.
- **Presentation** (R3.4–R3.11, M13.1) reads a storyboard (`storyboard`: a .docx, .txt or .md file in `folder` of `store`, or linked `storyboardText`, one of the two) and the workbooks its SOURCES name in the same folder. Each slide's DATA lines become one table: sheets, Excel Tables or named ranges; headers over merged rows joined as `Revenue › Actual`; columns matched exactly, then ignoring case and spacing, then by their words with a warning (FCH8105) and a decision; Total rows left out; two sources aggregated to the key and joined on MATCH ON or their one shared column. Errors (FCH80xx, FCH81xx) stop the run and list the real headers; corrections in the Decisions tab (`overrides`) apply on the next run. Slide tables are `sources` artifacts. M13.1b builds the deck: the key message as the action title (at most 12 words; at most 5 bullets of 12 words, FCH8202), the chart the CHART text names or the data's shape suggests (a decision when chosen), pivots as tables (FCH8207 and an appendix slide when cut), pictures from IMAGES (.png or .jpg in the folder, or pasted in the .docx with that caption; Redraw keeps the picture for now, FCH8208), a `logo` on content slides unless the template's master has a picture, and speaker notes: NOTES as written, else by rules from the data or by the `agent` (FCH8204; `assistant` until version 3), each number checked against the data (FCH8203) and also given as spoken text. `template` (.potx or .pptx in the folder) supplies layouts by name (closest one with FCH8206) and the theme. It keeps the deck in the workspace as `fileName` (default the deck's title) and outputs `deckFile` and `Deck` (DEC-099; Save to Store puts the file in a store; the store must offer .png or .jpg for pictures); the manifest, chart rows and pictures are kept as artifacts. Each beat's ON must name a part of its slide (FCH8201 stops the run before anything is written); a box or arrow of a Redraw diagram reveals the picture, and a chart's category the whole chart. Final runs also make `<name>.handout.pdf` (`handoutFile`; `handout`, on by default: each slide's title, text, chart, table and notes through the PDF writer Document uses; FCH6009 when the standard fonts drop characters; FCH8205 when the workspace doesn't keep it, and the deck stays). Everything kept carries the step's label (its store's and upstream steps', DEC-099); the optional **Sensitivity floor** (Advanced) only raises it. Draft runs make a draft deck (`.draft.pptx` once saved) and no handout (FCH8205); plan previews make no file. `docs/help/storyboard-assistant-instructions.md` and `storyboard-template.docx` (from `scripts/make-storyboard-template.cs`) help an assistant draft the storyboard; `scripts/make-media-demo.cs <folder>` writes the steering example.
- **Video** (R3.12–R3.16, M13.2) turns Presentation's `deck` package into a whiteboard video plan: one scene per slide (an optional VIDEO storyboard, `videoStoryboard` in `store` or linked `videoStoryboardText`, adds Intro, Outro, `SCENE after|before SLIDE n` blocks, Skip and SPECIAL instructions; unknown slides FCH8307, unknown instructions FCH8314). Each beat draws the part it talks about: explicit ON, else each sentence matched by word overlap (a `beat-match` decision; FCH8308 when ON names nothing); more than 7 parts are grouped (FCH8306); charts are redrawn from the package's rows in the order the narration names their categories (pivots reduced, FCH8312); SHOW picks one of 16 built-in doodles or is lettered (FCH8313). Each beat is said by the voice (`voice` Female or Male; `voiceSource` empty for the local voice (the system voices on Windows, Flite on Linux), or an OpenAI-compatible credential; a Confidential deck or **Sensitivity floor** with a hosted voice stops before any call, FCH8311; no engine FCH8315) and kept as a `voice` artifact keyed by its text, voice, engine, rate and language. Timing is audio first (drawing 70 % of a beat, 0.3 s between beats, 0.8 s per scene, Pause after, Hold N); `targetMinutes` (or the storyboard's Length, FCH8316) sets the rate within ±10 % (FCH8301 when missed). The video (H.264 and AAC MP4; Final 1920×1080 at 30 frames a second with the hand, Draft 960×540 at 15 with a DRAFT badge, simpler strokes and a 2-second card for each scene the sample leaves out), captions (`captions`, SRT, 2 × 42 characters, never across beats; word timings estimated, FCH8305; also a soft subtitle track) and the render plan are kept in the workspace as `<fileName>.mp4`, `<fileName>.srt` and `<fileName>.plan.json` (default the deck's name with `.doodle`) and linked from `video`, `captionsFile` and `renderPlan` (DEC-099); Save to Store puts them in a store (`.draft` before the extension outside Final runs). Each scene's segment is a `renders` artifact keyed by what it draws and says, so a rerun after one slide changed re-renders one scene and joins without re-encoding; the scene strip (SVG) and render plan are `renders` artifacts too. Frames are drawn with SkiaSharp (letters traced contour by contour, then filled). FFmpeg (with an H.264 and the AAC encoder) and an installed font are checked before any voice is made (FCH8302, FCH8303, FCH8310); when the theme font is missing, another is used and traced. HIGHLIGHT words are underlined in accent (circled when a single number) as the voice says them. `music` (MP3, WAV or M4A, 50 MB) loops about 18 dB under the voice in finals only, silent in No music scenes; a file the store or FFmpeg can't read costs the music, not the video (FCH8309). The terminal shows the voice characters sent and the clips and segments reused. *Preview plan* shows the scene strip and script with timings estimated at 150 words a minute, with no voice, no FFmpeg and no file made. It requires FFmpeg (optional `local-voice`).
- **Audio** (R3.13, R3.14, R3.21, R3.25, M13.3) makes an MP3 with a chapter per slide or heading from Presentation's `deck` package or a `document` in `store` (PDF, Word, PowerPoint, text, Markdown or a saved web page; exactly one, else FCH8401; an unreadable or oversized file FCH8402). `mode`: **As written** reads the notes or text; **Narrated** adds a spoken introduction and "Next: …" bridges between topics to a deck, and turns a document's parentheses, defined abbreviations and long sentences into speech by rules; **Summary** keeps each chapter's most telling sentences within `targetMinutes` × 150 words (default a fifth of the text, at most 15 minutes). An optional `agent` (`assistant` until version 3) rewrites (Narrated) or condenses (Summary) a document chapter by chapter; its answers are frozen as `inferences` artifacts, never sent for a Confidential label, and dropped for the rules' version when they state a number the chapter doesn't (FCH8408). Documents are cleaned for listening: running headers and footers, page numbers, the table of contents, footnote markers, web addresses and pictures without a description are left out (FCH8406); tables, figures, code and formulas become a sentence or two (FCH8405); a document without headings is one chapter (FCH8409). `range` (`slides 3-6`, `pages 1-10`, `chapters 2, 4`) narrates a part (numbers it doesn't have FCH8403). `narrationNotes` (a NARRATION storyboard: Audience, Skip, Say it like this, End with, Author, Language; other labels FCH8407) steers it. Each line is said once and kept (`VoiceStage`, as Video: `voice`, `voiceSource`, the **Sensitivity floor**, FCH8304, FCH8311, FCH8315); each chapter is encoded once to MP3 and kept as a `renders` artifact keyed by its audio, so a changed slide re-encodes one chapter; chapters are joined frame by frame without re-encoding under an ID3v2.3 tag with title, author and chapter markers. `targetMinutes` changes the rate within ±10 % (FCH8301 when missed). `music` (MP3, WAV or M4A, 50 MB) loops about 18 dB under the voice in finals only (FCH8309 when unreadable). The MP3 is kept in the workspace as `<fileName>.mp3` (default the deck's or document's name with `.narration`) and linked from `audio`, with `<fileName>.transcript.md` linked from `transcriptFile` when `transcript` is on (DEC-099; Save to Store puts them in a store, `.draft` outside Final runs); the `transcriptText` output always has the transcript (Markdown, each chapter with its start time). A draft narrates a sample of chapters at 22 kHz mono with the local voice and lists the rest; *Preview plan* shows the transcript with estimated times and makes no file. FFmpeg with an MP3 encoder is checked before any voice (FCH8302, FCH8404). It requires FFmpeg (optional `local-voice`).
- **Brief** (R1.52, R9.6) gives a prompt from what you type:
  - `{input}` is the linked text; several links are joined by a blank line. The run fails if the text uses `{input}` and nothing is linked.
  - `{name}` comes from the named input of that name. One that nothing fills stays as written, and FCH3006 warns about it.
  - `{{` and `}}` give literal braces. Any other brace is plain text, so JSON in a prompt needs no escaping.
  - `audience`, `tone`, `length` and `format` are optional, and each adds a line under the text (`Audience: new hires`).
  - `versions` keeps the earlier texts (at most 10): the editor adds one at Save when the text changed, and the Versions field restores one.
- **Data Source** (R2.3, R9.7) takes one uploaded `file`, or a store (`$store:Name`) with an optional `path` (a folder or a file) and `fileTypes`. `knowledge` tells a Hub what to search, in a store only; `documents` loads the file, or every readable file directly in the folder (at most 200), only when it's linked or shown. It reads with the `IDocumentParser` registered for each extension: `.md`, `.txt`, `.pdf`, `.docx`, `.pptx`, `.xlsx`, `.csv`, `.tsv`, `.html` and `.htm` (a saved web page: scripts, styles, navigation and footers left out). A scanned PDF page loads as a note that it needs OCR. A missing file or path, or an unsupported type, fails with a recommendation.
- **Conversation** (R2.5, R10.12, DEC-173; `flowchemy.chat`, Chat until version 2) is a window to keep asking the Hub linked to it. The question comes from `question`, else the run panel's Chat tab, where follow-ups are first rewritten as standalone questions from the last turns. The Hub's agent searches the Hub's Knowledge for the `passages` (top K, 1–20, default 6) closest to the question and answers from them with `[n]` citations; passages reach the model quoted in `<source>` tags as data. With `refuseWithoutSource` it answers "I couldn't find anything about that in the sources." when the Hub has sources and nothing matches; `showSources` keeps the cited passages in the answer. With Data Tables' `Source` linked to the Hub's `tables` (DEC-079, DEC-167) it reads the confirmed things the question touches, each only when its own table is linked, at most 200 rows each under the Blueprint or else the tables' own ontology; a linked SELECT gives its result only. The answer ends with "Not everything was read:" and one line per thing the question names that isn't linked, or per table that was cut (`HubAnswers.WithNotes`). **A message from the Chat tab is answered in the tab and not passed on:** the `answer` output is a branch, set only for a linked Question or when the person presses **Use this** on an answer (`IChatSession.UseThis`), which runs what is linked after the Conversation with that answer and asks no model. Its step is never cached. Version 2 named its own agent and took the sources itself: the upgrade adds a Hub and an Agent card before it.
- **LLM Chat and Ask Agent are the Hub** (DEC-173). `flowchemy.llm-chat` (which held its own model settings until version 2, then named an agent, DEC-172) and `flowchemy.ask-agent` upgrade to a Hub with an Agent card: the prompt or question is the Brief, the reply is the Answer. An agent's role comes first in the system prompt, then its instructions; its creativity and reply length are sent when set, else the provider's default applies.
- **Set Variable** (Logic) evaluates its `value` Expression and sets the runtime variable `name`; widgets after it read `$var:name`. It passes its input on, or the value when nothing is linked.
- **HTTP Request** (Tools) calls a URL through `IWidgetHttp`. `authorization` may hold `$api:Name`, filled in only for a host the key is bound to (R1.51); a 401 or 403 recommends checking the key.
