using System.Security.Cryptography;
using System.Text;

namespace NeuRail.Engine;

/// <summary>Computes the step cache's key: a SHA-256 hash of everything that decides a step's outputs (DEC-044).</summary>
internal static class StepKey
{
    /// <summary>
    /// Hashes the workspace, the widget's type, version and properties, the saved settings they name, its input settings
    /// and its input values, each as a labelled part, so a miss can later say which part changed.
    /// </summary>
    /// <param name="workspaceId">The workspace, so one workspace never reads another's steps.</param>
    /// <param name="widget">The widget about to run.</param>
    /// <param name="properties">The widget's properties with variables and expressions filled in, never key values.</param>
    /// <param name="inputs">The values it receives, in link order, with the link each came through.</param>
    /// <param name="settingsStamps">Stamps of the assistants, credentials and ontologies its properties name, so editing one changes the key.</param>
    /// <returns>The key, as lowercase hexadecimal, and the parts it was hashed from.</returns>
    public static StepKeyParts Compute(
        string workspaceId,
        AnalyzedWidget widget,
        System.Text.Json.Nodes.JsonObject? properties,
        IEnumerable<(ResolvedLink Link, object Value)> inputs,
        IEnumerable<string> settingsStamps)
    {
        var parts = new List<StepKeyPart>
        {
            Part(StepKeyPart.Widget, $"{widget.Descriptor.TypeId}@{widget.Descriptor.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}"),
        };

        // Properties in their saved order, one part each, so a miss can name the property that changed.
        foreach (var (name, value) in properties ?? [])
        {
            parts.Add(Part(StepKeyPart.Property + name, value?.ToJsonString() ?? "null"));
        }

        parts.Add(Part(StepKeyPart.Settings, Joined(settingsStamps)));
        parts.Add(Part(StepKeyPart.InputSettings, Joined(
            widget.Node.Inputs?.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value.Combine}|{pair.Value.IfSourceFails}") ?? [])));

        // Which outputs are linked: a widget may skip the work of an unlinked one (IWidgetContext.IsLinked), so a step
        // cached without an output mustn't be reused once that output is linked, or asked for as a result.
        parts.Add(Part(StepKeyPart.LinkedOutputs, Joined(widget.Outgoing.Select(link => link.FromPort.Id)
            .Concat(widget.Shown.Where(shown => shown.Asked).Select(shown => shown.Port.Id)).Distinct().Order(StringComparer.Ordinal))));

        var complete = true;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (link, value) in inputs)
        {
            var label = StepKeyPart.Input + link.ToPort.Id + (link.Name is { Length: > 0 } name ? "/" + name : string.Empty);
            var count = seen[label] = seen.GetValueOrDefault(label) + 1;
            var content = ValueHash.Of(value);
            complete &= content is not null;
            parts.Add(new StepKeyPart(count == 1 ? label : $"{label}#{count}", content ?? "unseen"));
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, workspaceId);
        foreach (var part in parts)
        {
            Append(hash, part.Label);
            Append(hash, part.Hash);
        }

        return new StepKeyParts(Convert.ToHexStringLower(hash.GetHashAndReset()), parts, complete);
    }

    private static StepKeyPart Part(string label, string text) =>
        new(label, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));

    // Length-prefixed, so ["a,b"] and ["a", "b"] differ.
    private static string Joined(IEnumerable<string> items) =>
        string.Concat(items.Select(item => $"{item.Length}:{item}"));

    private static void Append(IncrementalHash hash, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }
}

/// <summary>A step's cache key and the labelled parts it was hashed from.</summary>
/// <param name="Key">The key, as lowercase hexadecimal.</param>
/// <param name="Parts">The parts, in the order they were hashed.</param>
/// <param name="Complete">Whether every input's content is in it; a step whose key misses one is never reused.</param>
internal sealed record StepKeyParts(string Key, IReadOnlyList<StepKeyPart> Parts, bool Complete);

/// <summary>One labelled part of a step key: what it covers and the hash of its value.</summary>
/// <param name="Label">What the part covers: <see cref="Widget"/>, <see cref="Settings"/>, <see cref="InputSettings"/>,
/// <see cref="LinkedOutputs"/>, or a <see cref="Property"/> or <see cref="Input"/> prefix with a name.</param>
/// <param name="Hash">The hash of the part's value.</param>
internal sealed record StepKeyPart(string Label, string Hash)
{
    /// <summary>The widget's type and version.</summary>
    public const string Widget = "widget";

    /// <summary>Prefix of a property's part, followed by the property id.</summary>
    public const string Property = "property:";

    /// <summary>Stamps of the saved settings the properties name, bound query parameters and the frame item.</summary>
    public const string Settings = "settings";

    /// <summary>Each input port's Combine and "if the source fails" settings.</summary>
    public const string InputSettings = "input-settings";

    /// <summary>Which outputs are linked.</summary>
    public const string LinkedOutputs = "linked-outputs";

    /// <summary>Prefix of an input value's part, followed by the port id and the link name, if any.</summary>
    public const string Input = "input:";
}
