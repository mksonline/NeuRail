using NeuRail.Core.Variables;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// The rows of Variables (R9.9): a name, where the value comes from, its type and the value. A row says what it replaces.
/// Renaming one keeps its links (<see cref="EditorModel.SetVariableRows"/>).
/// </summary>
public sealed partial class VariablesPropertyEditor
{
    private static readonly VariableType[] Types = [VariableType.Text, VariableType.LongText, VariableType.Number, VariableType.YesNo];

    private static readonly IReadOnlyDictionary<VariableSource, string> Sources = new Dictionary<VariableSource, string>
    {
        [VariableSource.Here] = "Typed here",
        [VariableSource.Run] = "Asked before a run",
        [VariableSource.Project] = "From the project",
        [VariableSource.Workspace] = "From the workspace",
    };

    // The rows as shown: those of the workflow, and new ones that have no name yet.
    private List<Shown> _rows = [];
    private int _revision = -1;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    private IReadOnlyList<ReferenceGroup> Groups => ReferenceGroup.ForText(Session.Names, sendsToServer: false);

    private List<Shown> Rows
    {
        get
        {
            // Something else changed the widget, such as loading another version: read it again, keeping what has no name yet.
            if (_revision != Node.Revision)
            {
                var stored = Node.Descriptor?.VariableRows(Node.Properties) ?? [];
                var unnamed = _rows.Where(row => row.Row.Name.Length == 0);
                _rows = [.. stored.Select(each => new Shown(each.Row, each.Index)), .. unnamed];
                _revision = Node.Revision;
            }

            return _rows;
        }
    }

    private static bool IsOwn(VariableRow row) => row.From is VariableSource.Here or VariableSource.Run;

    // A line break in a text would be lost in a field of one line.
    private static bool IsLong(VariableRow row) => row.Type == VariableType.LongText || row.Value?.Contains('\n', StringComparison.Ordinal) == true;

    private IEnumerable<string> SharedNames(VariableRow row)
    {
        var names = (row.From == VariableSource.Project ? Session.Names.Project : Session.Names.Variables).Order(StringComparer.OrdinalIgnoreCase);
        return row.Name.Length == 0 || names.Contains(row.Name, StringComparer.OrdinalIgnoreCase) ? names : names.Append(row.Name);
    }

    private void Add() => Rows.Add(new Shown(new VariableRow(string.Empty), null));

    private void Remove(int index)
    {
        Rows.RemoveAt(index);
        Save();
    }

    // A row keeps the name it has when its field is emptied: its links and every $var: go by it.
    private void Rename(int index, string? name)
    {
        if (name?.Trim() is { Length: > 0 } text)
        {
            Set(index, Rows[index].Row with { Name = text });
        }
    }

    private void SetSource(int index, VariableSource from)
    {
        var row = Rows[index].Row;
        Set(index, from is VariableSource.Project or VariableSource.Workspace
            ? new VariableRow(row.Name) { From = from }
            : row with { From = from, Required = from == VariableSource.Run && row.Required });
    }

    private void Set(int index, VariableRow row)
    {
        Rows[index].Row = row;
        Save();
    }

    private async Task ExpandAsync(int index)
    {
        var row = Rows[index].Row;
        if (await TextEditDialog.ShowAsync(Dialogs, $"{Node.DisplayName}: {row.Name}", row.Value ?? string.Empty) is { } text)
        {
            Set(index, row with { Value = text.Length == 0 ? null : text });
        }
    }

    // Rows without a name aren't saved; they stay here until they get one.
    private void Save()
    {
        var named = _rows.Where(row => row.Row.Name.Length > 0).ToList();
        Session.Model.SetVariableRows(Node.Id, [.. named.Select(row => (row.Was, row.Row))]);
        for (var i = 0; i < named.Count; i++)
        {
            named[i].Was = i;
        }

        _revision = Node.Revision;
    }

    private sealed class Shown(VariableRow row, int? was)
    {
        // Keeps the fields of a row together while another one is removed.
        public object Key { get; } = new();

        public VariableRow Row { get; set; } = row;

        // Its place in the workflow's list; null until it is there.
        public int? Was { get; set; } = was;
    }
}
