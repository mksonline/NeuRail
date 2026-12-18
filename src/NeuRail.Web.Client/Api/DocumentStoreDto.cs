using NeuRail.Core.Data;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// A document store of the workspace (R1.40, Q20). It names its root and a folder inside it, never the server's path,
/// and never carries a drive token.
/// </summary>
/// <param name="Id">The store id.</param>
/// <param name="Name">The name, used in a widget's store field as <c>$store:Name</c>.</param>
/// <param name="Description">The optional description.</param>
/// <param name="Kind">Where the files are.</param>
/// <param name="Root">The root's name for a local or network store; <see langword="null"/> for the other kinds.</param>
/// <param name="Folder">The folder inside the root or drive, <c>/</c> between names; empty for all of it.</param>
/// <param name="IncludeSubfolders">Whether the folders inside are included.</param>
/// <param name="CanAdd">Whether widgets may add new files.</param>
/// <param name="FileTypes">The file types offered, such as <c>.md</c>.</param>
/// <param name="Connected">For OneDrive and Google Drive, whether it is connected; <see langword="null"/> for other kinds.</param>
/// <param name="Account">The connected drive account's name.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
/// <param name="Sensitivity">How sensitive its content is (R1.55).</param>
public sealed record DocumentStoreDto(
    Guid Id, string Name, string? Description, DocumentStoreKind Kind, string? Root, string Folder, bool IncludeSubfolders, bool CanAdd,
    IReadOnlyList<string> FileTypes, bool? Connected, string? Account, DateTime CreatedAt, DateTime UpdatedAt,
    Sensitivity Sensitivity = Sensitivity.Internal);
