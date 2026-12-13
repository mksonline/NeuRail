namespace Flowchemy.Web.Client.Api;

/// <summary>What the server offers for document stores: the administrator's roots, the cloud drives and the limits.</summary>
/// <param name="Roots">The roots stores may point into, by name.</param>
/// <param name="OneDrive">Whether the OneDrive app is set up, so OneDrive stores can connect.</param>
/// <param name="MaxFileBytes">The largest file a store reads or adds.</param>
/// <param name="DefaultFileTypes">The file types a store offers when none are given.</param>
/// <param name="GoogleDrive">Whether the Google Drive app is set up, so Google Drive stores can connect.</param>
public sealed record DocumentStoreSetupDto(IReadOnlyList<StoreRootDto> Roots, bool OneDrive, long MaxFileBytes, IReadOnlyList<string> DefaultFileTypes, bool GoogleDrive = false);

/// <summary>A root that local or network stores may point into; its path stays on the server.</summary>
/// <param name="Name">The name.</param>
/// <param name="Network">Whether it is a network share.</param>
public sealed record StoreRootDto(string Name, bool Network);
