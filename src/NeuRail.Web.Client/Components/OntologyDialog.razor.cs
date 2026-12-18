using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;

namespace NeuRail.Web.Client.Components;

/// <summary>Creates a blank ontology: a name and a description. The page then opens it in the editor.</summary>
public sealed partial class OntologyDialog : ApiPageBase
{
    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private string NameHelp => $"Data Tables name it as {ReferenceSyntax.Ontology.Reference(ReferenceNames.IsValid(Name.Trim()) ? Name.Trim() : "Name")}. {ReferenceNames.Rule}";

    private string? NameError => Name.Length > 0 && !ReferenceNames.IsValid(Name.Trim()) ? ReferenceNames.Rule : ProblemText("name");

    private bool CanCreate => !Busy && ReferenceNames.IsValid(Name.Trim());

    /// <summary>Shows the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <returns>The ontology created, or <see langword="null"/> when cancelled.</returns>
    public static async Task<OntologyDto?> ShowAsync(IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<OntologyDialog>("New ontology", options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: OntologyDto created } ? created : null;
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void Cancel() => Dialog.Cancel();

    private Task CreateAsync() => RunFormAsync(
        async () =>
        {
            var description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
            var created = await Ontologies.CreateOntologyAsync(new OntologyInputDto(Name.Trim(), description, OntologyFormat.Yaml, string.Empty), PageToken);
            Dialog.Close(DialogResult.Ok(created));
        },
        "name",
        "description");
}
