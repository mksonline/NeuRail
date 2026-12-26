using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Expressions;
using NeuRail.Core.Ontology;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Security;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// One run's references (DEC-031): it fills <c>$var:</c> in text and key/value properties, evaluates Expression
/// properties (R1.49) and, for properties that send their value to a server, fills <c>$api:</c> in last, after asking
/// <see cref="IWorkspaceReferences"/> for each key with its target host (R1.51). Runtime variables that Set Variable
/// and Variables write hide static ones until the run ends; of those, the project's come before the workspace's (DEC-161). Key values it fills in are
/// kept so the run can redact them from what it shows.
/// </summary>
internal sealed class RunReferences(
    IWorkspaceReferences? workspace,
    IReadOnlyList<AnalyzedWidget> widgets,
    Dictionary<(string WidgetId, string PortId), object> outputs,
    IReadOnlyDictionary<string, string> projectVariables,
    IReadOnlyList<AgentDefinition>? agents = null) : IVariableScopes
{
    private readonly IReadOnlyList<AnalyzedWidget> _widgets = widgets;
    private readonly Dictionary<(string WidgetId, string PortId), object> _outputs = outputs;
    private readonly Dictionary<string, string> _runtime = new(ReferenceNames.Comparer);
    private readonly HashSet<string> _secrets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _project = new(projectVariables, ReferenceNames.Comparer);
    private Dictionary<string, string>? _workspace;
    private (string Item, int Index, ReferenceSyntax? Reference)? _loop;

    // What variables and the item have added to the current widget's properties so far, all of them together.
    private long _filledLength;

    /// <summary>
    /// Starts one item of a frame (DEC-074): until <see cref="LeaveItem"/>, expressions read <c>item</c> and
    /// <c>index</c> and <c>round</c> (both counting from 1), and text properties have <c>{{item}}</c>, <c>{{index}}</c> and
    /// <c>{{round}}</c> filled in.
    /// </summary>
    /// <param name="item">The item as text.</param>
    /// <param name="index">The item's position, from 0.</param>
    public void EnterItem(string item, int index) => _loop = (item, index, ReferenceSyntax.FindAny(item));

    /// <summary>Ends the current item; loop values no longer exist.</summary>
    public void LeaveItem() => _loop = null;

    /// <summary>The API key values filled in so far.</summary>
    public IReadOnlyCollection<string> Secrets => _secrets;

    /// <summary>Sets a runtime variable.</summary>
    /// <exception cref="ArgumentException">The name isn't valid.</exception>
    /// <exception cref="WidgetException">The value is too long or holds a reference.</exception>
    public void SetVariable(string name, string value, VariableType type = VariableType.Text)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        if (!ReferenceNames.IsValid(name))
        {
            throw new ArgumentException($"\"{name}\" isn't a valid variable name.", nameof(name));
        }

        var most = VariableTypes.MaxLengthOf(type);
        if (value.Length > most)
        {
            throw new WidgetException(
                $"The value for {name} has {value.Length:N0} characters; a variable holds at most {most:N0}.",
                "Shorten the value, or keep the text in a step's output instead.");
        }

        if (ReferenceSyntax.FindAny(value) is { } syntax)
        {
            throw new WidgetException(
                $"The value for {name} contains {syntax.Prefix}, which a variable's value can't hold.",
                "Remove the reference from the value.");
        }

        _runtime[name] = value;
    }

    /// <inheritdoc />
    public async ValueTask<string?> FindAsync(VariableSource source, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        switch (source)
        {
            case VariableSource.Project:
                return _project.GetValueOrDefault(name);
            case VariableSource.Workspace:
                await LoadStaticAsync(cancellationToken).ConfigureAwait(false);
                return _workspace!.GetValueOrDefault(name);
            default:
                throw new ArgumentOutOfRangeException(nameof(source), source, "Only the project and the workspace keep variables.");
        }
    }

    /// <inheritdoc />
    public async ValueTask<string> FillAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!ReferenceSyntax.Variable.HasReferences(text))
        {
            return text;
        }

        await LoadStaticAsync(cancellationToken).ConfigureAwait(false);
        var filled = new StringBuilder();
        foreach (var token in ReferenceSyntax.Variable.Tokenize(text))
        {
            // Stopped while it is built: a short text can name a long variable thousands of times.
            if (filled.Length > VariableTypes.MaxLongLength)
            {
                throw new WidgetException($"With its variables filled in, the text is longer than {VariableTypes.MaxLongLength:N0} characters.", "Use fewer or shorter variables in it.");
            }

            filled.Append(token.Kind switch
            {
                ReferenceTokenKind.Text => text.Substring(token.Start, token.Length),
                ReferenceTokenKind.Reference when TryGetVariable(token.Name!, out var value) => value,
                ReferenceTokenKind.Reference => throw new WidgetException($"The variable {token.Name} has no value: it doesn't exist and nothing set it before.", MissingAdvice),
                _ => throw new WidgetException("$var: needs a variable name right after it.", "Write $var:Name."),
            });
        }

        return filled.ToString();
    }

    private const string MissingAdvice = "Add it to Variables, to the project's Configuration or to the Variables page, or set it with a Set Variable that runs earlier.";

    // An agent's stamp: what it says, and its assistant's settings (DEC-172). What it says is stamped also where no host
    // knows the workspace's settings.
    private async Task<string> StampAsync(AgentDefinition agent, CancellationToken cancellationToken)
    {
        var said = ValueHash.Of(JsonSerializer.Serialize(agent, NeuRailJsonContext.Default.AgentDefinition));
        var assistant = workspace is null || string.IsNullOrWhiteSpace(agent.Assistant)
            ? string.Empty
            : await workspace.GetSettingsStampAsync(Editors.Assistant, agent.Assistant, cancellationToken).ConfigureAwait(false);
        return $"{said}/{assistant}";
    }

    /// <summary>
    /// Stamps the assistants, credentials and ontologies the widget's properties name (see
    /// <see cref="IWorkspaceReferences.GetSettingsStampAsync"/>), for the step cache key.
    /// </summary>
    /// <param name="widget">The widget about to run.</param>
    /// <param name="properties">Its properties with variables filled in.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <param name="inputs">What its links bring: a table that comes as a pointer names its ontology, which is stamped too.</param>
    /// <returns>One <c>property=stamp</c> entry per named assistant, credential or ontology, in descriptor order.</returns>
    public async Task<IReadOnlyList<string>> StampSettingsAsync(AnalyzedWidget widget, JsonObject? properties, CancellationToken cancellationToken, IEnumerable<object>? inputs = null)
    {
        // An agent that reaches the widget by a link (DEC-173) counts as one it names: the link's value says what the
        // agent is, and this adds its assistant's settings, which the value doesn't hold.
        var stamps = new List<string>();
        foreach (var name in widget.LinkedAgents())
        {
            if (AgentDefinition.Find(agents, name) is { } linked)
            {
                stamps.Add($"agent:{linked.Name}={await StampAsync(linked, cancellationToken).ConfigureAwait(false)}");
            }
        }

        // A table that comes as a pointer (a Data Table's Source) is read by this step, under the ontology the pointer
        // names: what that ontology masks may change while its name stays, so it counts as one the widget names.
        var ontologies = (workspace is null ? null : inputs ?? [])?
            .SelectMany(value => value is IEnumerable<Core.Data.TableSource> several ? several : value is Core.Data.TableSource one ? [one] : [])
            .Select(source => source.Ontology)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        foreach (var name in ontologies)
        {
            var reference = new OntologyReference(name!).ToString();
            stamps.Add($"{reference}={await workspace!.GetSettingsStampAsync(Editors.Ontology, reference, cancellationToken).ConfigureAwait(false)}");
        }

        if (properties is null)
        {
            return stamps;
        }

        foreach (var property in widget.Descriptor.Properties)
        {
            // An agent is stamped by what it says and by its assistant (DEC-172): a step kept before either changed is made again.
            if (property.Editor == Editors.Agent
                && properties[property.Id] is JsonValue named
                && named.GetValueKind() == JsonValueKind.String
                && AgentDefinition.Find(agents, named.GetValue<string>()) is { } agent)
            {
                stamps.Add($"{property.Id}={await StampAsync(agent, cancellationToken).ConfigureAwait(false)}");
                continue;
            }

            if (workspace is not null
                && property.Editor is Editors.Assistant or Editors.Credential or Editors.Ontology
                && properties[property.Id] is JsonValue value
                && value.GetValueKind() == JsonValueKind.String
                && value.GetValue<string>() is { Length: > 0 } name)
            {
                var stamp = await workspace.GetSettingsStampAsync(property.Editor, name, cancellationToken).ConfigureAwait(false);
                stamps.Add($"{property.Id}={stamp}");
            }
        }

        return stamps;
    }

    /// <summary>
    /// Fills the name a result is shown under (R9.4): <c>$var:</c> and, inside a frame's item, <c>{{item}}</c> and
    /// <c>{{index}}</c>. A name is only shown, so what has no value stays as written and never fails the step; an API key
    /// is never filled in.
    /// </summary>
    /// <param name="name">The name, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the read of the variables.</param>
    /// <returns>The filled name, or <see langword="null"/> for none.</returns>
    public async Task<string?> FillNameAsync(string? name, CancellationToken cancellationToken)
    {
        if (name is null)
        {
            return null;
        }

        if (ReferenceSyntax.Variable.HasReferences(name))
        {
            await LoadStaticAsync(cancellationToken).ConfigureAwait(false);
            name = string.Concat(ReferenceSyntax.Variable.Tokenize(name).Select(token =>
                token.Kind == ReferenceTokenKind.Reference && TryGetVariable(token.Name!, out var value) ? ShortName(value) : name.Substring(token.Start, token.Length)));
        }

        return ShortName(_loop is { } loop ? FillLoop(name, loop with { Item = ShortName(loop.Item) }) : name);
    }

    // A name is shown on one line and kept with every run, so what fills it is cut like a name typed in full; masked
    // first, since half a secret no longer looks like one.
    private string ShortName(string text)
    {
        if (text.Length <= ResultSettings.MaxNameLength)
        {
            return text;
        }

        text = SecretText.Redact(text, Secrets);
        return text.Length <= ResultSettings.MaxNameLength ? text : StepReport.Cut(text, ResultSettings.MaxNameLength - 1);
    }

    private static string FillLoop(string text, (string Item, int Index, ReferenceSyntax? Reference) loop)
    {
        var number = (loop.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return text
            .Replace("{{index}}", number, StringComparison.Ordinal)
            .Replace("{{round}}", number, StringComparison.Ordinal)
            .Replace("{{item}}", loop.Item, StringComparison.Ordinal);
    }

    /// <summary>Fills a widget's properties in.</summary>
    /// <returns>
    /// The properties with variables and expressions filled in (for the cache key), the same with keys filled in too (to
    /// bind), whether any key was used, or the failure.
    /// </returns>
    public async Task<FillResult> FillAsync(AnalyzedWidget widget, RunInfo run, CancellationToken cancellationToken)
    {
        var source = widget.Node.Properties;
        if (source is null || source.Count == 0)
        {
            return new FillResult(source, source, false, null);
        }

        _filledLength = 0;
        var filled = (JsonObject)source.DeepClone();
        var keyed = new List<PropertyDescriptor>();
        var parameters = new List<BoundParameter>();
        foreach (var property in widget.Descriptor.Properties)
        {
            // An agent is named, never referred to (DEC-173): the checks before a run read the name as it is written, so
            // a reference filled in here would let another agent work than the one they checked.
            if (property.Editor == Editors.Agent)
            {
                continue;
            }

            var failure = filled[property.Id] switch
            {
                JsonValue value when value.GetValueKind() == JsonValueKind.String && property.ValueType == QueryText.ValueType =>
                    await FillQueryAsync(widget, property, value.GetValue<string>(), filled, parameters, cancellationToken).ConfigureAwait(false),
                JsonValue value when value.GetValueKind() == JsonValueKind.String =>
                    await FillTextAsync(widget, property, value.GetValue<string>(), filled, keyed, cancellationToken).ConfigureAwait(false),
                JsonObject pairs => await FillPairsAsync(widget, property, pairs, cancellationToken).ConfigureAwait(false),
                _ => null,
            };
            if (failure is not null)
            {
                return new FillResult(null, null, false, failure);
            }
        }

        if (keyed.Count == 0)
        {
            return new FillResult(filled, filled, false, null) { Parameters = parameters };
        }

        var withKeys = (JsonObject)filled.DeepClone();
        foreach (var property in keyed)
        {
            if (PlainHttpTarget(withKeys, property) is { } insecure)
            {
                return new FillResult(null, null, true, Fail(
                    widget,
                    property,
                    IssueCodes.ApiKeyRefused,
                    $"\"{property.Label}\" would send an API key over plain http to {insecure}, where anyone on the way could read it.",
                    "Use an https address; plain http is allowed only for this computer or a private network address."));
            }

            var host = TargetHost(withKeys, property);
            var text = withKeys[property.Id]!.GetValue<string>();
            var result = new StringBuilder();
            foreach (var token in ReferenceSyntax.ApiKey.Tokenize(text))
            {
                if (token.Kind != ReferenceTokenKind.Reference)
                {
                    result.Append(text, token.Start, token.Length);
                    continue;
                }

                var use = new ApiKeyUse(run, widget.Descriptor.TypeId, property.Id, token.Name!, host);
                var grant = workspace is null
                    ? ApiKeyGrant.Missing(token.Name!)
                    : await workspace.UseApiKeyAsync(use, cancellationToken).ConfigureAwait(false);
                if (grant.Value is null)
                {
                    return new FillResult(null, null, true, Fail(
                        widget,
                        property,
                        grant.Exists ? IssueCodes.ApiKeyRefused : IssueCodes.ApiKeyNotFound,
                        $"\"{property.Label}\": {grant.Message}",
                        grant.Recommendation));
                }

                _secrets.Add(grant.Value);
                result.Append(grant.Value);
            }

            withKeys[property.Id] = result.ToString();
        }

        return new FillResult(filled, withKeys, true, null) { Parameters = parameters };
    }

    // A query property (C4, DEC-075): each fill becomes a named parameter whose value is filled in as text is ($var:
    // first, then {{item}} and {{index}}) and bound beside the query; the query itself only ever gets @p1, @p2, ….
    private async Task<Failure?> FillQueryAsync(
        AnalyzedWidget widget, PropertyDescriptor property, string text, JsonObject filled, List<BoundParameter> parameters, CancellationToken cancellationToken)
    {
        if (ReferenceSyntax.ApiKey.HasReferences(text))
        {
            return Fail(
                widget,
                property,
                IssueCodes.ApiKeyNotAllowedHere,
                $"\"{property.Label}\" refers to an API key, but it doesn't send its value to a server.",
                "Use $api: only in a property that sends to a server, such as an Authorization header.");
        }

        var query = QueryTemplate.Parameterize(text);
        if (query.Problem is { } problem)
        {
            return Fail(widget, property, problem.Code, $"\"{property.Label}\": {problem.Message}", problem.Recommendation);
        }

        if (ReferenceSyntax.Variable.Tokenize(query.Text).Any(token => token.Kind == ReferenceTokenKind.Invalid))
        {
            return Fail(widget, property, IssueCodes.InvalidPropertyValue, $"\"{property.Label}\": $var: needs a variable name right after it.", "Write $var:Name.");
        }

        foreach (var fill in query.Fills)
        {
            var (value, failure) = await FillVariablesAsync(widget, property, fill.Template, cancellationToken).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }

            var bound = value ?? fill.Template;
            if (QueryTemplate.LoopFills.Any(loopFill => bound.Contains(loopFill, StringComparison.Ordinal)))
            {
                if (_loop is not { } loop)
                {
                    return Fail(
                        widget,
                        property,
                        IssueCodes.InvalidPropertyValue,
                        $"\"{property.Label}\" uses {{{{item}}}} or {{{{index}}}}, which only have a value inside a For Each frame.",
                        "Put the widget inside a For Each frame, or remove the fill.");
                }

                if (Fills(widget, property, ItemLength(bound, loop.Item)) is { } tooLong)
                {
                    return tooLong;
                }

                bound = bound
                    .Replace("{{index}}", (loop.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{{item}}", loop.Item, StringComparison.Ordinal);
            }

            parameters.Add(new BoundParameter(property.Id, fill.Name, fill.Template, bound));
        }

        filled[property.Id] = query.Text;
        return null;
    }

    private async Task<Failure?> FillTextAsync(
        AnalyzedWidget widget, PropertyDescriptor property, string text, JsonObject filled, List<PropertyDescriptor> keyed, CancellationToken cancellationToken)
    {
        if (property.Editor == Editors.Expression)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                var expression = Expression.Parse(text);
                await LoadStaticAsync(cancellationToken).ConfigureAwait(false);
                filled[property.Id] = ExpressionValues.ToText(expression.Evaluate(new Scope(this)));
                return null;
            }
            catch (ExpressionException exception)
            {
                return Fail(widget, property, IssueCodes.InvalidExpression, $"\"{property.Label}\": {exception.Message}", "Correct the expression in the widget.");
            }
        }

        if (ReferenceSyntax.ApiKey.HasReferences(text))
        {
            if (!property.SendsToServer)
            {
                return Fail(
                    widget,
                    property,
                    IssueCodes.ApiKeyNotAllowedHere,
                    $"\"{property.Label}\" refers to an API key, but it doesn't send its value to a server.",
                    "Use $api: only in a property that sends to a server, such as an Authorization header.");
            }

            if (ReferenceSyntax.ApiKey.Tokenize(text).Any(token => token.Kind == ReferenceTokenKind.Invalid))
            {
                return Fail(widget, property, IssueCodes.InvalidPropertyValue, $"\"{property.Label}\": $api: needs a key name right after it.", "Write $api:Name.");
            }

            keyed.Add(property);
        }

        var (value, failure) = await FillVariablesAsync(widget, property, text, cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        var (looped, refused) = FillLoopValues(widget, property, value ?? text);
        if (refused is not null)
        {
            return refused;
        }

        var final = looped ?? value;
        if (final is not null && keyed.Contains(property) && !KeyNames(final).SequenceEqual(KeyNames(text), StringComparer.Ordinal))
        {
            // A variable's or an item's value next to $api: could otherwise change which key is sent
            // (`$api:Svc{{item}}` with the item "Admin"): the keys sent are exactly those written in the widget.
            return Fail(
                widget,
                property,
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\": a variable or {{{{item}}}} next to $api: would change which API key is sent.",
                "Keep $api:Name apart from $var: and {{item}}, for example with a space between them.");
        }

        if (final is not null)
        {
            filled[property.Id] = final;
        }

        return null;
    }

    private static IEnumerable<string> KeyNames(string text) =>
        ReferenceSyntax.ApiKey.Tokenize(text).Where(token => token.Kind != ReferenceTokenKind.Text).Select(token => token.Name ?? string.Empty);

    // {{item}} and {{index}} inside a frame's item; outside one they stay as written. They fill in after $var:, so a
    // variable's value can bring in {{item}}; an item that holds a reference is refused, so data can't smuggle one in,
    // and FillTextAsync checks that the $api: names are still those written in the widget.
    private (string? Value, Failure? Failure) FillLoopValues(AnalyzedWidget widget, PropertyDescriptor property, string text)
    {
        // A helper's item is the task a lead's model wrote (DEC-145): it reaches the helper's input only, never its settings.
        if (_loop is not { } loop || widget.Frame is { CallsHelpers: true } || !text.Contains("{{", StringComparison.Ordinal))
        {
            return (null, null);
        }

        if (text.Contains("{{item}}", StringComparison.Ordinal) && loop.Reference is { } syntax)
        {
            return (null, Fail(
                widget,
                property,
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\" uses {{{{item}}}}, but item {loop.Index + 1} contains {syntax.Prefix}, which an item can't bring in.",
                "Remove the reference from the item's data, or read the item through an input instead."));
        }

        if (Fills(widget, property, ItemLength(text, loop.Item)) is { } tooLong)
        {
            return (null, tooLong);
        }

        var filled = FillLoop(text, loop);
        return (filled == text ? null : filled, null);
    }

    private async Task<Failure?> FillPairsAsync(AnalyzedWidget widget, PropertyDescriptor property, JsonObject pairs, CancellationToken cancellationToken)
    {
        foreach (var name in pairs.Select(pair => pair.Key).ToList())
        {
            if (pairs[name] is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
            {
                continue;
            }

            var text = value.GetValue<string>();
            if (ReferenceSyntax.ApiKey.HasReferences(text))
            {
                return Fail(
                    widget,
                    property,
                    IssueCodes.ApiKeyNotAllowedHere,
                    $"\"{property.Label}\" refers to an API key, but it doesn't send its value to a server.",
                    "Use $api: only in a property that sends to a server.");
            }

            var (filled, failure) = await FillVariablesAsync(widget, property, text, cancellationToken).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }

            var (looped, refused) = FillLoopValues(widget, property, filled ?? text);
            if (refused is not null)
            {
                return refused;
            }

            pairs[name] = looped ?? filled ?? text;
        }

        return null;
    }

    // The longest a widget's properties may get together by what is filled in, as long as its whole output may be by default.
    private const int MaxFilledLength = 1_000_000;

    // Counted before the text is built: a short text can name a long variable, or the item, thousands of times.
    private Failure? Fills(AnalyzedWidget widget, PropertyDescriptor property, long length)
    {
        _filledLength += length;
        return _filledLength <= MaxFilledLength ? null : Fail(
            widget,
            property,
            IssueCodes.InvalidPropertyValue,
            $"\"{property.Label}\" is too long with its variables and items filled in: a widget's settings take at most {MaxFilledLength:N0} characters of them.",
            "Use fewer or shorter variables and items in it.");
    }

    private static long ItemLength(string text, string item)
    {
        long times = 0;
        for (var at = text.IndexOf("{{item}}", StringComparison.Ordinal); at >= 0; at = text.IndexOf("{{item}}", at + 8, StringComparison.Ordinal))
        {
            times++;
        }

        return times * item.Length;
    }

    /// <summary>The text with <c>$var:</c> filled in, or <see langword="null"/> when it has no variables, or the failure.</summary>
    private async Task<(string? Value, Failure? Failure)> FillVariablesAsync(
        AnalyzedWidget widget, PropertyDescriptor property, string text, CancellationToken cancellationToken)
    {
        if (!ReferenceSyntax.Variable.HasReferences(text))
        {
            return (null, null);
        }

        await LoadStaticAsync(cancellationToken).ConfigureAwait(false);
        var result = new StringBuilder();
        foreach (var token in ReferenceSyntax.Variable.Tokenize(text))
        {
            switch (token.Kind)
            {
                case ReferenceTokenKind.Text:
                    result.Append(text, token.Start, token.Length);
                    break;
                case ReferenceTokenKind.Invalid:
                    return (null, Fail(widget, property, IssueCodes.InvalidPropertyValue, $"\"{property.Label}\": $var: needs a variable name right after it.", "Write $var:Name."));
                default:
                    if (!TryGetVariable(token.Name!, out var value))
                    {
                        return (null, Fail(
                            widget,
                            property,
                            IssueCodes.VariableNotFound,
                            $"\"{property.Label}\" uses the variable {token.Name}, which has no value: it doesn't exist and no earlier step set it.",
                            MissingAdvice));
                    }

                    if (Fills(widget, property, value.Length) is { } tooLong)
                    {
                        return (null, tooLong);
                    }

                    result.Append(value);
                    break;
            }
        }

        return (result.ToString(), null);
    }

    private bool TryGetVariable(string name, out string value)
    {
        if (_runtime.TryGetValue(name, out value!))
        {
            return true;
        }

        if (_project.TryGetValue(name, out value!) || _workspace?.TryGetValue(name, out value!) == true)
        {
            return true;
        }

        value = string.Empty;
        return false;
    }

    private async Task LoadStaticAsync(CancellationToken cancellationToken) =>
        _workspace ??= new Dictionary<string, string>(
            workspace is null ? [] : await workspace.GetVariablesAsync(cancellationToken).ConfigureAwait(false), ReferenceNames.Comparer);

    private static string? TargetHost(JsonObject properties, PropertyDescriptor property) =>
        property.TargetHostProperty is { } target
        && properties[target] is JsonValue value
        && value.GetValueKind() == JsonValueKind.String
        && Uri.TryCreate(value.GetValue<string>().Trim(), UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp)
            ? url.IdnHost.ToLowerInvariant()
            : null;

    /// <summary>The target's host when it is a plain http address outside this computer and the private networks.</summary>
    private static string? PlainHttpTarget(JsonObject properties, PropertyDescriptor property)
    {
        if (property.TargetHostProperty is not { } target
            || properties[target] is not JsonValue value
            || value.GetValueKind() != JsonValueKind.String
            || !Uri.TryCreate(value.GetValue<string>().Trim(), UriKind.Absolute, out var url)
            || url.Scheme != Uri.UriSchemeHttp)
        {
            return null;
        }

        var host = url.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            return null;
        }

        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IsLocal(address) ? null : host;
    }

    private static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return (address.GetAddressBytes()[0] & 0xFE) == 0xFC; // unique local fc00::/7
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || (bytes[0] == 172 && (bytes[1] & 0xF0) == 16) || (bytes[0] == 192 && bytes[1] == 168);
    }

    private static Failure Fail(AnalyzedWidget widget, PropertyDescriptor property, string code, string message, string? recommendation) =>
        new(property.Id, code, $"{widget.Label}: {message}", recommendation);

    /// <summary>The result of filling a widget's properties in.</summary>
    /// <param name="Filled">The properties with variables and expressions filled in; never key values.</param>
    /// <param name="Bound">The properties to bind: <paramref name="Filled"/> with keys filled in.</param>
    /// <param name="UsesKeys">Whether a key was asked for, so the step mustn't be cached.</param>
    /// <param name="Failure">Why the step can't run, or <see langword="null"/>.</param>
    public sealed record FillResult(JsonObject? Filled, JsonObject? Bound, bool UsesKeys, Failure? Failure)
    {
        /// <summary>The parameters bound to the widget's query properties (C4), in order.</summary>
        public IReadOnlyList<BoundParameter> Parameters { get; init; } = [];
    }

    /// <summary>A value bound to a parameter of a query property, never pasted into the query.</summary>
    /// <param name="PropertyId">The query property.</param>
    /// <param name="Name">The parameter's name without <c>@</c>, such as <c>p1</c>.</param>
    /// <param name="Filled">What filled it, as written, such as <c>{{item}}</c>.</param>
    /// <param name="Value">The value bound.</param>
    public sealed record BoundParameter(string PropertyId, string Name, string Filled, string Value);

    /// <summary>Why a step's properties couldn't be filled in.</summary>
    /// <param name="Property">The property that couldn't be, by id.</param>
    /// <param name="Code">The issue code.</param>
    /// <param name="Message">What is wrong, never a value.</param>
    /// <param name="Recommendation">What to do.</param>
    public sealed record Failure(string Property, string Code, string Message, string? Recommendation);

    /// <summary>What an expression reads: the run's variables and the results of steps that have run.</summary>
    private sealed class Scope(RunReferences references) : IExpressionScope
    {
        public bool TryGetVariable(string name, out object? value)
        {
            if (references.TryGetVariable(name, out var text))
            {
                value = Typed(text);
                return true;
            }

            value = null;
            return false;
        }

        public bool TryGetLoopValue(string name, out object? value)
        {
            value = (references._loop, name) switch
            {
                ({ } loop, "item") => Typed(loop.Item),
                ({ } loop, "index" or "round") => (decimal)(loop.Index + 1),
                _ => null,
            };
            return value is not null;
        }

        public bool TryGetStep(string step, string field, out object? value)
        {
            value = null;
            var widget = references._widgets.FirstOrDefault(each => string.Equals(each.Id, step, StringComparison.OrdinalIgnoreCase))
                ?? references._widgets.FirstOrDefault(each => string.Equals(each.Label, step, StringComparison.OrdinalIgnoreCase));
            var port = widget?.Outputs.FirstOrDefault(each => string.Equals(each.Id, field, StringComparison.OrdinalIgnoreCase));
            if (widget is null || port is null || !references._outputs.TryGetValue((widget.Id, port.Id), out var output))
            {
                return false;
            }

            value = output is string text ? Typed(text) : output;
            return true;
        }

        // Variables and text outputs are text; a number or yes/no reads as one, so math and conditions work on them.
        private static object Typed(string text) => Core.Variables.VariableTypes.Infer(text) switch
        {
            Core.Variables.VariableType.YesNo => bool.Parse(text.Trim()),
            Core.Variables.VariableType.Number when decimal.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) => number,
            _ => text,
        };
    }
}
