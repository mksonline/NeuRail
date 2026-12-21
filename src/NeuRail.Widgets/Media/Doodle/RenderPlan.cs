using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// Doodle Video's render plan (media spec "Hand-off contracts", M13.2 plan §12 D1): what each scene draws and says and
/// when, the voice, the music and the output, so a run can be inspected and rendered again without new voice clips.
/// </summary>
internal sealed record RenderPlan
{
    /// <summary>The largest plan read back, in bytes.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>The plan's version.</summary>
    public int Version { get; init; } = 1;

    /// <summary>`final`, `draft-540p15` or `plan` (Preview plan: timings estimated).</summary>
    public string? Quality { get; init; }

    /// <summary>The video's length in seconds.</summary>
    public double? DurationSec { get; init; }

    /// <summary>The scenes in order.</summary>
    public List<RenderScene> Scenes { get; init; } = [];

    /// <summary>The voice.</summary>
    public RenderVoice? Voice { get; init; }

    /// <summary>The music, or null.</summary>
    public RenderMusic? Music { get; init; }

    /// <summary>The output.</summary>
    public RenderOutput? Output { get; init; }

    /// <summary>The plan as indented JSON.</summary>
    /// <returns>The JSON.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, RenderPlanJsonContext.Default.RenderPlan);

    /// <summary>Reads a plan.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="WidgetException">The plan is too large or not a render plan.</exception>
    public static RenderPlan Read(string json)
    {
        if (Encoding.UTF8.GetByteCount(json ?? string.Empty) > MaxBytes)
        {
            throw new WidgetException("The render plan is larger than 4 MB.", "Run Doodle Video again.");
        }

        try
        {
            return JsonSerializer.Deserialize(json ?? string.Empty, RenderPlanJsonContext.Default.RenderPlan)
                ?? throw new WidgetException("The render plan is empty.", "Run Doodle Video again.");
        }
        catch (JsonException exception)
        {
            throw new WidgetException($"The render plan can't be read: {exception.Message}", "Run Doodle Video again.");
        }
    }
}

/// <summary>A scene of the render plan.</summary>
internal sealed record RenderScene
{
    /// <summary>The scene's id (`scene-03`, `intro`, `scene-03-after-1`).</summary>
    public string? Id { get; init; }

    /// <summary>The slide's number, or null for the intro and outro.</summary>
    public int? Slide { get; init; }

    /// <summary>The scene's title.</summary>
    public string? Title { get; init; }

    /// <summary>When the scene starts in the video, in seconds.</summary>
    public double? StartSec { get; init; }

    /// <summary>The scene's length in seconds.</summary>
    public double? DurationSec { get; init; }

    /// <summary>The beats in order.</summary>
    public List<RenderBeat> Beats { get; init; } = [];

    /// <summary>How long the last drawing holds after the last beat, in seconds.</summary>
    public double HoldSec { get; init; }

    /// <summary>The scene's video segment (an artifact name), once rendered.</summary>
    public string? Segment { get; init; }
}

/// <summary>A beat of the render plan.</summary>
internal sealed record RenderBeat
{
    /// <summary>The elements the beat draws, comma separated (`title, chart1`).</summary>
    public string? Draw { get; init; }

    /// <summary>The words underlined while they are said.</summary>
    public List<string>? Emphasis { get; init; }

    /// <summary>When each emphasis is said, in seconds into the video, in the order of <see cref="Emphasis"/>.</summary>
    public List<double>? EmphasisSec { get; init; }

    /// <summary>The voice clip (`audio/s03-b1.wav`), or null before the voice exists.</summary>
    public string? Audio { get; init; }

    /// <summary>When the beat starts in the video, in seconds.</summary>
    public double StartSec { get; init; }

    /// <summary>The beat's length in seconds.</summary>
    public double DurationSec { get; init; }

    /// <summary>How long the drawing takes, in seconds (70 % of the beat).</summary>
    public double? DrawSec { get; init; }

    /// <summary>What the voice says.</summary>
    public string? Text { get; init; }
}

/// <summary>The voice of the render plan.</summary>
internal sealed record RenderVoice
{
    /// <summary>`female` or `male`.</summary>
    public string? Gender { get; init; }

    /// <summary>The engine's voice id.</summary>
    public string? Id { get; init; }

    /// <summary>The speaking rate (1 = natural).</summary>
    public double Rate { get; init; } = 1;

    /// <summary>The engine's name.</summary>
    public string? Engine { get; init; }

    /// <summary>Where word timings came from: `engine` or `estimated`.</summary>
    public string? Timings { get; init; }
}

/// <summary>The music of the render plan.</summary>
internal sealed record RenderMusic
{
    /// <summary>The music file in the store.</summary>
    public string? File { get; init; }

    /// <summary>How far the music is ducked under the voice, in dB.</summary>
    public double DuckDb { get; init; } = -18;
}

/// <summary>The output of the render plan.</summary>
internal sealed record RenderOutput
{
    /// <summary>The width in pixels.</summary>
    public int Width { get; init; }

    /// <summary>The height in pixels.</summary>
    public int Height { get; init; }

    /// <summary>Frames per second.</summary>
    public int Fps { get; init; }

    /// <summary>Whether captions are on.</summary>
    public bool Captions { get; init; }

    /// <summary>The video's path in the store, once saved.</summary>
    public string? File { get; init; }

    /// <summary>The captions' path in the store, once saved.</summary>
    public string? CaptionsFile { get; init; }
}

/// <summary>Source-generated JSON metadata for the render plan.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(RenderPlan))]
internal sealed partial class RenderPlanJsonContext : JsonSerializerContext;
