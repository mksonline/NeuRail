using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// The Store field: a document store from the workspace's stores, as a <c>$store:</c> reference. Under it, the chosen
/// store's search index (R2.3): whether one is built, and how many files and passages it holds.
/// </summary>
public sealed partial class StorePropertyEditor
{
    [Inject]
    private INeuRailApi Api { get; set; } = default!;

    // The store whose index was asked for, so a re-render doesn't ask again.
    private Guid? _askedFor;
    private SearchIndexDto? _index;

    private IEnumerable<string> References
    {
        get
        {
            var stores = Session.Names.Stores.Order(StringComparer.OrdinalIgnoreCase).Select(ReferenceSyntax.Store.Reference).ToList();
            return Text.Length > 0 && !stores.Contains(Text) ? [.. stores, Text] : stores;
        }
    }

    private Guid? StoreId => ReferenceSyntax.Store.ReferencedNames(Text) is [var name] && Session.StoreIds.TryGetValue(name, out var id) ? id : null;

    // The chosen store's search index (R2.3), so a Data Source shows whether its Knowledge can be searched.
    private string? Helper => Session.Names.Stores.Count == 0
        ? "No document stores yet: add one on the Document Stores page."
        : StoreId is not null && _index is { } index ? IndexStatus(index) : "The path inside the store goes in its own field.";

    /// <summary>A store's search index as a Store field shows it.</summary>
    /// <param name="index">The index.</param>
    /// <returns>Such as <c>Search index: 3 files, 4 passages, built 15 Dec 2026, 09:00.</c></returns>
    public static string IndexStatus(SearchIndexDto index) => index switch
    {
        { Credential: null } => "No search index yet: build one on the Document Stores page to chat with this store.",
        { IndexedAt: null } => "The search index isn't built yet: build it on the Document Stores page.",
        _ => $"Search index: {Count(index.Files, "file")}, {Count(index.Chunks, "passage")}, built {RunMonitor.When(index.IndexedAt.Value)}.",
    };

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (StoreId is not { } id)
        {
            _askedFor = null;
            _index = null;
            return;
        }

        if (_askedFor == id)
        {
            return;
        }

        _askedFor = id;
        _index = null;
        if (Session.StoreIndexes.TryGetValue(id, out var known))
        {
            _index = known;
            return;
        }

        try
        {
            var index = await Api.GetSearchIndexAsync(id, CancellationToken.None);
            Session.StoreIndexes[id] = index;
            if (_askedFor == id)
            {
                _index = index;
            }
        }
        catch (ApiException)
        {
            // The field still works; it shows its usual hint.
        }
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";
}
