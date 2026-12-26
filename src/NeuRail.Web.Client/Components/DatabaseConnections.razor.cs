using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The database connections of the workspace (R1.16), the lower part of the Credentials page: add, edit, delete, test,
/// and see whether data stays local. Secret fields are write-only: left empty they keep their saved value. A model's
/// connection is an assistant since the vault (DEC-171), so only kinds that aren't an assistant's provider can be added;
/// a row the move to the vault left behind still shows, to be deleted.
/// </summary>
public sealed partial class DatabaseConnections
{
    private IReadOnlyList<CredentialKindDto> Kinds { get; set; } = [];

    private IReadOnlyList<CredentialDto>? Items { get; set; }

    private CredentialForm? Form { get; set; }


    private HashSet<string> Providers { get; set; } = [];

    private Dictionary<Guid, CredentialTestDto> TestResults { get; } = [];

    private Guid? ConfirmingDeleteId { get; set; }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        var kinds = await Api.GetCredentialKindsAsync(PageToken);
        Kinds = [.. kinds.Where(kind => !kind.IsAssistant)];
        Providers = [.. kinds.Where(kind => kind.IsAssistant).Select(kind => kind.Id)];
        Items = await Api.GetCredentialsAsync(PageToken);
    }

    private string KindName(string kind) => Kinds.FirstOrDefault(candidate => candidate.Id == kind)?.Name ?? kind;

    // For example "Ollama · http://localhost:11434 · secret saved".
    private string Summary(CredentialDto credential)
    {
        var parts = new List<string> { KindName(credential.Kind) };
        if (credential.Settings.TryGetValue("baseUrl", out var url))
        {
            parts.Add(url);
        }

        if (credential.HasSecret)
        {
            parts.Add("secret saved");
        }

        return string.Join(" · ", parts);
    }

    private void StartNew(CredentialKindDto kind)
    {
        ClearProblems();
        Form = new CredentialForm(null, kind, string.Empty, false);
        foreach (var field in kind.Fields.Where(field => field.DefaultValue is not null))
        {
            Form.Values[field.Id] = field.DefaultValue;
        }
    }

    private void StartEdit(CredentialDto credential)
    {
        if (Kinds.FirstOrDefault(kind => kind.Id == credential.Kind) is not { } kind)
        {
            // A model's connection that the move to the vault left behind (its secret couldn't be read), or a kind that is gone.
            Error = Providers.Contains(credential.Kind)
                ? $"\"{credential.Name}\" is a model's connection from before assistants had their own page. Add it under Assistants, then delete it here."
                : $"This server no longer offers the kind \"{credential.Kind}\"; delete the connection and create a new one.";
            return;
        }

        ClearProblems();
        Form = new CredentialForm(credential.Id, kind, credential.Name, credential.HasSecret);
        foreach (var (field, value) in credential.Settings)
        {
            Form.Values[field] = value;
        }
    }

    private void Cancel()
    {
        Form = null;
        ClearProblems();
    }

    private Task SaveAsync() => RunFormAsync(async () =>
    {
        var form = Form!;
        var settings = form.Kind.Fields.Where(field => !field.Secret).ToDictionary(field => field.Id, field => form.Values.GetValueOrDefault(field.Id));

        // An empty secret field means "keep the saved value", so only typed secrets are sent.
        var secrets = form.Kind.Fields
            .Where(field => field.Secret && !string.IsNullOrEmpty(form.Values.GetValueOrDefault(field.Id)))
            .ToDictionary(field => field.Id, field => form.Values.GetValueOrDefault(field.Id));
        var input = new CredentialInputDto(form.Name, form.Kind.Id, settings, secrets);
        _ = form.Id is { } id
            ? await Api.UpdateCredentialAsync(id, input, PageToken)
            : await Api.CreateCredentialAsync(input, PageToken);
        Cancel();
        Items = await Api.GetCredentialsAsync(PageToken);
    }, ["name", .. Form!.Kind.Fields.Select(field => field.Id)]);

    private Task TestAsync(Guid id) => RunAsync(async () => TestResults[id] = await Api.TestCredentialAsync(id, PageToken));

    private Task DeleteAsync(Guid id) => RunAsync(async () =>
    {
        await Api.DeleteCredentialAsync(id, PageToken);
        ConfirmingDeleteId = null;
        TestResults.Remove(id);
        Items = await Api.GetCredentialsAsync(PageToken);
    });

    /// <summary>The credential being added or edited.</summary>
    /// <param name="Id">The credential id, or <see langword="null"/> for a new one.</param>
    /// <param name="Kind">Its kind.</param>
    /// <param name="Name">The name.</param>
    /// <param name="HasSecret">Whether a secret is saved already.</param>
    private sealed record CredentialForm(Guid? Id, CredentialKindDto Kind, string Name, bool HasSecret)
    {
        /// <summary>The name, as edited.</summary>
        public string Name { get; set; } = Name;

        /// <summary>The field values, as edited.</summary>
        public Dictionary<string, string?> Values { get; } = [];
    }
}
