using NeuRail.Core.Catalog;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// Checks a workflow against the widget catalog and works out its run order: steps 4 and 5 of the import pipeline in
/// <c>docs/WORKFLOW_FORMAT.md</c> §4. It also repeats the structural checks a run depends on (unique widget ids, link
/// syntax, known widgets), so a workflow built in code can't break it. Issue paths are relative to the workflow, for
/// example <c>widgets[1].type</c> or <c>links[0].to</c>.
/// </summary>
internal sealed class WorkflowAnalysis
{
    private readonly IWidgetCatalog _catalog;
    private readonly List<ValidationIssue> _issues = [];
    private readonly List<AnalyzedWidget> _widgets = [];

    // Every widget id in the workflow; null for a widget whose type is unknown (FCH3001), so links to it are skipped quietly.
    private readonly Dictionary<string, AnalyzedWidget?> _widgetsById = new(StringComparer.Ordinal);

    private WorkflowAnalysis(IWidgetCatalog catalog) => _catalog = catalog;

    /// <summary>Every issue found: widgets first, then links, unlinked inputs and cycles.</summary>
    public IReadOnlyList<ValidationIssue> Issues => _issues;

    /// <summary>
    /// The widgets in run order: every widget after the widgets it takes values from, ties in workflow order. When the
    /// links form a cycle, the widgets in or after it are missing (and <see cref="Issues"/> has FCH4005).
    /// </summary>
    public IReadOnlyList<AnalyzedWidget> Order { get; private set; } = [];

    /// <summary>Checks a workflow and works out its run order.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget types the workflow may use.</param>
    /// <returns>The analysis, with a new configured widget for each node whose type is known.</returns>
    public static WorkflowAnalysis Create(WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        var analysis = new WorkflowAnalysis(catalog);
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            analysis.AddWidget(workflow.Widgets[i], i);
        }

        for (var i = 0; i < workflow.Links.Count; i++)
        {
            analysis.AddLink(workflow.Links[i], i);
        }

        analysis.CheckRequiredInputs();
        analysis.Order = analysis.SortTopologically();
        return analysis;
    }

    private void AddWidget(WidgetNode node, int index)
    {
        var path = $"widgets[{index}]";
        if (_widgetsById.ContainsKey(node.Id))
        {
            _issues.Add(ValidationIssue.Error(IssueCodes.DuplicateId, $"The id \"{node.Id}\" is used more than once.", "Rename one of them.")
                .AtPath($"{path}.id"));
            return;
        }

        if (!_catalog.TryGetDescriptor(node.Type, out var descriptor))
        {
            _widgetsById.Add(node.Id, null);
            var suggestion = Suggestions.Closest(node.Type, _catalog.Descriptors.Select(candidate => candidate.TypeId));
            var recommendation = (suggestion is null ? "Check the spelling." : $"Did you mean \"{suggestion}\"?")
                + " If it comes from a plugin, install the plugin first.";
            _issues.Add(ValidationIssue.Error(IssueCodes.UnknownWidgetType, $"Unknown widget type \"{node.Type}\".", recommendation)
                .AtPath($"{path}.type"));
            return;
        }

        var widget = _catalog.Create(node.Type);
        var binding = WidgetPropertyBinder.Bind(widget, node.Properties);

        // A value that couldn't be read keeps its default; don't also report that default as missing or out of range.
        var unreadable = binding.Where(issue => issue.Severity == IssueSeverity.Error).Select(issue => issue.Path).ToHashSet(StringComparer.Ordinal);
        _issues.AddRange(binding
            .Concat(WidgetValidator.Validate(widget).Where(issue => !unreadable.Contains(issue.Path)))
            .Select(issue => issue.AtPath(issue.Path is null ? path : $"{path}.properties.{issue.Path}")));

        _issues.AddRange(ReferenceChecks.Check(descriptor, node.Properties).Select(issue => issue.AtPath($"{path}.properties.{issue.Path}")));
        var analyzed = new AnalyzedWidget(index, node, descriptor, widget);
        _widgetsById.Add(node.Id, analyzed);
        _widgets.Add(analyzed);
    }

    private void AddLink(Link link, int index)
    {
        var path = $"links[{index}]";
        var from = Resolve(link.From, $"{path}.from", output: true);
        var to = Resolve(link.To, $"{path}.to", output: false);
        if (from is not { } source || to is not { } target)
        {
            return;
        }

        var (fromWidget, fromPort) = source;
        var (toWidget, toPort) = target;
        var dataTypes = _catalog.DataTypes;
        if (!dataTypes.CanLink(fromPort.DataType, toPort.DataType))
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.IncompatibleDataTypes,
                    $"\"{link.From}\" sends {fromPort.DataType}, but \"{link.To}\" takes {toPort.DataType}.",
                    $"Link ports of the same type, or add a widget that turns {fromPort.DataType} into {toPort.DataType}.")
                .AtPath(path));
        }
        else if (!toPort.Multiple && toWidget.Incoming.Any(existing => existing.ToPort.Id == toPort.Id))
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.TooManyLinks,
                    $"\"{link.To}\" takes a single value, but more than one link goes into it.",
                    "Remove the extra links, or use a widget that accepts several.")
                .AtPath($"{path}.to"));
        }

        var resolved = new ResolvedLink(index, fromWidget, fromPort, toWidget, toPort, dataTypes.FindConverter(fromPort.DataType, toPort.DataType), link.Name);
        fromWidget.Outgoing.Add(resolved);
        toWidget.Incoming.Add(resolved);
    }

    /// <summary>Finds the widget and port a link end names, reporting why when it can't.</summary>
    private (AnalyzedWidget Widget, PortDescriptor Port)? Resolve(string end, string path, bool output)
    {
        if (!PortAddress.TryParse(end, out var address))
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.InvalidLink,
                    $"\"{end}\" isn't in widgetId.portId form.",
                    "Write it like \"llm.prompt\": the widget id, a dot, then the port id.")
                .AtPath(path));
            return null;
        }

        if (!_widgetsById.TryGetValue(address.WidgetId, out var widget))
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.LinkToUnknownWidget,
                    $"\"{end}\" refers to widget \"{address.WidgetId}\", which isn't in this workflow.",
                    "Check the widget ids in this workflow.")
                .AtPath(path));
            return null;
        }

        if (widget is null)
        {
            return null;
        }

        var ports = output ? widget.Descriptor.Outputs : widget.Descriptor.Inputs;
        var port = ports.FirstOrDefault(candidate => candidate.Id == address.PortId);
        if (port is not null)
        {
            return (widget, port);
        }

        var otherPorts = output ? widget.Descriptor.Inputs : widget.Descriptor.Outputs;
        if (otherPorts.Any(candidate => candidate.Id == address.PortId))
        {
            var problem = output ? $"\"{end}\" is an input, so a link can't start there." : $"\"{end}\" is an output, so a link can't end there.";
            _issues.Add(ValidationIssue.Error(IssueCodes.WrongLinkDirection, problem, "Swap \"from\" and \"to\": links go from an output to an input.")
                .AtPath(path));
        }
        else
        {
            var kind = output ? "outputs" : "inputs";
            var recommendation = ports.Count == 0 ? $"It has no {kind}." : $"Its {kind}: {string.Join(", ", ports.Select(candidate => candidate.Id))}.";
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.UnknownPort,
                    $"Widget \"{address.WidgetId}\" ({widget.Descriptor.Name}) has no {(output ? "output" : "input")} \"{address.PortId}\".",
                    recommendation)
                .AtPath(path));
        }

        return null;
    }

    private void CheckRequiredInputs()
    {
        foreach (var widget in _widgets)
        {
            foreach (var input in widget.Descriptor.Inputs.Where(input => input.Required && !widget.Incoming.Any(link => link.ToPort.Id == input.Id)))
            {
                _issues.Add(ValidationIssue.Warning(
                        IssueCodes.RequiredInputNotLinked,
                        $"The input \"{input.Label}\" of widget \"{widget.Id}\" isn't linked.",
                        "Link an upstream widget to it.")
                    .AtPath($"widgets[{widget.Index}]"));
            }
        }
    }

    /// <summary>Kahn's algorithm, taking ready widgets in workflow order; reports a cycle when widgets are left over.</summary>
    private List<AnalyzedWidget> SortTopologically()
    {
        var waitingFor = _widgets.ToDictionary(widget => widget, widget => widget.Incoming.Count);
        var ready = new PriorityQueue<AnalyzedWidget, int>(_widgets.Where(widget => waitingFor[widget] == 0).Select(widget => (widget, widget.Index)));
        var order = new List<AnalyzedWidget>(_widgets.Count);
        while (ready.TryDequeue(out var widget, out _))
        {
            order.Add(widget);
            foreach (var link in widget.Outgoing)
            {
                if (--waitingFor[link.To] == 0)
                {
                    ready.Enqueue(link.To, link.To.Index);
                }
            }
        }

        if (order.Count < _widgets.Count)
        {
            ReportCycle(order);
        }

        return order;
    }

    /// <summary>
    /// Reports one cycle among the widgets the sort left over. Each of them waits for another left-over widget, so walking
    /// upstream from one must come back to a widget already visited: the loop between the two visits is a cycle.
    /// </summary>
    private void ReportCycle(List<AnalyzedWidget> ordered)
    {
        var done = ordered.ToHashSet();
        var walk = new List<AnalyzedWidget>();
        var links = new List<ResolvedLink>();
        var visited = new Dictionary<AnalyzedWidget, int>();
        var current = _widgets.First(widget => !done.Contains(widget));
        int start;
        while (!visited.TryGetValue(current, out start))
        {
            visited.Add(current, walk.Count);
            walk.Add(current);
            var upstream = current.Incoming.First(link => !done.Contains(link.From));
            links.Add(upstream);
            current = upstream.From;
        }

        // walk[start..] follows the cycle against the links' direction; reverse it, then start at the first widget in the workflow.
        var cycle = walk[start..];
        cycle.Reverse();
        var first = cycle.IndexOf(cycle.MinBy(widget => widget.Index)!);
        var route = cycle.Skip(first).Concat(cycle.Take(first + 1)).Select(widget => widget.Id);
        var firstLink = links[start..].MinBy(link => link.Index)!;
        _issues.Add(ValidationIssue.Error(IssueCodes.Cycle, $"The links form a cycle: {string.Join(" → ", route)}.", "Remove one link in the cycle.")
            .AtPath($"links[{firstLink.Index}]"));
    }
}
