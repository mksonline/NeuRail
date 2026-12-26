using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Pins sample data on a widget's text and table outputs, and removes it (R3.24, DEC-091): typed text, or CSV for a
/// table. The server stores it masked; editor runs with Use pins on take it instead of running the widget.
/// </summary>
public sealed partial class PinPanel
{
    /// <summary>The longest sample, in characters (the server's limit, 256 KB).</summary>
    public const int MaxLength = 256 * 1024;

    private string? _editing;
    private string _draft = string.Empty;
    private bool _saving;

    /// <summary>Gets or sets the widget whose outputs can be pinned.</summary>
    [Parameter, EditorRequired]
    public EditorNode Node { get; set; } = default!;

    /// <summary>Gets or sets the editor session.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    // Only text and table outputs take pins (P1); an answer, such as a Hub's, is pinned as its text (DEC-173).
    private List<PortDescriptor> Ports => [.. Node.Outputs.Where(port => port.DataType == BuiltInDataTypes.Text.Id || port.DataType == BuiltInDataTypes.Answer.Id || IsTable(port))];

    private static bool IsTable(PortDescriptor port) => port.DataType == BuiltInDataTypes.Table.Id;

    private void Edit(PortDescriptor port)
    {
        _editing = port.Id;
        _draft = string.Empty;
    }

    private void Cancel() => _editing = null;

    private async Task SaveAsync(PortDescriptor port)
    {
        _saving = true;
        try
        {
            await Editor.PinAsync(Session.ProjectId, Session.WorkflowId, Node.Id, port.Id, new PinInputDto(IsTable(port) ? BuiltInDataTypes.Table.Id : BuiltInDataTypes.Text.Id, _draft), CancellationToken.None);
            _editing = null;
            await ReloadAsync();
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Errors.Values.SelectMany(messages => messages).FirstOrDefault() ?? exception.Message, Severity.Warning);
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task UnpinAsync(PortDescriptor port)
    {
        try
        {
            await Editor.UnpinAsync(Session.ProjectId, Session.WorkflowId, Node.Id, port.Id, CancellationToken.None);
            await ReloadAsync();
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }
    }

    private async Task ReloadAsync() => Session.SetPins(await Editor.GetPinsAsync(Session.ProjectId, Session.WorkflowId, CancellationToken.None));
}
