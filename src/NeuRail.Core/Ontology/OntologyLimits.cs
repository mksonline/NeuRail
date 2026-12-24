namespace NeuRail.Core.Ontology;

/// <summary>The caps on an ontology document (spec §5.5, like DEC-064's import limits); over one is FCH7006.</summary>
public static class OntologyLimits
{
    /// <summary>The largest document, in UTF-8 bytes (512 KB).</summary>
    public const int MaxBytes = 512 * 1024;

    /// <summary>The most classes (things).</summary>
    public const int MaxClasses = 500;

    /// <summary>The most slots (details and links).</summary>
    public const int MaxSlots = 2_000;

    /// <summary>The most details and links counted for each thing with those it inherits, over all things: 500 things could each inherit 2,000.</summary>
    public const int MaxInheritedSlots = 20_000;

    /// <summary>How deep imports may reach: an import of an import… at most this many levels.</summary>
    public const int MaxImportDepth = 5;

    /// <summary>The most issues listed; one more says the rest were left out.</summary>
    public const int MaxIssues = 200;

    /// <summary>How deep mappings and lists may nest.</summary>
    public const int MaxDepth = 64;

    /// <summary>The longest <see cref="OntologySlot.Title"/>.</summary>
    public const int MaxTitleLength = 60;

    /// <summary>The longest class, slot, type, enum or annotation name.</summary>
    public const int MaxNameLength = 128;
}
