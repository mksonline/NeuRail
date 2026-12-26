using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// What the editor's components share, cascaded from the project page: the workflow, the workspace's resources the
/// pickers offer, the Designer or Expert view, the widget being dragged from the panel and the latest run. <see cref="Revision"/> grows
/// whenever something other than a widget changes, so cards that render only on change know to render again.
/// </summary>
public sealed class EditorSession
{
    private readonly Dictionary<string, (int Node, int Session, int Changes, IReadOnlyList<ValidationIssue> Issues)> _issues = new(StringComparer.Ordinal);
    private EditorView _view;
    private string? _selected;
    private int _checkedChanges;

    /// <summary>Creates the session of one workflow.</summary>
    /// <param name="model">The workflow being edited.</param>
    /// <param name="projectId">The project the workflow belongs to.</param>
    public EditorSession(EditorModel model, Guid projectId)
    {
        Model = model;
        ProjectId = projectId;
        Run = new RunMonitor(id => model.Find(id)?.DisplayName ?? id, id => model.Find(id)?.Descriptor);
        Run.Changed += Raise;
    }

    /// <summary>Raised when the view, the resources, the selection or the run change.</summary>
    public event Action? Changed;

    /// <summary>Gets the workflow being edited.</summary>
    public EditorModel Model { get; }

    /// <summary>Gets the project id.</summary>
    public Guid ProjectId { get; }

    /// <summary>The workflow's id within the project (R10.7); the main one by default.</summary>
    public string WorkflowId { get; init; } = Core.Model.WorkflowDocument.MainId;

    /// <summary>
    /// The project's agents (R10.6), for agent fields: the stored ones and, until the workflow is saved, the ones an
    /// upgrade made of older widgets' settings (DEC-172).
    /// </summary>
    public IReadOnlyList<Core.Model.AgentDefinition> Agents { get; private set; } = [];

    /// <summary>
    /// Saves an agent into the project's Configuration: the page that shows this session sets it, and the agent picker
    /// calls it with a new or a changed agent. It answers whether the agent was saved. <see langword="null"/> while no
    /// page can save.
    /// </summary>
    public Func<Core.Model.AgentDefinition, Task<bool>>? SaveAgent { get; set; }

    /// <summary>The widget panel's open groups; empty when a project loads, so every group is collapsed (R9.15).</summary>
    public ISet<string> OpenGroups { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Starts "Run to here" on a widget (DEC-091): the page that shows this session sets it, and a card's button calls it
    /// with its widget id. <see langword="null"/> while no page runs this session's workflow.
    /// </summary>
    public Func<string, Task>? RunToHere { get; set; }

    /// <summary>
    /// Answers what a widget asks before it acts (R7.7): the page that shows this session sets it, and the prompt on the
    /// card or in the Run panel calls it with the question and whether the widget may.
    /// </summary>
    public Func<Core.Runs.ApprovalRequested, bool, Task<bool>>? AnswerApproval { get; set; }

    /// <summary>The sample data pinned on this workflow's output ports (DEC-091).</summary>
    public IReadOnlyList<PinDto> Pins { get; private set; } = [];

    /// <summary>Whether editor runs take the pins (the Use pins switch, DEC-091); on by default, and only matters when there are pins.</summary>
    public bool UsePins { get; set; } = true;

    /// <summary>
    /// The run mode the user picked from the Run button's menu (R3.20, DEC-089), or <see langword="null"/> before they pick
    /// one: then <see cref="RunMode"/> follows the workflow.
    /// </summary>
    public RunMode? ChosenMode { get; set; }

    /// <summary>
    /// The widgets with a draft profile (R3.20), with what a draft changes for each, such as "one round"; the mode menu
    /// shows only when there is one.
    /// </summary>
    public IReadOnlyList<(string Name, string Profile)> DraftProfiles =>
        [.. Model.Nodes.Where(node => node.Descriptor?.DraftProfile is not null).Select(node => (node.DisplayName, node.Descriptor!.DraftProfile!))];

    /// <summary>
    /// The mode the next run uses: the user's pick, else a draft when a widget has a draft profile (so a first run is quick
    /// and cheap) and final otherwise, as before draft runs existed.
    /// </summary>
    public RunMode RunMode => DraftProfiles.Count == 0 ? RunMode.Final : ChosenMode ?? RunMode.Draft;

    /// <summary>Replaces the pins shown, so the cards and the inspector show them.</summary>
    /// <param name="pins">The workflow's pins.</param>
    public void SetPins(IReadOnlyList<PinDto> pins)
    {
        Pins = pins ?? [];
        Raise();
    }

    /// <summary>Kept artifacts per widget id (DEC-093), for the cards' counts.</summary>
    public IReadOnlyDictionary<string, int> ArtifactCounts { get; private set; } = new Dictionary<string, int>();

    /// <summary>Raised by each finished run, so the Artifacts and Decisions tabs read the catalog again.</summary>
    public int ArtifactsRevision { get; private set; }

    /// <summary>
    /// Opens the Artifacts tab (DEC-093) for a widget, or with an artifact's display id selected: the page that shows this
    /// session sets it; cards and the terminal call it.
    /// </summary>
    public Func<string?, string?, Task>? ShowArtifacts { get; set; }

    /// <summary>The widget the Artifacts tab shows, or <see langword="null"/> for all.</summary>
    public string? ArtifactsWidget { get; set; }

    /// <summary>The display id the Artifacts tab selects when it next loads, if any.</summary>
    public string? ArtifactsSelect { get; set; }

    /// <summary>Replaces the artifact counts after a run or a load, so the cards show them.</summary>
    /// <param name="counts">Kept artifacts per widget id.</param>
    /// <param name="ranAgain">Whether a run made them, so the tabs read the catalog again.</param>
    public void SetArtifactCounts(IReadOnlyDictionary<string, int> counts, bool ranAgain = false)
    {
        ArtifactCounts = counts ?? new Dictionary<string, int>();
        if (ranAgain)
        {
            ArtifactsRevision++;
        }

        Raise();
    }

    /// <summary>The pin on a widget's output port, or <see langword="null"/>.</summary>
    /// <param name="widgetId">The widget.</param>
    /// <param name="portId">The output port.</param>
    /// <returns>The pin.</returns>
    public PinDto? PinOf(string widgetId, string portId) => Pins.FirstOrDefault(pin => pin.WidgetId == widgetId && pin.PortId == portId);

    /// <summary>
    /// The workflow as the latest run started with it (or as edits at its pauses changed it), so <i>Continue with my
    /// edits</i> can tell whether the widget the run waits before was changed (DEC-091).
    /// </summary>
    public WorkflowDocument? RunDocument { get; set; }

    /// <summary>
    /// The properties of the widget the run is paused before, when they were edited since the run took them
    /// (DEC-091); <see langword="null"/> when the run isn't paused before a widget or its properties are unchanged.
    /// </summary>
    public JsonObject? PausedEdits => Run.Paused is { Breakpoint: WidgetBase.BreakpointBefore, WidgetId: var id }
        && Model.Find(id) is { } node
        && RunDocument?.Widgets.FirstOrDefault(widget => widget.Id == id) is { } started
        && !JsonNode.DeepEquals(node.Properties, started.Properties ?? [])
            ? node.Properties
            : null;

    /// <summary>The ids of the properties edited in the paused widget since the run took them (DEC-091).</summary>
    /// <returns>The ids, in the widget's order; empty when nothing was edited.</returns>
    public IReadOnlyList<string> PausedEditIds()
    {
        if (PausedEdits is not { } edits)
        {
            return [];
        }

        // PausedEdits found the paused widget in RunDocument.
        var before = RunDocument!.Widgets.First(widget => widget.Id == Run.Paused!.WidgetId).Properties ?? [];
        return [.. edits.Select(pair => pair.Key).Concat(before.Select(pair => pair.Key)).Distinct(StringComparer.Ordinal)
            .Where(id => !JsonNode.DeepEquals(edits[id], before[id]))];
    }

    /// <summary>The run took the paused widget's edits (DEC-091): they become what the run has, so a later pause compares with them.</summary>
    /// <param name="widgetId">The widget.</param>
    /// <param name="properties">The properties sent.</param>
    public void AcceptEdits(string widgetId, JsonObject properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (RunDocument is { } document)
        {
            RunDocument = document with
            {
                Widgets = [.. document.Widgets.Select(widget => widget.Id == widgetId ? widget with { Properties = (JsonObject)properties.DeepClone() } : widget)],
            };
        }
    }

    /// <summary>Gets the latest run, which the Step Inspector and the cards show (R1.53).</summary>
    public RunMonitor Run { get; }

    /// <summary>The stored run the shown run is compared with (R1.58), or <see langword="null"/>.</summary>
    public RunMonitor? Compare { get; private set; }

    /// <summary>The Chat tab's conversation (R2.6).</summary>
    public ChatConversation Chat { get; } = new();

    /// <summary>What the last Check found (R1.24, R1.58), or <see langword="null"/> before the first Check.</summary>
    public CheckResultDto? Check { get; private set; }

    /// <summary>Compares the shown run with a stored one, or stops comparing.</summary>
    /// <param name="run">The stored run, or <see langword="null"/> to stop.</param>
    public void CompareWith(RunDetailDto? run)
    {
        if (run is null)
        {
            Compare = null;
        }
        else
        {
            var monitor = new RunMonitor(id => Model.Find(id)?.DisplayName ?? id, id => Model.Find(id)?.Descriptor);
            monitor.Show(run);
            Compare = monitor;
        }

        Raise();
    }

    /// <summary>Keeps what Check found, for the Step Inspector's Issues, the cards and the fields (R4.13).</summary>
    /// <param name="result">The result, or <see langword="null"/> to clear it.</param>
    public void SetCheck(CheckResultDto? result)
    {
        Check = result;
        _checkedChanges = Model.Changes;
        if (result is not null && !Run.IsRunning)
        {
            // The server has checked the workflow since the run was refused: its answer replaces the run's on the cards.
            Run.ClearRefused();
        }

        Raise();
    }

    /// <summary>
    /// What opening the workflow upgraded (R4.17): one FCH3005 note per widget, shown on its card and in the terminal's
    /// open problems until the workflow is saved, which keeps the upgrade.
    /// </summary>
    public IReadOnlyList<ValidationIssue> Upgrades { get; private set; } = [];

    /// <summary>Keeps the upgrade notes of the workflow just opened, or forgets them after a save.</summary>
    /// <param name="upgrades">The notes; empty to forget them.</param>
    public void SetUpgrades(IReadOnlyList<ValidationIssue> upgrades)
    {
        ArgumentNullException.ThrowIfNull(upgrades);
        Upgrades = upgrades;
        Raise();
    }

    /// <summary>
    /// Forgets what Check found when the workflow changed since (R4.12): a live check that couldn't be made leaves no
    /// server issue about an older workflow on a card.
    /// </summary>
    public void DropStaleCheck()
    {
        if (Check is not null && _checkedChanges != Model.Changes)
        {
            SetCheck(null);
        }
    }

    /// <summary>
    /// A widget's issues as its card shows them (R4.13): the browser's checks, the server's Check and the issues of a
    /// refused run, each problem once (<see cref="EditorIssues.Merge"/>).
    /// </summary>
    /// <param name="node">The widget.</param>
    /// <returns>The issues, errors first.</returns>
    public IReadOnlyList<ValidationIssue> IssuesOf(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_issues.TryGetValue(node.Id, out var cached) && cached.Node == node.Revision && cached.Session == Revision && cached.Changes == Model.Changes)
        {
            return cached.Issues;
        }

        // The browser marks every loop with its own route; the server reports one of them.
        var marked = Model.Loops().Routes.Count > 0;
        var issues = EditorIssues.Merge(node.Id, Model.IssuesOf(node), [.. (Check?.Issues ?? []).Where(item => item.Code != IssueCodes.Cycle || !marked), .. Upgrades], Run.Refused);
        _issues[node.Id] = (node.Revision, Revision, Model.Changes, issues);
        return issues;
    }

    /// <summary>The issues of one property of a widget, as its field shows them.</summary>
    /// <param name="node">The widget.</param>
    /// <param name="propertyId">The property.</param>
    /// <returns>The issues, errors first.</returns>
    public IReadOnlyList<ValidationIssue> IssuesOf(EditorNode node, string propertyId) =>
        [.. IssuesOf(node).Where(item => item.Target?.Property == propertyId)];

    /// <summary>
    /// Whether an issue's fix is worth a button (R7.16): a click would change something, and the problem still stands by
    /// the browser's own checks or by a Check of the workflow as it is now. So an old line never offers an old fix.
    /// </summary>
    /// <param name="fix">The fix.</param>
    /// <returns><see langword="true"/> to offer it.</returns>
    public bool Offers(IssueFix fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        return Model.CanApply(fix)
            && (Model.IssuesOf(Model.Find(fix.WidgetId)!).Any(issue => issue.Fix == fix)
                || (_checkedChanges == Model.Changes && Check?.Issues.Any(issue => issue.Fix == fix) == true));
    }

    /// <summary>
    /// Every open problem of the workflow (R4.14), as the terminal lists them while nothing runs: each widget's issues in
    /// canvas order, then what Check found about the workflow as a whole.
    /// </summary>
    /// <returns>The issues.</returns>
    public IReadOnlyList<ValidationIssue> OpenIssues()
    {
        // A loop is one problem on several cards (R4.16): it is listed once, in the browser's words, which mark its
        // route; the server's own FCH4005 about the same workflow isn't listed again.
        var loops = new HashSet<string>(StringComparer.Ordinal);
        var marked = Model.Loops().Routes.Count > 0;
        return
        [
            .. Model.Nodes.SelectMany(IssuesOf).Where(item => item.Code != IssueCodes.Cycle || loops.Add(item.Message)),
            .. (Check?.Issues ?? []).Where(item => (item.Target?.WidgetId is not { } id || Model.Find(id) is null) && !(marked && item.Code == IssueCodes.Cycle)),
        ];
    }

    /// <summary>Gets the project's name, for things named after it, such as a new Data Map's ontology (Q-O6).</summary>
    public string? ProjectName { get; init; }

    /// <summary>Gets a number that grows with every change other than to a widget.</summary>
    public int Revision { get; private set; }

    /// <summary>Gets the workspace's credentials, by name, for credential fields.</summary>
    public IReadOnlyList<string> Credentials { get; private set; } = [];

    /// <summary>
    /// Gets the names in <see cref="Credentials"/> that open a database. A credential field lists them only for a widget
    /// with a query property, and lists only the others for every other widget (R1 of M11.2a).
    /// </summary>
    public IReadOnlySet<string> DatabaseCredentials { get; private set; } = new HashSet<string>();

    /// <summary>Gets the workspace's assistants, by name, for assistant fields (R1.36).</summary>
    public IReadOnlyList<string> Assistants { get; private set; } = [];

    /// <summary>Gets the workspace's tools, for tool fields (R1.37).</summary>
    public IReadOnlyList<ToolDto> Tools { get; private set; } = [];

    /// <summary>Gets the project's files, for file fields.</summary>
    public IReadOnlyList<StoredFileDto> Files { get; private set; } = [];

    /// <summary>Gets or sets the view: Designer hides advanced settings behind Auto chips (R1.50, Q25).</summary>
    public EditorView View
    {
        get => _view;
        set
        {
            if (_view != value)
            {
                _view = value;
                Raise();
            }
        }
    }

    /// <summary>Gets or sets the id of the selected widget, or <see langword="null"/>.</summary>
    public string? Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                Shown = null;
                Raise();
            }
        }
    }

    /// <summary>What <see cref="Show"/> opened last, marked on the canvas until another widget is selected.</summary>
    public IssueTarget? Shown { get; private set; }

    /// <summary>Counts the calls of <see cref="Show"/>, so the canvas moves there again when the same place is asked for twice.</summary>
    public int Showings { get; private set; }

    /// <summary>
    /// Opens what an issue is about (R7.12): selects its widget and marks its field, port, link or frame, which the canvas
    /// brings into view. The terminal, the Issues tab, Check and a refused run all come here. An advanced setting opens the
    /// Expert view, the only one that shows its field.
    /// </summary>
    /// <param name="target">The target.</param>
    public void Show(IssueTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _selected = target.WidgetId;
        if (target is { WidgetId: { } id, Property: { } propertyId } && Model.Find(id)?.Descriptor?.Properties.FirstOrDefault(property => property.Id == propertyId) is { Group: Core.Widgets.PropertyGroup.Advanced })
        {
            _view = EditorView.Expert;
        }

        Shown = target;
        Showings++;
        Raise();
    }

    /// <summary>Gets or sets the widget type being dragged from the panel, until it is dropped.</summary>
    public string? DraggedWidget { get; set; }

    /// <summary>Gets the names of the workspace's variables, API keys and stores (also in <see cref="EditorModel.Names"/>).</summary>
    public WorkspaceNames Names => Model.Names;

    /// <summary>Sets the workspace's resources once they are loaded.</summary>
    /// <param name="credentials">The credentials' names.</param>
    /// <param name="files">The project's files.</param>
    /// <param name="names">The variables', API keys' and stores' names.</param>
    public void SetResources(IReadOnlyList<string> credentials, IReadOnlyList<StoredFileDto> files, WorkspaceNames names)
    {
        Credentials = credentials;
        Files = files;
        Model.Names = names;
        Raise();
    }

    /// <summary>Sets the names widgets can refer to, as after the project's variables changed.</summary>
    /// <param name="names">The names.</param>
    public void SetNames(WorkspaceNames names)
    {
        Model.Names = names;
        Raise();
    }

    /// <summary>Sets which credentials open a database, once they are loaded.</summary>
    /// <param name="names">The database credentials' names.</param>
    public void SetDatabaseCredentials(IEnumerable<string> names)
    {
        DatabaseCredentials = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        Raise();
    }

    /// <summary>
    /// Gets the workspace's ontologies by name, for Ontology fields and health dots (R2.21); <see langword="null"/> until
    /// they are loaded.
    /// </summary>
    public IReadOnlyDictionary<string, OntologySummaryDto>? Ontologies { get; private set; }

    /// <summary>Sets the workspace's ontologies once they are loaded, or again after one is created.</summary>
    /// <param name="ontologies">The ontologies.</param>
    public void SetOntologies(IEnumerable<OntologySummaryDto> ontologies)
    {
        ArgumentNullException.ThrowIfNull(ontologies);
        Ontologies = ontologies.GroupBy(ontology => ontology.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        Model.Names = Model.Names with { Ontologies = new HashSet<string>(Ontologies.Keys, StringComparer.OrdinalIgnoreCase) };
        Raise();
    }

    /// <summary>
    /// The ontology health of a widget (spec §5.3a): for a widget with an Ontology field that names one, the dot's level
    /// and what to do next; <see langword="null"/> for others.
    /// </summary>
    /// <param name="node">The widget.</param>
    /// <returns>Its health, or <see langword="null"/>.</returns>
    public OntologyHealth? HealthOf(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var field = node.Descriptor?.Properties.FirstOrDefault(property => property.Editor == Core.Widgets.Editors.Ontology);
        if (field is null || node.ValueOf(field) is not System.Text.Json.Nodes.JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return null;
        }

        return Core.Ontology.OntologyReference.TryParse(text, out var reference)
            ? OntologyHealth.Of(reference!.Name, Ontologies)
            : null;
    }

    /// <summary>Gets the workspace's document stores by name, for a Store field's index status (R2.3).</summary>
    public IReadOnlyDictionary<string, Guid> StoreIds { get; private set; } = new Dictionary<string, Guid>();

    /// <summary>Gets the search indexes the Store fields have read, by store id, so each store is asked once per page.</summary>
    public Dictionary<Guid, SearchIndexDto> StoreIndexes { get; } = [];

    /// <summary>Sets the workspace's document stores once they are loaded.</summary>
    /// <param name="stores">The stores.</param>
    public void SetStores(IEnumerable<DocumentStoreDto> stores)
    {
        ArgumentNullException.ThrowIfNull(stores);
        StoreIds = stores.GroupBy(store => store.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Sets the project's agents, when the project loads and when one is saved.</summary>
    /// <param name="agents">The agents.</param>
    public void SetAgents(IReadOnlyList<Core.Model.AgentDefinition> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        Agents = agents;
        Raise();
    }

    /// <summary>Sets the workspace's assistants once they are loaded.</summary>
    /// <param name="assistants">The assistants' names.</param>
    public void SetAssistants(IReadOnlyList<string> assistants)
    {
        Assistants = assistants;
        Raise();
    }

    /// <summary>Sets the workspace's tools once they are loaded.</summary>
    /// <param name="tools">The tools.</param>
    public void SetTools(IReadOnlyList<ToolDto> tools)
    {
        Tools = tools;
        Raise();
    }

    private void Raise()
    {
        Revision++;
        Changed?.Invoke();
    }
}
