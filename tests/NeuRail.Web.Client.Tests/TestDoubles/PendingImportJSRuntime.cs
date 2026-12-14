using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>A JavaScript runtime whose module import finishes only when the test says so, to test what happens meanwhile.</summary>
public sealed class PendingImportJSRuntime : IJSRuntime
{
    private readonly TaskCompletionSource<IJSObjectReference> _import = new();

    /// <summary>The modules asked for, oldest first.</summary>
    public List<string> Imports { get; } = [];

    /// <summary>Finishes the pending import with the given module.</summary>
    /// <param name="module">The module the import returns.</param>
    public void FinishImport(IJSObjectReference module) => _import.SetResult(module);

    /// <inheritdoc />
    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        Assert.Equal("import", identifier);
        Imports.Add((string)args![0]!);
        return (TValue)await _import.Task;
    }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}
