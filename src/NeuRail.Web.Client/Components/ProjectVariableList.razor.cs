using NeuRail.Core.Variables;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>The project's variables in its Configuration (R9.8): a name, a type and a value each. The server checks them again when they are saved.</summary>
public sealed partial class ProjectVariableList
{
    private static readonly VariableType[] Types = [VariableType.Text, VariableType.LongText, VariableType.Number, VariableType.YesNo];

    /// <summary>The variables.</summary>
    [Parameter]
    public IReadOnlyList<ProjectVariable> Variables { get; set; } = [];

    /// <summary>Raised with every change; a row with neither a name nor a value is left out.</summary>
    [Parameter]
    public EventCallback<IReadOnlyList<ProjectVariable>> VariablesChanged { get; set; }

    /// <summary>What the server found wrong, or <see langword="null"/>.</summary>
    [Parameter]
    public string? Error { get; set; }

    private List<Row> Rows { get; set; } = [];

    /// <inheritdoc />
    protected override void OnInitialized() =>
        Rows = [.. Variables.Select(variable => new Row { Name = variable.Name, Type = variable.Type, Value = variable.Value })];

    private static string? ProblemOf(Row row) => row.Name.Length == 0 && row.Value.Length == 0 ? null : row.ToVariable().Problem();

    private void Add() => Rows.Add(new Row());

    private Task RemoveAsync(Row row)
    {
        Rows.Remove(row);
        return RaiseAsync();
    }

    private Task Set(Row row, Action change)
    {
        ArgumentNullException.ThrowIfNull(row);
        change();
        return RaiseAsync();
    }

    private Task RaiseAsync() =>
        VariablesChanged.InvokeAsync([.. Rows.Where(row => row.Name.Length > 0 || row.Value.Length > 0).Select(row => row.ToVariable())]);

    private sealed class Row
    {
        public string Name { get; set; } = string.Empty;

        public VariableType Type { get; set; }

        public string Value { get; set; } = string.Empty;

        public ProjectVariable ToVariable() => new(Name.Trim(), Value) { Type = Type };
    }
}
