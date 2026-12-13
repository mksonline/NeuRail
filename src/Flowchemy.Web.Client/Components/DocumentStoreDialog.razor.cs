using Flowchemy.Core.References;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Flowchemy.Web.Client.Components;

/// <summary>
/// Creates or edits a document store (R1.40, owner decision Q20): its name and description; its kind (local folder,
/// network share or OneDrive, fixed once created); a root the administrator allows and a folder inside it; whether it
/// includes subfolders and lets widgets add files; and its file types. It saves through the API itself, so a problem
/// such as a name in use shows on its field and the dialog stays open. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class DocumentStoreDialog : ApiPageBase
{
    /// <summary>The store to edit, or <see langword="null"/> to create one.</summary>
    [Parameter]
    public DocumentStoreDto? Existing { get; set; }

    /// <summary>The text of the button that saves, such as "Create" or "Save".</summary>
    [Parameter]
    public string SaveText { get; set; } = "Save";

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private DocumentStoreSetupDto? Setup { get; set; }

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private DocumentStoreKind Kind { get; set; }

    private string? Root { get; set; }

    private string Folder { get; set; } = string.Empty;

    private bool IncludeSubfolders { get; set; }

    private bool CanAdd { get; set; }

    private string FileTypes { get; set; } = string.Empty;

    private IEnumerable<StoreRootDto> RootsOfKind => Setup?.Roots.Where(root => root.Network == (Kind == DocumentStoreKind.Network)) ?? [];

    private bool Renamed => Existing is not null && !string.Equals(Existing.Name, Name.Trim(), StringComparison.Ordinal) && ReferenceNames.IsValid(Name.Trim());

    private string NameHelp => $"Used in a widget's store field as {ReferenceSyntax.Store.Reference(ReferenceNames.IsValid(Name.Trim()) ? Name.Trim() : "Name")}. {ReferenceNames.Rule}";

    // The rule shows once something is typed; the server's problem (such as a name in use) until the next save.
    private string? NameError => Name.Length > 0 && !ReferenceNames.IsValid(Name.Trim()) ? ReferenceNames.Rule : ProblemText("name");

    private StoreSensitivity Sensitivity { get; set; } = StoreSensitivity.Internal;

    private bool UsesRoot => Kind is DocumentStoreKind.Local or DocumentStoreKind.Network;

    private bool IsDrive => Kind is DocumentStoreKind.OneDrive or DocumentStoreKind.GoogleDrive;

    private string SensitivityHelp => Sensitivity switch
    {
        StoreSensitivity.Confidential => "Its content, and anything made from it, goes only to local credentials, assistants and hosts, and to tools without network.",
        StoreSensitivity.Public => "Content anyone may see.",
        _ => "Content for this workspace; the default.",
    };

    private string KindHelp => (Kind, Existing) switch
    {
        (_, not null) => "A store's kind can't change.",
        (DocumentStoreKind.OneDrive, _) => "After saving, press Connect to sign in to OneDrive. Flowchemy keeps the connection encrypted and limits it to the folder.",
        (DocumentStoreKind.GoogleDrive, _) => "After saving, press Connect to sign in to Google Drive. Flowchemy keeps the connection encrypted and limits it to the folder.",
        (DocumentStoreKind.Uploaded, _) => "Files you upload on this page, kept on the server. Browse the store to upload or delete them.",
        (DocumentStoreKind.Network, _) => "A share the server has mounted; its credentials stay with the server.",
        _ => "A folder on this server.",
    };

    private string FolderHelp => IsDrive
        ? "A folder of the drive, / between names. Empty means the whole drive."
        : $"A folder inside {Root ?? "the root"}, / between names. Empty means the whole root.";

    private bool CanSave => !Busy
        && Setup is not null
        && ReferenceNames.IsValid(Name.Trim())
        && Kind switch
        {
            DocumentStoreKind.OneDrive => Setup.OneDrive || Existing is not null,
            DocumentStoreKind.GoogleDrive => Setup.GoogleDrive || Existing is not null,
            DocumentStoreKind.Uploaded => true,
            _ => Root is not null,
        };

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title, such as "New document store".</param>
    /// <param name="saveText">The text of the button that saves.</param>
    /// <param name="existing">The store to edit, or <see langword="null"/> to create one.</param>
    /// <returns>The saved store, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<DocumentStoreDto?> ShowAsync(IDialogService dialogs, string title, string saveText, DocumentStoreDto? existing = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<DocumentStoreDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.SaveText, saveText },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<DocumentStoreDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: DocumentStoreDto saved } ? saved : null;
    }

    /// <summary>Splits typed file types on commas and spaces.</summary>
    /// <param name="text">Such as <c>.md, .txt</c>.</param>
    /// <returns>The types as typed; empty for none.</returns>
    public static IReadOnlyList<string> SplitFileTypes(string? text) =>
        (text ?? string.Empty).Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Name = Existing?.Name ?? string.Empty;
        Description = Existing?.Description ?? string.Empty;
        Kind = Existing?.Kind ?? DocumentStoreKind.Local;
        Root = Existing?.Root;
        Folder = Existing?.Folder ?? string.Empty;
        IncludeSubfolders = Existing?.IncludeSubfolders ?? false;
        CanAdd = Existing?.CanAdd ?? false;
        FileTypes = Existing is null ? string.Empty : string.Join(", ", Existing.FileTypes);
        Sensitivity = Existing?.Sensitivity ?? StoreSensitivity.Internal;
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Setup = await Api.GetDocumentStoreSetupAsync(PageToken);
        if (Existing is null)
        {
            // The first kind that has somewhere to point.
            Kind = HasRoots(DocumentStoreKind.Local) ? DocumentStoreKind.Local
                : HasRoots(DocumentStoreKind.Network) ? DocumentStoreKind.Network
                : DocumentStoreKind.Uploaded;
            Root = RootsOfKind.FirstOrDefault()?.Name;
        }
    }

    private bool HasRoots(DocumentStoreKind kind) => Setup?.Roots.Any(root => root.Network == (kind == DocumentStoreKind.Network)) == true;

    private void SetKind(DocumentStoreKind kind)
    {
        Kind = kind;
        Root = RootsOfKind.FirstOrDefault()?.Name;
    }

    private void Cancel() => Dialog.Cancel();

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var input = new DocumentStoreInputDto(
                Name.Trim(),
                string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                Kind,
                UsesRoot ? Root : null,
                Kind == DocumentStoreKind.Uploaded ? string.Empty : Folder.Trim(),
                IncludeSubfolders,
                CanAdd,
                SplitFileTypes(FileTypes),
                Sensitivity);
            var saved = Existing is null
                ? await Api.CreateDocumentStoreAsync(input, PageToken)
                : await Api.UpdateDocumentStoreAsync(Existing.Id, input, PageToken);
            Dialog.Close(DialogResult.Ok(saved));
        },
        "name",
        "description",
        "kind",
        "root",
        "folder",
        "fileTypes",
        "sensitivity");
}
