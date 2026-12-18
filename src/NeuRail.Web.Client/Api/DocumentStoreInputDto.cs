using NeuRail.Core.Data;

namespace NeuRail.Web.Client.Api;

/// <summary>A document store's settings, to create or change it. The kind can't change.</summary>
/// <param name="Name">The name (<see cref="NeuRail.Core.References.ReferenceNames"/>).</param>
/// <param name="Description">An optional description, at most 200 characters on one line.</param>
/// <param name="Kind">Where the files are.</param>
/// <param name="Root">The root's name for a local or network store; <see langword="null"/> for the other kinds.</param>
/// <param name="Folder">The folder inside the root or drive, <c>/</c> between names; empty for all of it.</param>
/// <param name="IncludeSubfolders">Whether the folders inside are included.</param>
/// <param name="CanAdd">Whether widgets may add new files (never overwrite or delete).</param>
/// <param name="FileTypes">The file types offered; empty for <c>.md</c> and <c>.txt</c>.</param>
/// <param name="Sensitivity">How sensitive its content is (R1.55); Internal by default.</param>
public sealed record DocumentStoreInputDto(
    string Name, string? Description, DocumentStoreKind Kind, string? Root, string? Folder, bool IncludeSubfolders, bool CanAdd, IReadOnlyList<string>? FileTypes,
    Sensitivity Sensitivity = Sensitivity.Internal);
