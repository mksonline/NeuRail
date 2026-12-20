using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// One subject's inferences as an artifact (spec §5, DEC-093): <c>inferences/&lt;subject&gt;--decisions</c>, a JSON object
/// <c>{ "inferences": [ … ] }</c> in canonical form. The Decisions view reads these from each widget's latest run.
/// </summary>
public static class Inferences
{
    /// <summary>The artifact kind of a subject's inferences.</summary>
    public const string Kind = "decisions";

    /// <summary>The most inferences one artifact holds; more are left out.</summary>
    public const int MaxPerArtifact = 500;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16,
    };

    /// <summary>The artifact that keeps a subject's inferences, cut to the limits.</summary>
    /// <param name="subject">The subject, such as a document's.</param>
    /// <param name="inferences">The inferences.</param>
    /// <returns>The draft, kept as a record of the run (no key).</returns>
    public static ArtifactDraft Draft(string subject, IEnumerable<Inference> inferences)
    {
        ArgumentNullException.ThrowIfNull(inferences);
        return ArtifactDraft.Json(ArtifactFolder.Inferences, subject, Kind, ToJson(inferences));
    }

    /// <summary>The inferences as JSON, cut to the limits.</summary>
    /// <param name="inferences">The inferences.</param>
    /// <returns>The JSON object.</returns>
    public static JsonObject ToJson(IEnumerable<Inference> inferences) => new()
    {
        ["inferences"] = JsonSerializer.SerializeToNode(inferences.Take(MaxPerArtifact).Select(Limit).ToList(), Options),
    };

    /// <summary>Reads the inferences of an artifact; anything that isn't one is left out.</summary>
    /// <param name="content">The artifact's JSON.</param>
    /// <returns>The inferences.</returns>
    public static IReadOnlyList<Inference> Read(JsonNode? content)
    {
        if (content?["inferences"] is not JsonArray items)
        {
            return [];
        }

        var found = new List<Inference>();
        foreach (var item in items.Take(MaxPerArtifact))
        {
            try
            {
                if (item?.Deserialize<Inference>(Options) is { } inference
                    && ArtifactNames.IsSubject(inference.Subject) && ArtifactNames.IsKind(inference.Kind) && inference.Question is not null && inference.Method is not null)
                {
                    found.Add(Limit(inference with { Alternatives = inference.Alternatives ?? [], Evidence = inference.Evidence ?? [] }));
                }
            }
            catch (JsonException)
            {
                // An entry edited by hand: left out.
            }
        }

        return found;
    }

    /// <summary>An inference cut to the limits: texts, alternatives, evidence and a confidence from 0 to 1.</summary>
    /// <param name="inference">The inference.</param>
    /// <returns>The limited inference.</returns>
    public static Inference Limit(Inference inference)
    {
        ArgumentNullException.ThrowIfNull(inference);
        return inference with
        {
            Question = Cut(inference.Question)!,
            Answer = Cut(inference.Answer),
            Method = Cut(inference.Method)!,
            Confidence = inference.Confidence is { } confidence && double.IsFinite(confidence) ? Math.Clamp(confidence, 0, 1) : null,
            Alternatives = [.. inference.Alternatives.Take(Inference.MaxAlternatives).Select(alternative => alternative with
            {
                Value = Cut(alternative.Value)!,
                Score = double.IsFinite(alternative.Score) ? Math.Clamp(alternative.Score, 0, 1) : 0,
            })],
            Evidence = [.. inference.Evidence.Take(Inference.MaxEvidence).Select(evidence => evidence with { Source = Cut(evidence.Source)!, Text = Cut(evidence.Text) })],
            Correction = Cut(inference.Correction),
        };
    }

    private static string? Cut(string? text) => text is null || text.Length <= Inference.MaxTextLength ? text : text[..(Inference.MaxTextLength - 1)] + "…";
}
