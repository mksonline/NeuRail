using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>A JavaScript object that records the functions called on it and returns what the test set up.</summary>
public sealed class RecordingJSObjectReference : IJSObjectReference
{
    private readonly Dictionary<string, object?> _results = [];

    /// <summary>The functions called, oldest first.</summary>
    public List<string> Invocations { get; } = [];

    /// <summary>Whether the reference was released.</summary>
    public bool Disposed { get; private set; }

    /// <summary>Makes a function return the given value.</summary>
    /// <param name="identifier">The function's name.</param>
    /// <param name="result">What it returns.</param>
    /// <returns>This object, for chaining.</returns>
    public RecordingJSObjectReference Returns(string identifier, object? result)
    {
        _results[identifier] = result;
        return this;
    }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        Invocations.Add(identifier);
        return ValueTask.FromResult(_results.TryGetValue(identifier, out var result) ? (TValue)result! : default!);
    }

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
