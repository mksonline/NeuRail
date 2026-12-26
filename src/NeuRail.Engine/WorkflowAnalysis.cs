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
    private readonly List<FrameInfo> _frames = [];

    // Every widget id in the workflow; null for a widget whose type is unknown (FCH3001), so links to it are skipped quietly.
    private readonly Dictionary<string, AnalyzedWidget?> _widgetsById = new(StringComparer.Ordinal);

    private WorkflowAnalysis(IWidgetCatalog catalog) => _catalog = catalog;

    /// <summary>Every issue found: widgets first, then links, frames, unlinked inputs and cycles.</summary>
    public IReadOnlyList<ValidationIssue> Issues => _issues;

    /// <summary>
    /// The widgets in run order: every widget after the widgets it takes values from, ties in workflow order, except that
    /// widgets with no inputs that set run variables (Start) come first. A frame counts as one block, its owner
    /// (DEC-074): the widgets inside a frame aren't listed here but in its <see cref="FrameInfo.Order"/>. When the links
    /// form a cycle, the widgets in or after it are missing (and <see cref="Issues"/> has FCH4005).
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

        analysis.AddFrames(workflow.Frames);
        analysis.CheckRunInputs();
        analysis.CheckRequiredInputs();
        analysis.CheckPlaceholders();
        analysis.Order = analysis.SortTopologically();
        foreach (var frame in analysis._frames)
        {
            frame.Order = SortFrame(frame);
        }

        analysis.CheckLoops();
        for (var i = 0; i < analysis._issues.Count; i++)
        {
            analysis._issues[i] = analysis._issues[i].In(workflow);
        }

        return analysis;
    }

    // A {name} in a widget's text that no named input fills stays as written (R9.6): only the links say which do.
    private void CheckPlaceholders()
    {
        foreach (var widget in _widgets)
        {
            if (widget.Widget is not IPlaceholderWidget text)
            {
                continue;
            }

            var filled = widget.Incoming.Where(link => link.ToPort.Id == text.PlaceholderInput.Id).Select(link => link.Name).ToHashSet(StringComparer.Ordinal);
            _issues.AddRange(text.Placeholders.Where(name => !filled.Contains(name)).Select(name => ValidationIssue.Warning(
                    IssueCodes.PlaceholderWithoutValue,
                    $"The placeholder {{{name}}} has no value.",
                    $"Add an input named {name} and link it, write the value in the text, or use $var:{name} for a variable.")
                .AtPath($"widgets[{widget.Index}].properties.{text.PlaceholderProperty}")));
        }
    }

    // The rule the canvas marks loops by (R7.13): one outside the frames and one inside each, at the first link of each.
    private void CheckLoops()
    {
        var links = _widgets.SelectMany(widget => widget.Incoming).OrderBy(link => link.Index).ToList();
        var loops = new WorkflowLoops(_widgets.Select(widget => widget.Id), links.Select(link => (link.From.Id, link.To.Id)), _frames.Select(frame => (frame.Owner.Id, frame.Members.Select(member => member.Id))));
        foreach (var loop in loops.First())
        {
            _issues.Add(LoopIssue.Of(loop.Widgets.Append(loop.Widgets[0]).Select(id => _widgetsById[id]!.Label)).AtPath($"links[{loop.Links.Min(index => links[index].Index)}]"));
        }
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
            _issues.Add(UnknownWidget.Issue(node.Type, _catalog.Descriptors.Select(candidate => candidate.TypeId))
                .AtPath($"{path}.type"));
            return;
        }

        if (node.Version > descriptor.Version)
        {
            // Never silent (R4.17): what the newer version added is unknown here, and is reported property by property.
            _issues.Add(NewerVersion.Issue(node.Id, node.Version, descriptor).AtPath(path));
        }

        var widget = _catalog.Create(node.Type);
        _issues.AddRange(PropertyCheck.Bind(widget, descriptor, node.Properties)
            .Select(issue => issue.AtPath(issue.Path is null ? path : $"{path}.properties.{issue.Path}")));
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
        var (fromEnd, toEnd) = (new PortAddress(fromWidget.Id, fromPort.Id), new PortAddress(toWidget.Id, toPort.Id));
        if (LinkRules.Types(fromEnd, fromPort, toEnd, toPort, dataTypes, link.Name) is { } misfit)
        {
            _issues.Add(misfit.AtPath(path));
        }
        else if (!toPort.Multiple && toWidget.Incoming.Any(existing => existing.ToPort.Id == toPort.Id))
        {
            _issues.Add(LinkRules.TooMany(toEnd, link).AtPath($"{path}.to"));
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

        var ports = output ? widget.Outputs : widget.Descriptor.Inputs;
        var port = ports.FirstOrDefault(candidate => candidate.Id == address.PortId);
        if (port is not null)
        {
            return (widget, port);
        }

        var otherPorts = output ? widget.Descriptor.Inputs : widget.Outputs;
        if (otherPorts.Any(candidate => candidate.Id == address.PortId))
        {
            var problem = output ? $"\"{end}\" is an input, so a link can't start there." : $"\"{end}\" is an output, so a link can't end there.";
            _issues.Add(ValidationIssue.Error(IssueCodes.WrongLinkDirection, problem, "Swap \"from\" and \"to\": links go from an output to an input.")
                .AtPath(path));
        }
        else
        {
            var kind = output ? "outputs" : "inputs";
            var recommendation = ports.Count == 0 ? $"It has no {kind}." : $"Its {kind}: {string.Join(", ", ports.Take(MaxPortsNamed).Select(candidate => candidate.Id))}{(ports.Count > MaxPortsNamed ? $" and {ports.Count - MaxPortsNamed} more" : string.Empty)}.";
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.UnknownPort,
                    $"Widget \"{address.WidgetId}\" ({widget.Descriptor.Name}) has no {(output ? "output" : "input")} \"{address.PortId}\".",
                    recommendation)
                .AtPath(path));
        }

        return null;
    }

    // Each link to a port that isn't there says which ones are.
    private const int MaxPortsNamed = 20;

    /// <summary>Finds each frame's owner and members (DEC-074), then checks that the links fit the frames.</summary>
    private void AddFrames(IReadOnlyList<Frame>? frames)
    {
        for (var i = 0; frames is not null && i < frames.Count; i++)
        {
            var frame = frames[i];
            var path = $"frames[{i}]";
            if (!_widgetsById.TryGetValue(frame.Owner, out var owner))
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.FrameWidgetUnknown,
                        $"The frame \"{frame.Id}\" belongs to widget \"{frame.Owner}\", which isn't in this workflow.",
                        "Check the widget ids in this workflow, or remove the frame.")
                    .AtPath($"{path}.owner"));
                continue;
            }

            if (owner is null)
            {
                continue;
            }

            if (owner.Widget is not IFrameWidget contract)
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.InvalidFrame,
                        $"Widget \"{owner.Id}\" ({owner.Descriptor.Name}) can't run a frame.",
                        "Give the frame to a For Each, or remove the frame.")
                    .AtPath($"{path}.owner"));
                continue;
            }

            if (owner.OwnedFrame is not null)
            {
                _issues.Add(ValidationIssue.Error(IssueCodes.FrameOverlap, $"Widget \"{owner.Id}\" owns two frames.", "Remove one of the frames.").AtPath($"{path}.owner"));
                continue;
            }

            var info = new FrameInfo(frame, owner, contract) { Index = i };
            owner.OwnedFrame = info;
            _frames.Add(info);
            for (var j = 0; j < frame.Widgets.Count; j++)
            {
                if (!_widgetsById.TryGetValue(frame.Widgets[j], out var member))
                {
                    _issues.Add(ValidationIssue.Error(
                            IssueCodes.FrameWidgetUnknown,
                            $"The frame \"{frame.Id}\" holds widget \"{frame.Widgets[j]}\", which isn't in this workflow.",
                            "Check the widget ids in this workflow.")
                        .AtPath($"{path}.widgets[{j}]"));
                }
                else if (member is not null && (member == owner || member.Frame is not null))
                {
                    _issues.Add(ValidationIssue.Error(
                            IssueCodes.FrameOverlap,
                            $"Widget \"{member.Id}\" is in two frames, or inside its own.",
                            "Keep each widget in one frame, outside the frame it owns.")
                        .AtPath($"{path}.widgets[{j}]"));
                }
                else if (member is not null)
                {
                    member.Frame = info;
                    info.Members.Add(member);
                }
            }

            info.Members.Sort((a, b) => a.Index.CompareTo(b.Index));
        }

        // Frames don't nest: a frame whose owner sits inside another frame is dropped, so the run order stays sound.
        foreach (var nested in _frames.Where(frame => frame.Owner.Frame is not null).ToList())
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.FrameOverlap,
                    $"Widget \"{nested.Owner.Id}\" owns a frame but sits inside the frame \"{nested.Owner.Frame!.Id}\"; frames don't nest.",
                    "Move it out of the outer frame, or remove one of the frames.")
                .AtPath($"frames[{nested.Index}].owner"));
            nested.Owner.OwnedFrame = null;
            nested.Members.ForEach(member => member.Frame = null);
            _frames.Remove(nested);
        }

        foreach (var frame in _frames.Where(frame => frame.CallsHelpers))
        {
            CheckHelpers(frame);
        }

        foreach (var link in _widgets.SelectMany(widget => widget.Incoming).OrderBy(link => link.Index))
        {
            if (FrameLinkProblem(link) is { } problem)
            {
                _issues.Add(ValidationIssue.Error(IssueCodes.InvalidFrame, problem.Message, problem.Recommendation).AtPath($"links[{link.Index}]"));
            }
        }
    }

    // A frame whose owner calls its helpers (DEC-145): each member can be called, and has its own way in and out.
    private void CheckHelpers(FrameInfo frame)
    {
        var owner = frame.Owner;
        var (task, answer) = (frame.Contract.ItemOutput.Id, frame.Contract.ResultInput.Id);
        if (frame.Members.Count is 0 or > ICallingFrameWidget.MaxHelpers)
        {
            _issues.Add(ValidationIssue.Error(
                    IssueCodes.InvalidFrame,
                    frame.Members.Count == 0 ? $"{owner.Label} has no helper in its frame." : $"{owner.Label} has {frame.Members.Count} helpers, but a frame holds at most {ICallingFrameWidget.MaxHelpers}.",
                    frame.Members.Count == 0 ? "Drop a helper, such as a Hub with an Agent card linked to it, into its frame." : "Take some of them out of the frame.")
                .AtPath($"widgets[{owner.Index}]"));
        }

        foreach (var member in frame.Members)
        {
            var path = $"widgets[{member.Index}]";
            if (member.Widget is not IFrameHelperWidget helper)
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.InvalidFrame,
                        $"{member.Label} can't be a helper of {owner.Label}.",
                        "Move it out of the frame. From there it can still link into a helper. Only a widget made for it, such as a Hub, can be a helper.")
                    .AtPath(path));
                continue;
            }

            // The task goes to the helper's required input; a helper with none, such as a Hub, takes it where it is linked.
            var anyInput = !member.Descriptor.Inputs.Any(port => port.Required);
            var takes = member.Incoming.Any(link => link.From == owner && link.FromPort.Id == task && (link.ToPort.Required || anyInput));
            var gives = member.Outgoing.Any(link => link.To == owner && link.ToPort.Id == answer);
            if (!takes || !gives)
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.InvalidFrame,
                        $"{member.Label} {(takes ? "can't give its answer to" : "gets no task from")} {owner.Label}.",
                        takes ? $"Link its answer to {owner.Label}'s {answer} input." : $"Link {owner.Label}'s {task} output to it.")
                    .AtPath(path));
            }

            // A helper that names an agent of the project, or has one linked as a Hub has (DEC-173), is for what its
            // agent is for, which the host checks with the project's agents at hand (DEC-172).
            if (string.IsNullOrWhiteSpace(helper.Purpose) && !member.Descriptor.NamedAgents(member.Node.Properties).Any() && member.LinkedAgents().Count == 0)
            {
                var property = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(nameof(IFrameHelperWidget.Purpose));
                _issues.Add(ValidationIssue.Warning(
                        IssueCodes.InvalidFrame,
                        $"{owner.Label} doesn't know what {member.Label} is for: it sees only the name.",
                        "Say what it is for, and what to ask it.")
                    .AtPath(member.Descriptor.Properties.Any(each => each.Id == property) ? $"{path}.properties.{property}" : path));
            }
        }
    }

    // Widgets inside a frame may read widgets outside it; widgets outside reach the frame's work only through its owner.
    private static (string Message, string Recommendation)? FrameLinkProblem(ResolvedLink link)
    {
        var from = link.From.Frame;
        var to = link.To.Frame;
        if (from is { CallsHelpers: true } && from == to)
        {
            return ($"\"{link.From.Id}\" links to \"{link.To.Id}\", but helpers work one at a time and only for {from.Owner.Label}.",
                $"Remove the link. {from.Owner.Label} can pass on what one of them found.");
        }

        if (from is not null && from != to && link.To != from.Owner)
        {
            return ($"\"{link.From.Id}\" is inside the frame of \"{from.Owner.Id}\", but links to \"{link.To.Id}\" outside it.",
                $"Link the frame's last widget to {from.Owner.Label}'s {from.Contract.ResultInput.Id} input, and take the results from {from.Owner.Label}.");
        }

        if (from is not null && link.To == from.Owner && link.ToPort.Id != from.Contract.ResultInput.Id)
        {
            return ($"\"{link.From.Id}\" is inside the frame of \"{from.Owner.Id}\", so it can link back only to the {from.Contract.ResultInput.Id} input.",
                $"Link it to {from.Owner.Label}'s {from.Contract.ResultInput.Id} input.");
        }

        if (link.From.OwnedFrame is { } owned && link.FromPort.Id == owned.Contract.ItemOutput.Id && to != owned)
        {
            return ($"{link.From.Label}'s {link.FromPort.Id} goes only to widgets inside its frame, not to \"{link.To.Id}\".",
                "Move the widget into the frame, or link it to the results instead.");
        }

        if (link.To.OwnedFrame is { } target && link.ToPort.Id == target.Contract.ResultInput.Id && from != target)
        {
            return ($"Only a widget inside {link.To.Label}'s frame can link to its {link.ToPort.Id} input; \"{link.From.Id}\" is outside it.",
                "Move the widget into the frame, or link it to another input.");
        }

        return null;
    }

    // Widgets that start a flow (no inputs, set run variables: Variables) mustn't set the same one twice (FCH2010).
    private void CheckRunInputs()
    {
        var seen = new Dictionary<string, AnalyzedWidget>(Core.References.ReferenceNames.Comparer);
        foreach (var widget in _widgets.Where(widget => IsStarter(widget)))
        {
            foreach (var name in widget.Descriptor.VariableNames(widget.Node.Properties))
            {
                if (!seen.TryAdd(name, widget) && seen[name] != widget)
                {
                    _issues.Add(ValidationIssue.Error(
                            IssueCodes.DuplicateRunInput,
                            $"\"{seen[name].Id}\" and \"{widget.Id}\" both set the variable \"{name}\" when the run starts.",
                            "Rename one of them, or keep the variable in one Variables widget.")
                        .AtPath($"widgets[{widget.Index}].properties.{widget.Descriptor.VariablesProperty}"));
                }
            }
        }
    }

    private static bool IsStarter(AnalyzedWidget widget) => widget.Descriptor.IsStarter;

    private void CheckRequiredInputs()
    {
        foreach (var widget in _widgets)
        {
            // A warning on import; a run and Check make it an error.
            _issues.AddRange(LinkRules.Unlinked(widget.Id, widget.Descriptor, input => widget.Incoming.Any(link => link.ToPort.Id == input), IssueSeverity.Warning)
                .Select(issue => issue.AtPath($"widgets[{widget.Index}]")));
        }
    }

    /// <summary>
    /// Kahn's algorithm over the outer blocks (a widget outside every frame, a frame's owner standing for its whole frame),
    /// taking ready blocks in workflow order with Start-like widgets first; blocks on a loop, or after one, are left out.
    /// </summary>
    private List<AnalyzedWidget> SortTopologically()
    {
        var units = _widgets.Where(widget => widget.Frame is null).ToList();
        var waitingFor = units.ToDictionary(widget => widget, widget => widget.OuterIncoming.Count());
        var ready = new PriorityQueue<AnalyzedWidget, int>(units.Where(widget => waitingFor[widget] == 0).Select(widget => (widget, Priority(widget))));
        var order = new List<AnalyzedWidget>(units.Count);
        while (ready.TryDequeue(out var widget, out _))
        {
            order.Add(widget);
            var outgoing = widget.OwnedFrame is { } frame ? widget.Outgoing.Concat(frame.Members.SelectMany(member => member.Outgoing)) : widget.Outgoing;
            foreach (var link in outgoing)
            {
                var target = Unit(link.To);
                if (target.OwnedFrame is { } inner && inner.IsInner(link))
                {
                    continue;
                }

                if (--waitingFor[target] == 0)
                {
                    ready.Enqueue(target, Priority(target));
                }
            }
        }

        return order;
    }

    private static AnalyzedWidget Unit(AnalyzedWidget widget) => widget.Frame?.Owner ?? widget;

    // A widget with no inputs that sets run variables, like Start, runs before the rest, so $var: finds its values.
    private static int Priority(AnalyzedWidget widget) =>
        IsStarter(widget) ? widget.Index - (1 << 20) : widget.Index;

    /// <summary>The run order of a frame's members for one item: each after the members it takes values from.</summary>
    private static List<AnalyzedWidget> SortFrame(FrameInfo frame)
    {
        var waitingFor = frame.Members.ToDictionary(member => member, member => member.Incoming.Count(link => frame.Contains(link.From)));
        var ready = new PriorityQueue<AnalyzedWidget, int>(frame.Members.Where(member => waitingFor[member] == 0).Select(member => (member, member.Index)));
        var order = new List<AnalyzedWidget>(frame.Members.Count);
        while (ready.TryDequeue(out var member, out _))
        {
            order.Add(member);
            foreach (var link in member.Outgoing.Where(link => frame.Contains(link.To)))
            {
                if (--waitingFor[link.To] == 0)
                {
                    ready.Enqueue(link.To, link.To.Index);
                }
            }
        }

        return order;
    }
}
