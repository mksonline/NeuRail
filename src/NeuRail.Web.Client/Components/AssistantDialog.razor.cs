using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Creates an assistant or edits one (R1.36, R10.2, DEC-171): a name, a provider and where it is, the credential whose
/// secret it sends, and the models it offers, which the provider can list. A saved setup may follow: an optional role
/// with its dials (R1.37), a system prompt, and the temperature and output limit. An existing assistant can be tested:
/// the server sends a short prompt through it and the reply shows here. The dialog saves through the API itself, so a
/// problem shows on its field and the dialog stays open. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class AssistantDialog : ApiPageBase
{
    /// <summary>The longest name, as the server allows.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The longest description, as the server allows.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest model name, as the server allows.</summary>
    public const int MaxModelLength = 200;

    /// <summary>The longest system prompt, as the server allows.</summary>
    public const int MaxSystemPromptLength = 4000;

    // The select's value for no role: a select item can't have a null value.
    private const string NoRole = "";

    // The vault's credentials are read a page at a time; a workspace has at most 200.
    private const int CredentialPageSize = 100;
    private const int MaxCredentialPages = 2;

    // The select's value for no credential.
    private const string NoCredential = "";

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

    private string ProviderId { get; set; } = string.Empty;

    private Dictionary<string, string?> Settings { get; } = [];

    private string Credential { get; set; } = NoCredential;

    // One model per line, the default first.
    private string Models { get; set; } = string.Empty;

    private string? ModelsNote { get; set; }

    private IReadOnlyList<CredentialKindDto> Providers { get; set; } = [];

    private string RoleId { get; set; } = NoRole;

    private IReadOnlyDictionary<string, string> Dials { get; set; } = new Dictionary<string, string>();

    private string SystemPrompt { get; set; } = string.Empty;

    private double? Temperature { get; set; }

    private int? MaxOutputTokens { get; set; }

    private IReadOnlyList<string> Credentials { get; set; } = [];

    private AssistantTestDto? TestResult { get; set; }

    // A credential name the list doesn't have (deleted since) stays listed, so the field shows it.
    private IEnumerable<string> CredentialNames => Credential.Length > 0 && !Credentials.Contains(Credential) ? [.. Credentials, Credential] : Credentials;

    private CredentialKindDto? Provider => Providers.FirstOrDefault(kind => kind.Id == ProviderId);

    private IEnumerable<CredentialFieldDto> SettingFields => Provider?.Fields.Where(each => !each.Secret) ?? [];

    // The provider's secret is a credential of the vault, picked by name; a provider without one takes none.
    private CredentialFieldDto? SecretField => Provider?.Fields.FirstOrDefault(each => each.Secret);

    private List<string> ModelNames => [.. Models.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];

    private string CredentialHelp(CredentialFieldDto secret) => Credentials.Count == 0
        ? $"No credentials yet: add the {secret.Label} on the Credentials page, bound to this provider's host."
        : $"Its {secret.Label}, from the Credentials page. It is sent only to a host that credential is bound to.";

    private string RoleHelp => RoleCatalog.Find(RoleId) is { } role ? $"Good at {role.GoodAt}" : "A role gives the model instructions you tune with dials.";

    private bool CanSave => !Busy && Name.Trim().Length > 0 && ProviderId.Length > 0;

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
            ProviderId = existing.Provider;
            foreach (var (field, value) in existing.Settings)
            {
                Settings[field] = value;
            }

            Credential = existing.Credential ?? NoCredential;
            Models = string.Join('\n', existing.Models);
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
        Providers = [.. (await Api.GetCredentialKindsAsync(PageToken)).Where(kind => kind.IsAssistant)];
        var names = new List<string>();
        for (var page = 1; page <= MaxCredentialPages; page++)
        {
            var keys = await Api.GetApiKeysAsync(null, page, CredentialPageSize, PageToken);
            names.AddRange(keys.Items.Select(key => key.Name));
            if (names.Count >= keys.Total || keys.Items.Count == 0)
            {
                break;
            }
        }

        Credentials = names;
    }

    // A new provider starts with its own defaults; what was typed for another one doesn't carry over.
    private void SetProvider(string? id)
    {
        ProviderId = id ?? string.Empty;
        Settings.Clear();
        ModelsNote = null;
        foreach (var field in SettingFields.Where(field => field.DefaultValue is not null))
        {
            Settings[field.Id] = field.DefaultValue;
        }

        if (SecretField is null)
        {
            Credential = NoCredential;
        }
    }

    private Dictionary<string, string> SettingValues() => SettingFields
        .Where(field => !string.IsNullOrWhiteSpace(Settings.GetValueOrDefault(field.Id)))
        .ToDictionary(field => field.Id, field => Settings[field.Id]!.Trim());

    private string? CredentialName => SecretField is null || Credential.Length == 0 ? null : Credential;

    // Asks the provider through the server, which sends the credential's secret only to a host it is bound to.
    private Task ListModelsAsync() => RunFormAsync(
        async () =>
        {
            ModelsNote = null;
            var listed = await Api.ListAssistantModelsAsync(new AssistantModelsInputDto(Name.Trim(), ProviderId, SettingValues(), CredentialName), PageToken);
            if (listed.Models.Count > 0)
            {
                // What was typed stays first: the first model is the default.
                Models = string.Join('\n', ModelNames.Concat(listed.Models).Distinct(StringComparer.Ordinal));
                ModelsNote = $"{listed.Models.Count} listed. Remove the ones this assistant shouldn't offer.";
            }
            else
            {
                ModelsNote = $"{listed.Message} {listed.Recommendation}".Trim();
            }
        },
        ["provider", "credential", .. SettingFields.Select(field => field.Id)]);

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
                ProviderId,
                SettingValues(),
                CredentialName,
                ModelNames,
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
        ["name", "description", "provider", "credential", "models", "role", "roleDials", "systemPrompt", "temperature", "maxOutputTokens", .. SettingFields.Select(field => field.Id)]);
}
