namespace NeuRail.Core.Serialization;

/// <summary>Limits applied when a project file is read (<c>docs/SECURITY.md</c>, input limits).</summary>
public sealed record ProjectReadOptions
{
    /// <summary>The default size limit: 5 MB.</summary>
    public const int DefaultMaxBytes = 5 * 1024 * 1024;

    /// <summary>The maximum nesting depth of a project file.</summary>
    public const int MaxDepth = 64;

    /// <summary>The options used when none are given.</summary>
    public static ProjectReadOptions Default { get; } = new();

    /// <summary>The largest file accepted, in UTF-8 bytes; larger files are rejected with FCH1004.</summary>
    public int MaxBytes { get; init; } = DefaultMaxBytes;
}
