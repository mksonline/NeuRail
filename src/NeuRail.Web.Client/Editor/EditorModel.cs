using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The workflow being edited, held in the browser (ARCHITECTURE §8 Editor): widgets, links, named inputs and the
/// viewport, with the rules the canvas needs to accept or refuse a change at once. It knows nothing of the canvas
/// library, so the canvas adapter can be replaced (DEC-004). Every change raises <see cref="Changed"/> and marks the
/// model dirty until <see cref="MarkSaved"/>.
/// </summary>
public sealed partial class EditorModel
{
    /// <summary>The grid the canvas snaps positions to, in canvas pixels.</summary>
    public const double Grid = 24;

    /// <summary>The most widgets a workflow may hold in the editor.</summary>
    public const int MaxWidgets = Core.Serialization.ProjectReadOptions.DefaultMaxWidgetsPerWorkflow;

    private readonly Dictionary<string, WidgetDescriptor> _catalog;
    private readonly DataTypeRegistry _dataTypes;
    private readonly List<EditorNode> _nodes = [];
    private readonly List<EditorLink> _links = [];
    private string _id = WorkflowDocument.MainId;
    private string _name = "Main";

    /// <summary>Creates an empty model for the widgets the server offers.</summary>
    /// <param name="catalog">The descriptors from <c>GET /api/v1/widgets</c>.</param>
    /// <param name="dataTypes">The data types and converters; <see cref="DataTypeRegistry.Default"/> when omitted.</param>
    public EditorModel(IEnumerable<WidgetDescriptor> catalog, DataTypeRegistry? dataTypes = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog.ToDictionary(descriptor => descriptor.TypeId, StringComparer.Ordinal);
        _dataTypes = dataTypes ?? DataTypeRegistry.Default;
    }

    /// <summary>Returns whether an output of one data type may link to an input of another, by this model's rules.</summary>
    /// <param name="fromType">The output's data type.</param>
    /// <param name="toType">The input's data type.</param>
    /// <returns><see langword="true"/> when the link is allowed, as <see cref="CheckLink"/> checks it.</returns>
    public bool CanLink(string fromType, string toType) => _dataTypes.CanLink(fromType, toType);

    /// <summary>Raised after every change to the workflow.</summary>
    public event Action? Changed;

    /// <summary>Gets the widgets the server offers, in catalog order.</summary>
    public IReadOnlyCollection<WidgetDescriptor> Catalog => _catalog.Values;

    /// <summary>Gets the widgets on the canvas, in workflow order.</summary>
    public IReadOnlyList<EditorNode> Nodes => _nodes;

    /// <summary>Gets the links, in workflow order (which is the order an input takes their values in).</summary>
    public IReadOnlyList<EditorLink> Links => _links;

    /// <summary>Gets or sets the canvas viewport; changing it doesn't count as an unsaved change.</summary>
    public Viewport Viewport { get; set; } = new(0, 0, 1);

    /// <summary>Gets whether the workflow has changes that aren't saved.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Gets the number of changes made so far, so a save can tell whether more came while it ran.</summary>
    public int Changes { get; private set; }

    /// <summary>Loads a workflow, replacing what the model held; the result counts as saved.</summary>
    /// <param name="workflow">The workflow from the server.</param>
    /// <param name="upgraded">
    /// Whether opening upgraded widgets of older versions (R4.17): the result then counts as changed, so Save is offered
    /// and keeps the upgrade; the stored copy stays as it was until then.
    /// </param>
    public void Load(WorkflowDocument workflow, bool upgraded = false)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        _id = workflow.Id;
        _name = workflow.Name;
        _nodes.Clear();
        _links.Clear();
        _fixes.Clear();
        _heldPorts.Clear();
        _loops = null;
        foreach (var widget in workflow.Widgets)
        {
            _nodes.Add(new EditorNode(
                widget.Id,
                widget.Type,
                widget.Version,
                _catalog.GetValueOrDefault(widget.Type),
                widget.Position,
                widget.Properties?.DeepClone().AsObject(),
                widget.Inputs)
            {
                Label = widget.Label,
                Result = widget.Result,
                Collapsed = widget.Collapsed,
            });
            _nodes[^1].SetBreakpoints(widget.Breakpoints);
        }

        foreach (var link in workflow.Links)
        {
            if (PortAddress.TryParse(link.From, out var from) && PortAddress.TryParse(link.To, out var to))
            {
                _links.Add(new EditorLink(from, to, link.Name));
            }
        }

        // The card lists named inputs in their order; their values follow the links' order, so make the two agree.
        foreach (var node in _nodes)
        {
            foreach (var port in node.Inputs.Keys.ToList())
            {
                SortLinksInto(node, port);
            }
        }

        LoadFrames(workflow.Frames);
        Viewport = workflow.Viewport ?? new Viewport(0, 0, 1);
        IsDirty = upgraded;
        Changed?.Invoke();
    }

    /// <summary>Writes the workflow as the server stores it.</summary>
    /// <returns>The workflow document.</returns>
    public WorkflowDocument ToDocument() => new()
    {
        Id = _id,
        Name = _name,
        Widgets = [.. _nodes.Select(node => node.ToWidgetNode())],
        Links = [.. _links.Select(link => new Link(link.From.ToString(), link.To.ToString()) { Name = link.Name })],
        Frames = FramesToDocument(),
        Viewport = Viewport,
    };

    /// <summary>
    /// Marks the workflow as saved, so <see cref="IsDirty"/> is false until the next change, unless changes came after
    /// the saved copy was taken.
    /// </summary>
    /// <param name="changes">The <see cref="Changes"/> count when the saved copy was taken; omit for now.</param>
    public void MarkSaved(int? changes = null)
    {
        IsDirty = changes is { } taken && taken != Changes;
        Changed?.Invoke();
    }

    /// <summary>Finds a widget by id.</summary>
    /// <param name="id">The widget id.</param>
    /// <returns>The widget, or <see langword="null"/>.</returns>
    public EditorNode? Find(string id) => _nodes.Find(node => node.Id == id);

    /// <summary>Gets the links into an input port, in order.</summary>
    /// <param name="node">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <returns>The links.</returns>
    public IReadOnlyList<EditorLink> LinksInto(string node, string port) =>
        [.. _links.Where(link => link.To.WidgetId == node && link.To.PortId == port)];

    /// <summary>Adds a widget at a position snapped to the grid, with an id made from its type.</summary>
    /// <param name="typeId">A type the catalog offers.</param>
    /// <param name="x">The left edge on the canvas.</param>
    /// <param name="y">The top edge on the canvas.</param>
    /// <returns>The new widget.</returns>
    /// <exception cref="InvalidOperationException">The type is unknown or the workflow is full.</exception>
    public EditorNode AddNode(string typeId, double x, double y)
    {
        if (!_catalog.TryGetValue(typeId, out var descriptor))
        {
            throw new InvalidOperationException($"The widget type {typeId} isn't available.");
        }

        if (_nodes.Count >= MaxWidgets)
        {
            throw new InvalidOperationException($"A workflow holds at most {MaxWidgets} widgets.");
        }

        CheckFrameRoom(typeId);

        // A new widget with an assistant field starts with the project's default assistant (R1.24).
        JsonObject? properties = null;
        if (DefaultAssistant is { Length: > 0 } assistant
            && descriptor.Properties.FirstOrDefault(property => property.Editor == Editors.Assistant) is { } field)
        {
            properties = new JsonObject { [field.Id] = assistant };
        }

        var node = new EditorNode(NewId(typeId), typeId, descriptor.Version, descriptor, new Position(Snap(x), Snap(y)), properties, null);
        _nodes.Add(node);
        AddedNode(node);
        Touch(node);
        return node;
    }

    /// <summary>Moves a widget to a position snapped to the grid.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="x">The new left edge.</param>
    /// <param name="y">The new top edge.</param>
    public void MoveNode(string id, double x, double y)
    {
        if (Find(id) is not { } node || (node.X == Snap(x) && node.Y == Snap(y)))
        {
            return;
        }

        node.X = Snap(x);
        node.Y = Snap(y);
        UpdateMembership(node);
        Touch(node);
    }

    /// <summary>Removes a widget and its links.</summary>
    /// <param name="id">The widget id.</param>
    public void RemoveNode(string id)
    {
        if (Find(id) is not { } node)
        {
            return;
        }

        _nodes.Remove(node);
        RemovedNode(id);
        ForgetFixes(id);
        foreach (var link in _links.Where(link => link.From.WidgetId == id || link.To.WidgetId == id).ToList())
        {
            _links.Remove(link);
            Touch(Find(link.To.WidgetId), raise: false);
            Touch(Find(link.From.WidgetId), raise: false);
        }

        Touch(null);
    }

    /// <summary>Sets or clears a widget's label.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="label">The label; blank clears it, so the card shows the widget's name.</param>
    public void SetLabel(string id, string? label)
    {
        if (Find(id) is not { } node)
        {
            return;
        }

        var value = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        if (value == node.Label)
        {
            return;
        }

        node.Label = value;
        Touch(node);
    }

    /// <summary>Sets or clears the breakpoint before a widget (DEC-081), keeping its checkpoint breakpoints.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="on">Whether the run should pause before the widget.</param>
    public void SetBreakpointBefore(string id, bool on)
    {
        if (Find(id) is not { } node || node.BreaksBefore == on)
        {
            return;
        }

        const string before = NeuRail.Core.Widgets.WidgetBase.BreakpointBefore;
        node.SetBreakpoints(on ? node.Breakpoints.Prepend(before) : node.Breakpoints.Where(name => name != before));
        Touch(node);
    }

    /// <summary>Collapses or expands a card (R9.16).</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="collapsed">Whether the card shows only its name, ports and state.</param>
    public void SetCollapsed(string id, bool collapsed)
    {
        if (Find(id) is { } node && node.Collapsed != collapsed)
        {
            node.Collapsed = collapsed;
            Touch(node);
        }
    }

    /// <summary>Collapses or expands every card, as one change (R9.16).</summary>
    /// <param name="collapsed">Whether the cards show only their name, ports and state.</param>
    public void SetAllCollapsed(bool collapsed)
    {
        var changed = _nodes.Where(node => node.Collapsed != collapsed).ToList();
        foreach (var node in changed)
        {
            node.Collapsed = collapsed;
            Touch(node, raise: node == changed[^1]);
        }
    }

    /// <summary>Whether any widget has a breakpoint, so the editor can offer "Stop at breakpoints".</summary>
    public bool HasBreakpoints => _nodes.Any(node => node.Breakpoints.Count > 0);

    /// <summary>Sets a property's value, or removes it so the default applies.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="propertyId">The property id.</param>
    /// <param name="value">The value, or <see langword="null"/> for the default.</param>
    public void SetProperty(string id, string propertyId, JsonNode? value)
    {
        if (Write(id, propertyId, value))
        {
            ForgetFixes(id, propertyId);
            Touch(Find(id));
        }
    }

    // Sets or removes the value; false when that changes nothing. The caller touches the widget.
    private bool Write(string id, string propertyId, JsonNode? value)
    {
        if (Find(id) is not { } node)
        {
            return false;
        }

        if (value is null)
        {
            return node.Properties.Remove(propertyId);
        }

        if (node.Properties.TryGetPropertyValue(propertyId, out var current) && JsonNode.DeepEquals(current, value))
        {
            return false;
        }

        node.Properties[propertyId] = value.Parent is null ? value : value.DeepClone();
        return true;
    }

    /// <summary>
    /// Checks a link from an output port to an input port, or to one of the input's named inputs, without adding it.
    /// </summary>
    /// <param name="from">The output port.</param>
    /// <param name="to">The input port.</param>
    /// <param name="name">The named input, or <see langword="null"/>.</param>
    /// <returns><see langword="null"/> when the link is allowed; otherwise why not, with a hint.</returns>
    public string? CheckLink(PortAddress from, PortAddress to, string? name = null)
    {
        if (Find(from.WidgetId) is not { } source || Find(to.WidgetId) is not { } target)
        {
            return "That widget isn't on the canvas any more.";
        }

        var output = source.Outputs.FirstOrDefault(port => port.Id == from.PortId);
        var input = target.Descriptor?.Inputs.FirstOrDefault(port => port.Id == to.PortId);
        if (output is null || input is null)
        {
            return "Link an output (on the right of a card) to an input (on the left).";
        }

        if (source == target)
        {
            return "A widget can't feed itself. Link it to another widget.";
        }

        if (LinkRules.Types(from, output, to, input, _dataTypes) is { } misfit)
        {
            return $"{misfit.Message} {misfit.Recommendation}";
        }

        if (name is not null && (!input.Multiple || !target.NamesOf(to.PortId).Contains(name)))
        {
            return $"{target.DisplayName}'s {input.Label} has no input named {name}.";
        }

        if (_links.Exists(link => link.From == from && link.To == to && link.Name == name))
        {
            return "These ports are already linked.";
        }

        if (name is not null && _links.Exists(link => link.To == to && link.Name == name))
        {
            return $"The input {name} already has a link. Remove it first, or add another input with + input.";
        }

        if (LoopClosedBy(from, to) is { } route)
        {
            return $"This link would make a loop: {Describe(route)}. {LoopAdvice}";
        }

        return null;
    }

    /// <summary>
    /// Adds a link when <see cref="CheckLink"/> allows it. A link into an input that takes one link replaces the link
    /// it had.
    /// </summary>
    /// <param name="from">The output port.</param>
    /// <param name="to">The input port.</param>
    /// <param name="name">The named input, or <see langword="null"/>.</param>
    /// <returns><see langword="null"/> when the link was added; otherwise why not.</returns>
    public string? Connect(PortAddress from, PortAddress to, string? name = null)
    {
        if (CheckLink(from, to, name) is { } problem)
        {
            return problem;
        }

        var target = Find(to.WidgetId)!;
        if (!target.Descriptor!.Inputs.First(port => port.Id == to.PortId).Multiple)
        {
            _links.RemoveAll(link => link.To == to);
        }

        _links.Add(new EditorLink(from, to, name));
        SortLinksInto(target, to.PortId);
        Touch(Find(from.WidgetId), raise: false);
        Touch(target);
        return null;
    }

    /// <summary>
    /// Gets the first input of a widget type that an output can link to, for a widget added from a link dropped on
    /// the canvas.
    /// </summary>
    /// <param name="descriptor">The widget type.</param>
    /// <param name="dataType">The output's data type.</param>
    /// <returns>The input, or <see langword="null"/> when none takes that type.</returns>
    public PortDescriptor? InputTaking(WidgetDescriptor descriptor, string dataType) =>
        descriptor.Inputs.FirstOrDefault(port => _dataTypes.CanLink(dataType, port.DataType));

    /// <summary>Gets the widget types with an input that an output can link to, in catalog order.</summary>
    /// <param name="from">The output port.</param>
    /// <returns>The widget types; empty when the output is unknown.</returns>
    public IReadOnlyList<WidgetDescriptor> WidgetsTaking(PortAddress from) =>
        OutputOf(from) is { } output ? [.. _catalog.Values.Where(widget => InputTaking(widget, output.DataType) is not null)] : [];

    /// <summary>
    /// Adds a widget and links an output to its first input that takes it, as when a link is dropped on the empty
    /// canvas and a widget is picked for it.
    /// </summary>
    /// <param name="typeId">A type the catalog offers.</param>
    /// <param name="x">The left edge on the canvas.</param>
    /// <param name="y">The top edge on the canvas.</param>
    /// <param name="from">The output port to link.</param>
    /// <returns>The new widget.</returns>
    /// <exception cref="InvalidOperationException">The type is unknown, the workflow is full, or no input takes the output.</exception>
    public EditorNode AddLinked(string typeId, double x, double y, PortAddress from)
    {
        var output = OutputOf(from) ?? throw new InvalidOperationException("That widget isn't on the canvas any more.");
        var input = (_catalog.TryGetValue(typeId, out var descriptor) ? InputTaking(descriptor, output.DataType) : null)
            ?? throw new InvalidOperationException($"The widget type {typeId} has no input that takes {output.DataType}.");
        var node = AddNode(typeId, x, y);
        _ = Connect(from, new PortAddress(node.Id, input.Id));
        return node;
    }

    /// <summary>Removes a link.</summary>
    /// <param name="link">The link.</param>
    public void RemoveLink(EditorLink link)
    {
        if (!_links.Remove(link))
        {
            return;
        }

        Touch(Find(link.From.WidgetId), raise: false);
        Touch(Find(link.To.WidgetId));
    }

    /// <summary>Adds a named input ("+ input") to an input that takes several links.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <param name="name">The name: a lowercase letter, then letters and digits (at most 64).</param>
    /// <returns><see langword="null"/> when added; otherwise why not.</returns>
    public string? AddNamedInput(string id, string port, string name)
    {
        if (Find(id) is not { } node || node.Descriptor?.Inputs.FirstOrDefault(input => input.Id == port) is not { Multiple: true })
        {
            return "Only an input that takes several links can have named inputs.";
        }

        if (!InputName().IsMatch(name ?? string.Empty))
        {
            return "Start with a lowercase letter, then use letters and digits only (at most 64), for example tone.";
        }

        var names = node.NamesOf(port);
        if (names.Contains(name!))
        {
            return $"{name} is already an input here.";
        }

        node.SetInput(port, node.InputOf(port) with { Names = [.. names, name!] });
        Touch(node);
        return null;
    }

    /// <summary>Removes a named input and its link.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <param name="name">The name.</param>
    public void RemoveNamedInput(string id, string port, string name)
    {
        if (Find(id) is not { } node || !node.NamesOf(port).Contains(name))
        {
            return;
        }

        node.SetInput(port, node.InputOf(port) with { Names = [.. node.NamesOf(port).Where(each => each != name)] });
        foreach (var link in _links.Where(link => link.To.WidgetId == id && link.To.PortId == port && link.Name == name).ToList())
        {
            _links.Remove(link);
            Touch(Find(link.From.WidgetId), raise: false);
        }

        Touch(node);
    }

    /// <summary>
    /// Moves one of an input's entries (a named input, or an unnamed link) to another place in its order, as dragging on
    /// the card does. The links into the input follow, so their values arrive in the order the card shows.
    /// </summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <param name="from">The entry's place in <see cref="EntriesOf"/>.</param>
    /// <param name="to">Its new place.</param>
    public void MoveEntry(string id, string port, int from, int to)
    {
        if (Find(id) is not { } node)
        {
            return;
        }

        var entries = EntriesOf(id, port).ToList();
        if (from < 0 || from >= entries.Count || to < 0 || to >= entries.Count || from == to)
        {
            return;
        }

        var moved = entries[from];
        entries.RemoveAt(from);
        entries.Insert(to, moved);
        node.SetInput(port, node.InputOf(port) with { Names = [.. entries.Where(entry => entry.Name is not null).Select(entry => entry.Name!)] });

        // Named entries keep their names' order; unnamed links take the places of their entries.
        var slots = _links.Select((link, index) => (link, index)).Where(pair => pair.link.To.WidgetId == id && pair.link.To.PortId == port).Select(pair => pair.index).ToList();
        var ordered = entries.SelectMany(entry => entry.Link is { } link ? [link] : LinksInto(id, port).Where(link => link.Name == entry.Name)).ToList();
        for (var i = 0; i < slots.Count; i++)
        {
            _links[slots[i]] = ordered[i];
        }

        Touch(node);
    }

    /// <summary>
    /// Gets what an input shows on the card, in order: each named input (with its link, if any), then each unnamed link.
    /// </summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <returns>The entries.</returns>
    public IReadOnlyList<InputEntry> EntriesOf(string id, string port)
    {
        var node = Find(id);
        var links = LinksInto(id, port);
        var named = (node?.NamesOf(port) ?? []).Select(name => new InputEntry(name, links.FirstOrDefault(link => link.Name == name)));
        var unnamed = links.Where(link => link.Name is null).Select(link => new InputEntry(null, link));
        return [.. named, .. unnamed];
    }

    /// <summary>Sets how an input combines its links (DEC-045).</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <param name="combine">The choice; <see langword="null"/> for the default, a list.</param>
    public void SetCombine(string id, string port, InputCombine? combine)
    {
        if (Find(id) is { } node && node.InputOf(port).Combine != combine)
        {
            node.SetInput(port, node.InputOf(port) with { Combine = combine == InputCombine.List ? null : combine });
            Touch(node);
        }
    }

    /// <summary>Sets what an input does when one of its sources fails (DEC-045).</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The input port id.</param>
    /// <param name="failure">The choice; <see langword="null"/> for the default, wait.</param>
    public void SetIfSourceFails(string id, string port, SourceFailure? failure)
    {
        if (Find(id) is { } node && node.InputOf(port).IfSourceFails != failure)
        {
            node.SetInput(port, node.InputOf(port) with { IfSourceFails = failure == SourceFailure.Wait ? null : failure });
            Touch(node);
        }
    }

    private PortDescriptor? OutputOf(PortAddress from) =>
        Find(from.WidgetId)?.Outputs.FirstOrDefault(port => port.Id == from.PortId);

    /// <summary>Snaps a canvas coordinate to the grid.</summary>
    /// <param name="value">The coordinate.</param>
    /// <returns>The nearest grid line.</returns>
    public static double Snap(double value) => Math.Round(value / Grid) * Grid;

    [GeneratedRegex(@"^[a-z][A-Za-z0-9]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex InputName();

    private string NewId(string typeId)
    {
        var stem = typeId[(typeId.LastIndexOf('.') + 1)..].ToLowerInvariant();
        stem = new string([.. stem.Where(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')]);
        stem = stem.Length is 0 or > 56 ? "widget" : stem;
        if (Find(stem) is null)
        {
            return stem;
        }

        for (var i = 2; ; i++)
        {
            var id = $"{stem}-{i}";
            if (Find(id) is null)
            {
                return id;
            }
        }
    }

    // Puts the links into one input in card order: named inputs in their order, then unnamed links as they were.
    private void SortLinksInto(EditorNode node, string port)
    {
        var names = node.NamesOf(port);
        if (names.Count == 0)
        {
            return;
        }

        var slots = _links.Select((link, index) => (link, index)).Where(pair => pair.link.To.WidgetId == node.Id && pair.link.To.PortId == port).ToList();
        var ordered = slots
            .Select((pair, position) => (pair.link, rank: pair.link.Name is { } name && names.Contains(name) ? names.ToList().IndexOf(name) : names.Count + position))
            .OrderBy(pair => pair.rank)
            .Select(pair => pair.link)
            .ToList();
        for (var i = 0; i < slots.Count; i++)
        {
            _links[slots[i].index] = ordered[i];
        }
    }

    private EditorNode? Touch(EditorNode? node, bool raise = true)
    {
        if (node is not null)
        {
            node.Revision++;
        }

        IsDirty = true;
        Changes++;
        if (raise)
        {
            Changed?.Invoke();
        }

        return node;
    }
}

/// <summary>A link on the canvas.</summary>
/// <param name="From">The output port.</param>
/// <param name="To">The input port.</param>
/// <param name="Name">The named input it feeds, or <see langword="null"/>.</param>
public sealed record EditorLink(PortAddress From, PortAddress To, string? Name)
{
    /// <summary>Gets a key unique among the workflow's links, for rendering.</summary>
    public string Key => Name is null ? $"{From}>{To}" : $"{From}>{To}#{Name}";
}

/// <summary>One row of an input on the card: a named input with its link, or an unnamed link.</summary>
/// <param name="Name">The named input, or <see langword="null"/> for an unnamed link.</param>
/// <param name="Link">The link, or <see langword="null"/> for a named input nothing feeds yet.</param>
public sealed record InputEntry(string? Name, EditorLink? Link);
