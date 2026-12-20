using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// A user's correction of an <see cref="Inference"/> (spec §7, DEC-093). Corrections are inputs: they live in the widget's
/// <c>overrides</c> property (<see cref="Widgets.Editors.Overrides"/>), so they save, export, import and version with the
/// workflow, apply on the next run and re-do only what depends on them. A run never pauses for one (DEC-087).
/// </summary>
/// <param name="Subject">The inference's subject.</param>
/// <param name="Kind">The inference's kind.</param>
/// <param name="Action">What the user did.</param>
/// <param name="BasedOn">The <see cref="Inference.Anchor"/> it was made against: when the anchor changes, the correction is stale and isn't applied.</param>
public sealed record Override(string Subject, string Kind, OverrideAction Action, string BasedOn)
{
    /// <summary>The most corrections one widget holds.</summary>
    public const int MaxPerWidget = 200;

    /// <summary>The longest value.</summary>
    public const int MaxValueLength = Inference.MaxTextLength;

    /// <summary>The longest hint for <see cref="OverrideAction.Regenerate"/>.</summary>
    public const int MaxHintLength = 500;

    /// <summary>The value chosen or typed (Choose, Edit), or confirmed (Confirm); <see langword="null"/> otherwise.</summary>
    public string? Value { get; init; }

    /// <summary>For <see cref="OverrideAction.Regenerate"/>: what to tell the model, such as "the date in the signature block".</summary>
    public string? Hint { get; init; }

    /// <summary>Whether it puts a value in place of the inferred one (Choose or Edit).</summary>
    [JsonIgnore]
    public bool ReplacesValue => Action is OverrideAction.Choose or OverrideAction.Edit;

    /// <summary>What breaks the rules, or <see langword="null"/> when it is a valid correction.</summary>
    /// <returns>A sentence for an issue, or <see langword="null"/>.</returns>
    public string? Problem()
    {
        if (!ArtifactNames.IsSubject(Subject) || !ArtifactNames.IsKind(Kind))
        {
            return "A correction names the subject and kind of the decision it corrects.";
        }

        if (!ArtifactHash.IsHash(BasedOn))
        {
            return "A correction says which input it was made against (a SHA-256 hash).";
        }

        if (!Enum.IsDefined(Action))
        {
            return "A correction's action is confirm, choose, edit, regenerate or reject.";
        }

        if (ReplacesValue && Value is null)
        {
            return "A chosen or edited correction needs a value.";
        }

        if (Value is { Length: > MaxValueLength })
        {
            return $"A correction's value has at most {MaxValueLength} characters.";
        }

        return Hint is { Length: > MaxHintLength } ? $"A correction's hint has at most {MaxHintLength} characters." : null;
    }

    /// <summary>The correction as it is written in the workflow file.</summary>
    /// <returns>The JSON object.</returns>
    public JsonObject ToJson()
    {
        var json = new JsonObject
        {
            ["subject"] = Subject,
            ["kind"] = Kind,
            ["action"] = ActionName(Action),
            ["basedOn"] = BasedOn,
        };
        if (Value is not null)
        {
            json["value"] = Value;
        }

        if (Hint is not null)
        {
            json["hint"] = Hint;
        }

        return json;
    }

    /// <summary>Reads a correction from the workflow file.</summary>
    /// <param name="node">The JSON.</param>
    /// <param name="correction">The correction, when valid.</param>
    /// <returns>Whether it is a valid correction.</returns>
    public static bool TryFromJson(JsonNode? node, out Override? correction)
    {
        correction = null;
        if (node is not JsonObject json
            || Text(json, "subject") is not { } subject
            || Text(json, "kind") is not { } kind
            || Text(json, "action") is not { } actionName
            || Text(json, "basedOn") is not { } basedOn
            || ActionOf(actionName) is not { } action
            || json.Any(pair => pair.Key is not ("subject" or "kind" or "action" or "basedOn" or "value" or "hint"))
            || (json.ContainsKey("value") && json["value"] is not null && Text(json, "value") is null)
            || (json.ContainsKey("hint") && json["hint"] is not null && Text(json, "hint") is null))
        {
            return false;
        }

        var read = new Override(subject, kind, action, basedOn) { Value = Text(json, "value"), Hint = Text(json, "hint") };
        if (read.Problem() is not null)
        {
            return false;
        }

        correction = read;
        return true;
    }

    /// <summary>The JSON name of an action: <c>confirm</c>, <c>choose</c>, <c>edit</c>, <c>regenerate</c> or <c>reject</c>.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Its name.</returns>
    public static string ActionName(OverrideAction action) => action switch
    {
        OverrideAction.Confirm => "confirm",
        OverrideAction.Choose => "choose",
        OverrideAction.Edit => "edit",
        OverrideAction.Regenerate => "regenerate",
        _ => "reject",
    };

    private static OverrideAction? ActionOf(string name) => name switch
    {
        "confirm" => OverrideAction.Confirm,
        "choose" => OverrideAction.Choose,
        "edit" => OverrideAction.Edit,
        "regenerate" => OverrideAction.Regenerate,
        "reject" => OverrideAction.Reject,
        _ => null,
    };

    private static string? Text(JsonObject json, string name) =>
        json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

/// <summary>What a user did to an inference (spec §7; Promote and Teach come with M13.1).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OverrideAction>))]
public enum OverrideAction
{
    /// <summary>Accepts the guess; its warning goes quiet.</summary>
    [JsonStringEnumMemberName("confirm")]
    Confirm,

    /// <summary>Picks one of the inference's alternatives.</summary>
    [JsonStringEnumMemberName("choose")]
    Choose,

    /// <summary>Types the value.</summary>
    [JsonStringEnumMemberName("edit")]
    Edit,

    /// <summary>Asks the model again, optionally with a hint; the new answer is frozen like the first.</summary>
    [JsonStringEnumMemberName("regenerate")]
    Regenerate,

    /// <summary>"Don't guess here": the run stops with an error until the input changes.</summary>
    [JsonStringEnumMemberName("reject")]
    Reject,
}
