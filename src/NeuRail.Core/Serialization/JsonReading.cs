using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>
/// The reading and writing settings that <see cref="ProjectSerializer"/> and <see cref="WorkflowSerializer"/> share:
/// size and depth limits, the syntax scan with positions, and the canonical write options.
/// </summary>
internal static class JsonReading
{
    // Reader depth is set above the limit so a too-deep file is reported as FCH1004 rather than as a syntax error.
    private const int ScanMaxDepth = ProjectReadOptions.MaxDepth * 2;

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        AllowDuplicateProperties = false,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = ProjectReadOptions.MaxDepth,
    };

    private static readonly JsonSerializerOptions CanonicalOptions = new(NeuRailJsonContext.Default.Options)
    {
        NewLine = "\n",

        // Files are standalone documents that people edit by hand (P8) and never embed in HTML, so only the
        // characters JSON itself requires are escaped.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Gets the canonical write metadata for <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">A document type of <see cref="NeuRailJsonContext"/>.</typeparam>
    /// <returns>The metadata with LF line endings and relaxed escaping.</returns>
    public static JsonTypeInfo<T> CanonicalTypeInfo<T>() => (JsonTypeInfo<T>)CanonicalOptions.GetTypeInfo(typeof(T));

    /// <summary>Parses <paramref name="json"/> within the limits, reporting size, depth and syntax problems.</summary>
    /// <param name="json">The text to parse.</param>
    /// <param name="options">The limits.</param>
    /// <param name="issues">Receives the problems found.</param>
    /// <param name="root">The parsed document when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="false"/> when the text is too large, too deep or not valid JSON.</returns>
    public static bool TryParse(string json, ProjectReadOptions options, List<ValidationIssue> issues, out JsonNode? root)
    {
        root = null;
        var text = json.StartsWith('﻿') ? json[1..] : json;
        var size = Encoding.UTF8.GetByteCount(text);
        if (size > options.MaxBytes)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.TooLargeOrTooDeep,
                $"The file is {size} bytes; the limit is {options.MaxBytes} bytes.",
                "Split the project, or remove unused workflows."));
            return false;
        }

        var utf8 = Encoding.UTF8.GetBytes(text);
        if (!ScanSyntax(utf8, issues))
        {
            return false;
        }

        try
        {
            root = JsonNode.Parse(utf8, documentOptions: DocumentOptions);
            return true;
        }
        catch (JsonException ex)
        {
            // Duplicate property names are the only error left once the syntax scan has passed.
            issues.Add(InvalidJson(ex));
            return false;
        }
    }

    private static bool ScanSyntax(ReadOnlySpan<byte> utf8, List<ValidationIssue> issues)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = ScanMaxDepth,
        });

        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray
                    && reader.CurrentDepth >= ProjectReadOptions.MaxDepth)
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.TooLargeOrTooDeep,
                        $"The file is nested more than {ProjectReadOptions.MaxDepth} levels deep.",
                        "Remove deeply nested values, or split the project."));
                    return false;
                }
            }

            return true;
        }
        catch (JsonException ex)
        {
            issues.Add(InvalidJson(ex));
            return false;
        }
    }

    private static ValidationIssue InvalidJson(JsonException ex)
    {
        var detail = ex.Message;
        var positionText = detail.IndexOf(" LineNumber:", StringComparison.Ordinal);
        if (positionText >= 0)
        {
            detail = detail[..positionText];
        }

        return ValidationIssue.Error(
            IssueCodes.InvalidJson,
            $"The file isn't valid JSON. {detail.Trim()}",
            "Check for a missing comma, quote or bracket at this position.") with
        {
            Line = ex.LineNumber is { } line ? (int)line + 1 : null,
            Column = ex.BytePositionInLine is { } column ? (int)column + 1 : null,
        };
    }
}
