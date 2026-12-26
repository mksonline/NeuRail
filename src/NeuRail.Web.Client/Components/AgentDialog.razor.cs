using NeuRail.Core.Model;
using NeuRail.Core.Roles;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Makes or changes an agent of the project (R10.6, DEC-172): its name, what it is for, its assistant and model, its
/// role with dials, instructions, tools, creativity, reply length and limits. It checks with the rule the server and a
/// project file use (<see cref="AgentDefinition.Problem"/>) and returns the agent; whoever opened it saves it.
/// </summary>
public sealed partial class AgentDialog : ComponentBase
{
    private const string NoRole = "";

    /// <summary>The agent to change, or <see langword="null"/> to make one.</summary>
    [Parameter]
    public AgentDefinition? Existing { get; set; }

    /// <summary>The names the project's agents have, which a new one can't take.</summary>
    [Parameter]
    public IReadOnlyList<string> Names { get; set; } = [];

    /// <summary>The workspace's assistants, by name.</summary>
    [Parameter]
    public IReadOnlyList<string> Assistants { get; set; } = [];

    /// <summary>The workspace's tools, by name.</summary>
    [Parameter]
    public IReadOnlyList<string> AllTools { get; set; } = [];

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private string Purpose { get; set; } = string.Empty;

    private string Assistant { get; set; } = string.Empty;

    private string Model { get; set; } = string.Empty;

    private string RoleId { get; set; } = NoRole;

    private IReadOnlyDictionary<string, string> Dials { get; set; } = new Dictionary<string, string>();

    private string Instructions { get; set; } = string.Empty;

    private IReadOnlyCollection<string> Tools { get; set; } = [];

    private double? Temperature { get; set; }

    private int? MaxOutputTokens { get; set; }

    private int? MaxSteps { get; set; }

    private int? MaxTokens { get; set; }

    private bool AskBeforeEveryCall { get; set; }

    // A name the lists don't have (deleted since, or from an imported file) stays listed, so the field shows it.
    private IEnumerable<string> AssistantNames => Assistant.Length > 0 && !Assistants.Contains(Assistant, StringComparer.OrdinalIgnoreCase) ? [.. Assistants, Assistant] : Assistants;

    private List<string> ToolNames => [.. AllTools.Concat(Tools).Distinct(StringComparer.OrdinalIgnoreCase)];

    private string AssistantHelp => Assistants.Count == 0 ? "No assistants yet: add one on the Assistants page." : "The AI it talks through.";

    private string RoleHelp => RoleCatalog.Find(RoleId) is { } role ? $"Good at {role.GoodAt}" : "A role gives the model instructions you tune with dials.";

    private string ToolsHelp => AllTools.Count == 0 ? "No tools yet: an administrator adds them on the Tools page." : "The tools from the Tools page it may call, and no others. A project confirms each before its first run.";

    private bool Taken => Existing is null && Names.Contains(Name.Trim(), StringComparer.OrdinalIgnoreCase);

    // Said under the fields, not as the name field's own error: the field's validation clears an error set from outside.
    private string? Problem => Taken ? "The project already has an agent of this name." : Name.Trim().Length == 0 ? null : Build().Problem();

    private bool CanSave => Name.Trim().Length > 0 && Assistant.Length > 0 && Problem is null;

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="existing">The agent to change, or <see langword="null"/> to make one.</param>
    /// <param name="names">The names the project's agents have.</param>
    /// <param name="assistants">The workspace's assistants.</param>
    /// <param name="tools">The workspace's tools.</param>
    /// <returns>The agent, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<AgentDefinition?> ShowAsync(
        IDialogService dialogs, AgentDefinition? existing, IReadOnlyList<string> names, IReadOnlyList<string> assistants, IReadOnlyList<string> tools)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<AgentDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.Names, names },
            { dialog => dialog.Assistants, assistants },
            { dialog => dialog.AllTools, tools },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<AgentDialog>(existing is null ? "New agent" : $"Agent {existing.Name}", parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: AgentDefinition agent } ? agent : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Existing is not { } existing)
        {
            Assistant = Assistants.Count == 1 ? Assistants[0] : string.Empty;
            return;
        }

        Name = existing.Name;
        Purpose = existing.Purpose ?? string.Empty;
        Assistant = existing.Assistant ?? string.Empty;
        Model = existing.Model ?? string.Empty;
        RoleId = existing.Role ?? NoRole;
        Dials = existing.RoleDials ?? new Dictionary<string, string>();
        Instructions = existing.Instructions ?? string.Empty;
        Tools = [.. existing.Tools ?? []];
        Temperature = existing.Temperature;
        MaxOutputTokens = existing.MaxOutputTokens;
        MaxSteps = existing.MaxSteps;
        MaxTokens = existing.MaxTokens;
        AskBeforeEveryCall = existing.AskBeforeEveryCall;
    }

    private void SetRole(string? id)
    {
        RoleId = id ?? NoRole;
        Dials = new Dictionary<string, string>();
    }

    private void SetTools(IEnumerable<string>? tools) => Tools = [.. tools ?? []];

    private AgentDefinition Build() => new()
    {
        Name = Name.Trim(),
        Purpose = Optional(Purpose),
        Assistant = Optional(Assistant),
        Model = Optional(Model),
        Role = RoleId.Length == 0 ? null : RoleId,
        RoleDials = RoleId.Length == 0 || Dials.Count == 0 ? null : Dials,
        Instructions = string.IsNullOrWhiteSpace(Instructions) ? null : Instructions.Trim(),
        Temperature = Temperature,
        Tools = Tools.Count == 0 ? null : [.. Tools],
        MaxOutputTokens = MaxOutputTokens,
        MaxSteps = MaxSteps,
        MaxTokens = MaxTokens,
        AskBeforeEveryCall = AskBeforeEveryCall,
    };

    private static string? Optional(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Cancel() => Dialog.Cancel();

    private void Save()
    {
        if (CanSave)
        {
            Dialog.Close(DialogResult.Ok(Build()));
        }
    }
}
