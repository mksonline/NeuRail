using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Adds, edits or shows a tool (R1.37): its name, language, time limit, script, declared inputs and outputs, the API
/// keys it gets as environment variables, whether it may use the network and whether it only reads. The administrator saves it and runs the
/// saved tool with sample input (Test run); anyone else reads it. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class ToolDialog : ApiPageBase
{
    /// <summary>The tool to edit or show, or <see langword="null"/> to add one.</summary>
    [Parameter]
    public ToolDto? Existing { get; set; }

    /// <summary>Whether tools can run here and whether the caller is the administrator.</summary>
    [Parameter]
    public ToolsStatusDto Status { get; set; } = default!;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private bool CanEdit => Status.IsAdministrator;

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private ToolLanguage Language { get; set; } = ToolLanguage.Python;

    private int TimeoutSeconds { get; set; } = 30;

    private string Script { get; set; } = string.Empty;

    private string InputsText { get; set; } = string.Empty;

    private string OutputsText { get; set; } = string.Empty;

    private string EnvironmentText { get; set; } = string.Empty;

    private bool AllowNetwork { get; set; }

    private bool OnlyReads { get; set; }

    private bool Saved { get; set; }

    private Dictionary<string, string> SampleInputs { get; } = [];

    private ToolTestResultDto? TestResult { get; set; }

    // Test run runs the saved tool, so it waits until the form matches what was saved.
    private bool Changed => Existing is not null && !Matches(Existing);

    private string ScriptHelp => Language == ToolLanguage.Python
        ? "Read the inputs with json.load(sys.stdin); print the output. Runs with python -I in an empty working folder."
        : "Read the inputs with $in = [Console]::In.ReadToEnd() | ConvertFrom-Json; write the output. Runs with pwsh -NoProfile in an empty working folder.";

    private string InterpreterNote => (Language == ToolLanguage.Python ? Status.Python : Status.PowerShell) is { } version
        ? $"This server has {(Language == ToolLanguage.Python ? "Python" : "PowerShell")} {version}."
        : $"This server doesn't have {(Language == ToolLanguage.Python ? "Python 3" : "PowerShell 7")}: the tool can be saved but won't run until it is installed.";

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="existing">The tool to edit or show, or <see langword="null"/> to add one.</param>
    /// <param name="status">Whether tools can run here and whether the caller is the administrator.</param>
    /// <returns>The saved tool, or <see langword="null"/> when nothing was saved.</returns>
    public static async Task<ToolDto?> ShowAsync(IDialogService dialogs, string title, ToolDto? existing, ToolsStatusDto status)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<ToolDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.Status, status },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<ToolDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: ToolDto saved } ? saved : null;
    }

    /// <summary>Reads "name" or "name: description" lines.</summary>
    /// <param name="text">The lines.</param>
    /// <returns>The ports.</returns>
    public static IReadOnlyList<ToolPortDto> ParsePorts(string text) =>
        [.. (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            return colon < 0
                ? new ToolPortDto(line)
                : new ToolPortDto(line[..colon].Trim(), line[(colon + 1)..].Trim() is { Length: > 0 } description ? description : null);
        })];

    /// <summary>Reads "VARIABLE=KeyName" lines; a line without = maps the variable to an empty key name, which the server refuses.</summary>
    /// <param name="text">The lines.</param>
    /// <returns>The declaration.</returns>
    public static IReadOnlyDictionary<string, string> ParseEnvironment(string text)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            environment[(equals < 0 ? line : line[..equals]).Trim()] = equals < 0 ? string.Empty : line[(equals + 1)..].Trim();
        }

        return environment;
    }

    /// <summary>Writes ports as the dialog's lines.</summary>
    /// <param name="ports">The ports.</param>
    /// <returns>The lines.</returns>
    public static string FormatPorts(IEnumerable<ToolPortDto> ports) =>
        string.Join('\n', ports.Select(port => port.Description is null ? port.Name : $"{port.Name}: {port.Description}"));

    /// <inheritdoc />
    protected override void OnInitialized() => Fill(Existing);

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void Fill(ToolDto? tool)
    {
        if (tool is null)
        {
            Script = "import json, sys\n\ninputs = json.load(sys.stdin)\nprint(inputs.get(\"text\", \"\"))\n";
            InputsText = "text";
            OutputsText = "result";
            return;
        }

        Name = tool.Name;
        Description = tool.Description ?? string.Empty;
        Language = tool.Language;
        TimeoutSeconds = tool.TimeoutSeconds;
        Script = tool.Script;
        InputsText = FormatPorts(tool.Inputs);
        OutputsText = FormatPorts(tool.Outputs);
        EnvironmentText = string.Join('\n', tool.Environment.Select(pair => $"{pair.Key}={pair.Value}"));
        AllowNetwork = tool.AllowNetwork;
        OnlyReads = tool.OnlyReads;
    }

    private ToolInputDto Input() => new(
        Name.Trim(),
        string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        Language,
        Script,
        ParsePorts(InputsText),
        ParsePorts(OutputsText),
        ParseEnvironment(EnvironmentText),
        TimeoutSeconds,
        AllowNetwork,
        OnlyReads);

    private bool Matches(ToolDto tool) =>
        (Description.Trim() is { Length: > 0 } description ? description : null) == tool.Description
        && Language == tool.Language && TimeoutSeconds == tool.TimeoutSeconds && AllowNetwork == tool.AllowNetwork && OnlyReads == tool.OnlyReads
        && Script.Replace("\r\n", "\n", StringComparison.Ordinal) == tool.Script
        && FormatPorts(ParsePorts(InputsText)) == FormatPorts(tool.Inputs)
        && FormatPorts(ParsePorts(OutputsText)) == FormatPorts(tool.Outputs)
        && ParseEnvironment(EnvironmentText).OrderBy(pair => pair.Key, StringComparer.Ordinal).SequenceEqual(tool.Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal));

    private void Cancel()
    {
        if (Saved && Existing is not null)
        {
            Dialog.Close(DialogResult.Ok(Existing));
            return;
        }

        Dialog.Cancel();
    }

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var saved = Existing is null
                ? await Api.CreateToolAsync(Input(), PageToken)
                : await Api.UpdateToolAsync(Existing.Id, Input(), PageToken);
            if (Existing is null)
            {
                Dialog.Close(DialogResult.Ok(saved));
                return;
            }

            // An edit stays open, so the administrator can Test run what was saved.
            Existing = saved;
            Saved = true;
            Fill(saved);
            TestResult = null;
        },
        "name",
        "description",
        "language",
        "script",
        "inputs",
        "outputs",
        "environment",
        "timeoutSeconds");

    private Task TestAsync() => RunAsync(async () =>
        TestResult = await Api.TestToolAsync(Existing!.Id, new ToolTestDto(SampleInputs), PageToken));
}
