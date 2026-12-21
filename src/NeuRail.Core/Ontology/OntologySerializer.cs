using System.Text;
using NeuRail.Core.Ontology.Serialization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>The text format of an ontology document.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<OntologyFormat>))]
public enum OntologyFormat
{
    /// <summary>YAML.</summary>
    Yaml,

    /// <summary>JSON.</summary>
    Json,
}

/// <summary>What <see cref="OntologySerializer.Read(string, OntologyFormat)"/> found.</summary>
/// <param name="Document">The document; <see langword="null"/> when the text can't be read at all.</param>
/// <param name="Issues">The layer-1 problems (FCH70xx), each with its line and column.</param>
/// <param name="Positions">Where each part was written, to place later issues.</param>
public sealed record OntologyReadResult(OntologyDocument? Document, IReadOnlyList<ValidationIssue> Issues, OntologyPositions Positions)
{
    /// <summary>Whether a document was read; it may still have errors in <see cref="Issues"/>.</summary>
    public bool Succeeded => Document is not null;
}

/// <summary>
/// Reads and writes ontology documents as YAML or JSON (R2.19, spec §5.4). YAML goes through YamlDotNet's parser event
/// stream only, never its reflection serializer, so it stays trim-safe in the browser; JSON goes through
/// System.Text.Json. Values are typed by their LinkML key, not by how YAML guesses them, and text that YAML could read
/// as something else is written quoted, so YAML → JSON → YAML gives the same document and the same text. YAML anchors,
/// aliases, merge keys and tags are refused; comments aren't kept, with a warning.
/// </summary>
public static class OntologySerializer
{
    /// <summary>Which format a text is in: JSON when it starts with <c>{</c>, YAML otherwise.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The format.</returns>
    public static OntologyFormat Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.AsSpan().TrimStart().TrimStart('﻿').TrimStart() is ['{', ..] ? OntologyFormat.Json : OntologyFormat.Yaml;
    }

    /// <summary>Reads a document, finding its format with <see cref="Detect"/>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The document, its issues and where its parts were written.</returns>
    public static OntologyReadResult Read(string text) => Read(text, Detect(text));

    /// <summary>Reads a document.</summary>
    /// <param name="text">The text.</param>
    /// <param name="format">Its format.</param>
    /// <returns>The document, its issues and where its parts were written.</returns>
    public static OntologyReadResult Read(string text, OntologyFormat format)
    {
        ArgumentNullException.ThrowIfNull(text);
        var issues = new List<ValidationIssue>();
        var bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > OntologyLimits.MaxBytes)
        {
            issues.Add(ValidationIssue.Error(
                    IssueCodes.OntologyTooLarge,
                    $"The ontology is {bytes / 1024:N0} KB; keep it to {OntologyLimits.MaxBytes / 1024:N0} KB.",
                    "Split it into several ontologies and import them.")
                with
            { Line = 1, Column = 1 });
            return new(null, issues, OntologyPositions.None);
        }

        text = text.TrimStart('﻿');
        var root = format == OntologyFormat.Json ? JsonTreeReader.Read(text, issues) : YamlTreeReader.Read(text, issues);
        if (root is null)
        {
            return new(null, issues, OntologyPositions.None);
        }

        var (document, positions) = OntologyBinder.Bind(root, issues);
        return new(document, issues, positions);
    }

    /// <summary>Writes a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="format">The format.</param>
    /// <returns>The text, ending with a line break.</returns>
    public static string Write(OntologyDocument document, OntologyFormat format)
    {
        ArgumentNullException.ThrowIfNull(document);
        var tree = OntologyTree.From(document);
        return format == OntologyFormat.Json ? JsonTreeWriter.Write(tree) : YamlTreeWriter.Write(tree);
    }
}
