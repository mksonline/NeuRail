using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Creates an assistant or edits one (R1.36, DEC-030): a name, a credential and a model, an optional role with its
/// dials (R1.37), a system prompt, and the temperature and output limit. An existing assistant can be tested: the server
/// sends a short prompt through its saved setup and the reply shows here. The dialog saves through the API itself, so a
/// problem shows on its field and the dialog stays open. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class AssistantDialog : ApiPageBase
{
    /// <summary>The longest name, as the server allows.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest description, as the server allows.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest model name, as the server allows.</summary>
    public const int MaxModelLength = 200;

    /// <summary>The longest system prompt, as the server allows.</summary>
    public const int MaxSystemPromptLength = 4000;

    // The select's value for no role: a select item can't have a null value.
    private const string NoRole = "";

    /// <summary>The assistant to edit, or <see langword="null"/> to create one.</summary>
    [Parameter]
    public AssistantDto? Existing { get; set; }

    /// <summary>The text of the button that saves, such as "Create" or "Save".</summary>
    [Parameter]
    public string SaveText { get; set; } = "Save";

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private string Credential { get; set; } = string.Empty;

    private string Model { get; set; } = string.Empty;

    private string RoleId { get; set; } = NoRole;

    private IReadOnlyDictionary<string, string> Dials { get; set; } = new Dictionary<string, string>();

    private string SystemPrompt { get; set; } = string.Empty;

    private double? Temperature { get; set; }

    private int? MaxOutputTokens { get; set; }

    private IReadOnlyList<string> Credentials { get; set; } = [];

    private AssistantTestDto? TestResult { get; set; }

    // A credential name the list doesn't have (deleted since) stays listed, so the field shows it.
    private IEnumerable<string> CredentialNames => Credential.Length > 0 && !Credentials.Contains(Credential) ? [.. Credentials, Credential] : Credentials;

    private string? CredentialHelp => Credentials.Count == 0 ? "No credentials yet: add one on the Credentials page." : "The model server it talks to.";

    private string RoleHelp => RoleCatalog.Find(RoleId) is { } role ? $"Good at {role.GoodAt}" : "A role gives the model instructions you tune with dials.";

    private bool CanSave => !Busy && Name.Trim().Length > 0 && Credential.Length > 0 && Model.Trim().Length > 0;

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title, such as "New assistant".</param>
    /// <param name="saveText">The text of the button that saves.</param>
    /// <param name="existing">The assistant to edit, or <see langword="null"/> to create one.</param>
    /// <returns>The saved assistant, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<AssistantDto?> ShowAsync(IDialogService dialogs, string title, string saveText, AssistantDto? existing = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<AssistantDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.SaveText, saveText },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<AssistantDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: AssistantDto saved } ? saved : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Existing is { } existing)
        {
            Name = existing.Name;
            Description = existing.Description ?? string.Empty;
            Credential = existing.Credential;
            Model = existing.Model;
            RoleId = existing.Role ?? NoRole;
            Dials = existing.RoleDials;
            SystemPrompt = existing.SystemPrompt ?? string.Empty;
            Temperature = existing.Temperature;
            MaxOutputTokens = existing.MaxOutputTokens;
        }
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Credentials = [.. (await Api.GetCredentialsAsync(PageToken)).Where(credential => !credential.IsDatabase).Select(credential => credential.Name)];
        if (Credential.Length == 0 && Credentials.Count == 1)
        {
            Credential = Credentials[0];
        }
    }

    private void SetRole(string? id)
    {
        RoleId = id ?? NoRole;
        Dials = new Dictionary<string, string>();
    }

    private void Cancel() => Dialog.Cancel();

    private Task TestAsync() => RunAsync(async () =>
    {
        TestResult = null;
        TestResult = await Api.TestAssistantAsync(Existing!.Id, PageToken);
    });

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var input = new AssistantInputDto(
                Name.Trim(),
                string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                Credential,
                Model.Trim(),
                RoleId.Length == 0 ? null : RoleId,
                RoleId.Length == 0 ? null : Dials,
                string.IsNullOrWhiteSpace(SystemPrompt) ? null : SystemPrompt.Trim(),
                Temperature,
                MaxOutputTokens);
            var saved = Existing is null
                ? await Api.CreateAssistantAsync(input, PageToken)
                : await Api.UpdateAssistantAsync(Existing.Id, input, PageToken);
            Dialog.Close(DialogResult.Ok(saved));
        },
        "name",
        "description",
        "credential",
        "model",
        "role",
        "roleDials",
        "systemPrompt",
        "temperature",
        "maxOutputTokens");
}
