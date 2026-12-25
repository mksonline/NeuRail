using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;

namespace NeuRail.Web.Client.Components;

/// <summary>Imports a YAML or JSON ontology file as a new ontology; the server checks it and refuses one with errors.</summary>
public sealed partial class OntologyImportDialog : ApiPageBase
{
    private string? _content;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    private string? FileName { get; set; }

    private string Name { get; set; } = string.Empty;

    private string Reason { get; set; } = string.Empty;

    // The server asks when the file labels a column lower than NeuRail found it (R7.14); the answer stays in view.
    private bool AsksWhy => Reason.Length > 0 || HasProblem("reason");

    private string? NameError => Name.Length > 0 && !ReferenceNames.IsValid(Name.Trim()) ? ReferenceNames.Rule : ProblemText("name");

    private bool CanImport => !Busy && _content is not null && (Name.Length == 0 || ReferenceNames.IsValid(Name.Trim()));

    /// <summary>Shows the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <returns>The ontology imported, or <see langword="null"/> when cancelled.</returns>
    public static async Task<OntologyDto?> ShowAsync(IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<OntologyImportDialog>("Import an ontology", options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: OntologyDto imported } ? imported : null;
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void Cancel() => Dialog.Cancel();

    // The file is read in the browser up to the document cap; a bigger one is refused before it is sent.
    private Task ChooseAsync(InputFileChangeEventArgs args) => RunAsync(async () =>
    {
        _content = null;
        Reason = string.Empty;
        FileName = null;
        var file = args.File;
        if (file.Size > OntologyLimits.MaxBytes)
        {
            Error = $"\"{file.Name}\" is larger than {OntologyLimits.MaxBytes / 1024} KB, the most an ontology can be.";
            return;
        }

        using var reader = new StreamReader(file.OpenReadStream(OntologyLimits.MaxBytes, PageToken));
        _content = await reader.ReadToEndAsync(PageToken);
        FileName = file.Name;
    });

    private Task ImportAsync() => RunFormAsync(
        async () =>
        {
            var name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim();
            var imported = await Ontologies.ImportOntologyAsync(new OntologyImportDto(FileName!, _content!, name, string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim()), PageToken);
            Dialog.Close(DialogResult.Ok(imported));
        },
        "name",
        "reason");
}
