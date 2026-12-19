using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Security;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// The <see cref="IWidgetContext"/> of one widget in a run. Inputs come from the outputs of upstream widgets, in link
/// order, converted when the ports' data types differ and combined as each input's Combine setting says (R1.48); a
/// missing or <see langword="null"/> output counts as no value. Outputs are shared read-only with every widget
/// downstream (fan-out), and each must fit the output-size quota.
/// </summary>
/// <param name="widget">The widget being run.</param>
/// <param name="outputs">The output values of the run so far, by widget id and port id; the widget's outputs are added.</param>
/// <param name="dataTypes">The data types, to label published results and measure outputs.</param>
/// <param name="services">The services the widget can use.</param>
/// <param name="logger">The widget's logger.</param>
/// <param name="run">The run, workspace and widget ids.</param>
/// <param name="maxOutputCharacters">The output-size quota.</param>
/// <param name="references">The run's variables and the key values to redact from published results.</param>
internal sealed class RunWidgetContext(
    AnalyzedWidget widget,
    Dictionary<(string WidgetId, string PortId), object> outputs,
    DataTypeRegistry dataTypes,
    IServiceProvider services,
    ILogger logger,
    RunInfo run,
    int maxOutputCharacters,
    RunReferences references) : IWidgetContext
{
    private readonly List<ResultPublished> _published = [];
    private readonly List<TraceEntry> _traces = [];

    /// <inheritdoc />
    public IServiceProvider Services { get; } = services;

    /// <inheritdoc />
    public ILogger Logger { get; } = logger;

    /// <inheritdoc />
    public RunInfo Run { get; } = run;

    /// <summary>The results the widget published, in order, with text redacted.</summary>
    public IReadOnlyList<ResultPublished> Published => _published;

    // The step's trace entries (DEC-070), with the run's secrets redacted; the runner caps them per run.
    public IReadOnlyList<TraceEntry> Traces => _traces;

    public void RaiseTrace(TraceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_traces.Count >= TraceEntry.MaxPerRun)
        {
            return;
        }

        // Created again, so the limits hold whoever built the entry, then the run's secrets are redacted.
        string Mask(string text) => SecretText.Redact(text, references.Secrets);
        var limited = TraceEntry.Create(entry.Kind, entry.Message, entry.Details);
        _traces.Add(limited with
        {
            Message = Mask(limited.Message),
            Details = limited.Details?.ToDictionary(pair => pair.Key, pair => Mask(pair.Value), StringComparer.Ordinal),
        });
    }

    /// <summary>The values the widget receives, in link order, each with the link it came through, before Combine.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="outputs">The run's outputs so far.</param>
    /// <returns>The linked values that are present.</returns>
    public static List<(ResolvedLink Link, object Value)> Inputs(AnalyzedWidget widget, Dictionary<(string WidgetId, string PortId), object> outputs)
    {
        var values = new List<(ResolvedLink, object)>();
        foreach (var link in widget.Incoming)
        {
            if (outputs.TryGetValue((link.From.Id, link.FromPort.Id), out var value))
            {
                values.Add((link, link.Converter is null ? value : link.Converter.Convert(value)));
            }
        }

        return values;
    }

    /// <inheritdoc />
    /// <inheritdoc />
    public bool IsLinked(Port port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return widget.Outgoing.Any(link => link.FromPort.Id == port.Id);
    }

    public T? Get<T>(Input<T> port)
    {
        var values = GetAll(port);
        return values.Count > 0 ? values[0] : default;
    }

    /// <inheritdoc />
    public IReadOnlyList<T> GetAll<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        var linked = Linked(port.Id);
        if (linked.Count == 0)
        {
            return [];
        }

        var values = linked.Select(item => item.Value).ToList();
        IReadOnlyList<object> combined = widget.InputSettings(port.Id).Combine switch
        {
            InputCombine.Concatenate => [ValueCombiner.Join(typeof(T), values)],
            InputCombine.MergeByName => [.. linked
                .GroupBy(item => item.Name ?? string.Empty, StringComparer.Ordinal)
                .SelectMany(group => group.Key.Length == 0
                    ? group.Select(item => item.Value)
                    : [ValueCombiner.Join(typeof(T), [.. group.Select(item => item.Value)])])],
            InputCombine.Zip => ValueCombiner.Zip(typeof(T), values),
            _ => values,
        };
        return [.. combined.Cast<T>()];
    }

    /// <inheritdoc />
    public IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return [.. Linked(port.Id)
            .Where(item => item.Name is not null)
            .GroupBy(item => item.Name!, StringComparer.Ordinal)
            .Select(group => KeyValuePair.Create(group.Key, (T)ValueCombiner.Join(typeof(T), [.. group.Select(item => item.Value)])))];
    }

    /// <inheritdoc />
    /// <exception cref="WidgetException">The value is larger than the output-size quota.</exception>
    public void Set<T>(Output<T> port, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        if (value is null)
        {
            outputs.Remove((widget.Id, port.Id));
            return;
        }

        if (Size(value) is var size && size > maxOutputCharacters)
        {
            throw new WidgetException(
                $"{widget.Label} produced {size:N0} characters on \"{port.Id}\", but a step may send at most {maxOutputCharacters:N0}.",
                "Give it a smaller input, or ask whoever runs this NeuRail server to raise Flowchemy:Limits:MaxOutputCharacters.");
        }

        outputs[(widget.Id, port.Id)] = value;
    }

    /// <inheritdoc/>
    public void SetVariable(string name, string value) => references.SetVariable(name, value);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has no registered data type.</exception>
    public void Publish<T>(T value, string? title = null)
    {
        var dataType = dataTypes.Find(typeof(T))
            ?? throw new InvalidOperationException($"A {typeof(T).Name} can't be published: it has no registered data type.");
        object? shown = value switch
        {
            string text => SecretText.Redact(text, references.Secrets),
            Chart chart => Redacted(chart),
            _ => value,
        };
        _published.Add(new ResultPublished(widget.Id, title, dataType.Id, shown));
    }

    // A chart's labels and title come from data and the run's text, so a secret in them is masked like any published text.
    private Chart Redacted(Chart chart)
    {
        string Mask(string text) => SecretText.Redact(text, references.Secrets);
        var spec = chart.Spec with
        {
            Title = Mask(chart.Spec.Title),
            XLabel = Mask(chart.Spec.XLabel),
            YLabel = Mask(chart.Spec.YLabel),
            Labels = [.. chart.Spec.Labels.Select(Mask)],
            Series = [.. chart.Spec.Series.Select(series => series with { Name = Mask(series.Name) })],
        };
        return new Chart(spec, Mask(chart.Svg));
    }

    private List<(string? Name, object Value)> Linked(string portId) =>
        [.. Inputs(widget, outputs).Where(item => item.Link.ToPort.Id == portId).Select(item => (item.Link.Name, item.Value))];

    // The length of the value as text: a table's cells as their text, a chart's drawing; other values aren't measured yet.
    private static long Size(object value) => value switch
    {
        string text => text.Length,
        IEnumerable<Document> documents => documents.Sum(document => (long)document.Content.Length),
        Table table => table.Columns.Sum(column => (long)column.Name.Length) + table.Rows.Sum(row => row.Sum(cell => (long)Table.CellText(cell).Length)),
        Chart chart => chart.Svg.Length,
        _ => 0,
    };
}
