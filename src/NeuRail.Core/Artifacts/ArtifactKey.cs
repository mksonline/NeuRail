using System.Text.Json.Nodes;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// What produced an artifact, as a key a later run finds it by (spec §4, DEC-092): the hash of the canonical JSON of the
/// operation, its version, its parameters and the hashes of its inputs. The store adds the producing widget (its type,
/// version and filled properties), so two widgets never share a key by accident and a property change gives new keys.
/// Change one input and only the keys built from it change.
/// </summary>
public sealed record ArtifactKey
{
    /// <summary>The longest operation name.</summary>
    public const int MaxOperationLength = 40;

    private ArtifactKey(string operation, string value)
    {
        Operation = operation;
        Value = value;
    }

    /// <summary>The operation, such as <c>parse</c> or <c>extract</c>.</summary>
    public string Operation { get; }

    /// <summary>The key: 64 lowercase hexadecimal digits.</summary>
    public string Value { get; }

    /// <summary>Builds a key.</summary>
    /// <param name="operation">What the widget does to make the artifact, such as <c>parse</c>: lowercase letters, digits and <c>-</c>.</param>
    /// <param name="version">The operation's version: raise it when the same inputs would now give a different artifact.</param>
    /// <param name="parameters">Everything else the artifact depends on, such as the fields asked for, the model and its
    /// options, or a prompt's hash; never a secret.</param>
    /// <param name="inputs">The hashes of the content it is made from, in order, such as a file's SHA-256.</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException">The operation isn't a name, or the version is below 1.</exception>
    public static ArtifactKey Create(string operation, int version, JsonNode? parameters = null, IEnumerable<string>? inputs = null)
    {
        if (!ArtifactNames.IsKind(operation) || operation.Length > MaxOperationLength)
        {
            throw new ArgumentException($"An operation is 1 to {MaxOperationLength} lowercase letters, digits and dashes.", nameof(operation));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        var key = new JsonObject
        {
            ["op"] = operation,
            ["opVersion"] = version,
            ["params"] = parameters?.DeepClone(),
            ["inputs"] = new JsonArray([.. (inputs ?? []).Select(input => (JsonNode?)JsonValue.Create(input))]),
        };
        return new ArtifactKey(operation, CanonicalJson.Hash(key));
    }

    /// <inheritdoc />
    public override string ToString() => $"{Operation}@{ArtifactHash.Short(Value)}";
}
