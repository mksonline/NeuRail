using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The workspace's ontologies (DEC-069, M11.2b), laid out like the Variables page: tiles or a list, search, Add New
/// (blank or imported from a YAML or JSON file), open in the editor and delete. Each tile counts the things described
/// and the drafts still to confirm, and shows the reference a Data Table names, <c>$onto:Name</c>. An ontology that
/// workflows use can't be deleted: the confirmation names them instead.
/// </summary>
public sealed partial class Ontologies
{
    /// <summary>Ontologies per page, as on the Projects page.</summary>
    public const int PageSize = Projects.PageSize;

    private const string Subtitle = "Descriptions of your databases and files: the things in them, their details and links. A query only reads what you confirmed.";

    /// <summary>The ontology calls.</summary>
    [Inject]
    private IOntologyApi OntologyApi { get; set; } = default!;

    /// <summary>The tile colour: orange (<c>accent-2</c>) while drafts wait to be confirmed, otherwise teal (<c>accent-1</c>).</summary>
    /// <param name="ontology">The ontology.</param>
    /// <returns>The accent number.</returns>
    public static int AccentOf(OntologySummaryDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        return ontology.Drafts > 0 ? 2 : 1;
    }

    /// <summary>The reference a Data Table names, such as <c>$onto:Sales</c>.</summary>
    /// <param name="ontology">The ontology.</param>
    /// <returns>The reference.</returns>
    public static string Reference(OntologySummaryDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        return ReferenceSyntax.Ontology.Reference(ontology.Name);
    }

    private static string EditUrl(OntologySummaryDto ontology) => $"ontologies/{ontology.Id}";

    private static string ThingsLabel(OntologySummaryDto ontology) => ontology.Things switch
    {
        0 => "No things yet",
        1 => "1 thing",
        var count => string.Create(CultureInfo.InvariantCulture, $"{count} things"),
    };

    private static string DraftsLabel(OntologySummaryDto ontology) =>
        ontology.Drafts == 1 ? "1 draft to confirm" : string.Create(CultureInfo.InvariantCulture, $"{ontology.Drafts} drafts to confirm");

    private static string DescriptionText(OntologySummaryDto ontology) =>
        string.IsNullOrWhiteSpace(ontology.Description) ? "No description" : ontology.Description;

    private async Task AddAsync()
    {
        if (await OntologyDialog.ShowAsync(Dialogs) is { } created)
        {
            Navigation.NavigateTo($"ontologies/{created.Id}");
        }
    }

    private async Task ImportAsync()
    {
        if (await OntologyImportDialog.ShowAsync(Dialogs) is { } imported)
        {
            Navigation.NavigateTo($"ontologies/{imported.Id}");
        }
    }

    // Workflows that use the ontology keep it: the server refuses, so the page says which instead of asking.
    private async Task DeleteAsync(OntologySummaryDto ontology)
    {
        OntologyUsageDto? usage = null;
        await RunAsync(async () => usage = await OntologyApi.GetOntologyUsageAsync(ontology.Id, PageToken));
        if (usage is null)
        {
            return;
        }

        if (usage.Workflows.Count > 0)
        {
            await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
            {
                Title = "Ontology in use",
                Message = $"\"{ontology.Name}\" can't be deleted while these workflows use it: {string.Join(", ", usage.Workflows)}. Remove it from their widgets first.",
                YesText = "OK",
            });
            return;
        }

        if (!await ReferenceDelete.ConfirmAsync(Dialogs, ReferenceSyntax.Ontology, ontology.Name, []))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await OntologyApi.DeleteOntologyAsync(ontology.Id, PageToken);
            await ReloadAsync();
        });
    }

    /// <inheritdoc />
    protected override Task<OntologyPageDto> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        OntologyApi.GetOntologiesAsync(search, page, PageSize, cancellationToken);
}
