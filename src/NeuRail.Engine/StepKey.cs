using System.Security.Cryptography;
using System.Text;

namespace NeuRail.Engine;

/// <summary>Computes the step cache's key: a SHA-256 hash of everything that decides a step's outputs (DEC-044).</summary>
internal static class StepKey
{
    /// <summary>
    /// Hashes the workspace, the widget's type, version and properties, the saved settings they name, its input settings
    /// and its input values.
    /// </summary>
    /// <param name="workspaceId">The workspace, so one workspace never reads another's steps.</param>
    /// <param name="widget">The widget about to run.</param>
    /// <param name="properties">The widget's properties with variables and expressions filled in, never key values.</param>
    /// <param name="inputs">The values it receives, in link order, with the link each came through.</param>
    /// <param name="settingsStamps">Stamps of the assistants and credentials its properties name, so editing one changes the key.</param>
    /// <returns>The key, as lowercase hexadecimal.</returns>
    public static string Compute(
        string workspaceId,
        AnalyzedWidget widget,
        System.Text.Json.Nodes.JsonObject? properties,
        IEnumerable<(ResolvedLink Link, object Value)> inputs,
        IEnumerable<string> settingsStamps)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, workspaceId);
        Append(hash, widget.Descriptor.TypeId);
        Append(hash, widget.Descriptor.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Append(hash, properties?.ToJsonString() ?? "{}");
        foreach (var stamp in settingsStamps)
        {
            Append(hash, stamp);
        }

        foreach (var (port, settings) in widget.Node.Inputs?.OrderBy(pair => pair.Key, StringComparer.Ordinal) ?? Enumerable.Empty<KeyValuePair<string, Core.Model.InputSettings>>())
        {
            Append(hash, port);
            Append(hash, $"{settings.Combine}|{settings.IfSourceFails}");
        }

        // Which outputs are linked: a widget may skip the work of an unlinked one (IWidgetContext.IsLinked), so a step
        // cached without an output mustn't be reused once that output is linked.
        foreach (var port in widget.Outgoing.Select(link => link.FromPort.Id).Distinct().Order(StringComparer.Ordinal))
        {
            Append(hash, "out:" + port);
        }

        foreach (var (link, value) in inputs)
        {
            Append(hash, link.ToPort.Id);
            Append(hash, link.Name ?? string.Empty);
            Append(hash, ValueCombiner.HashText(value));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }
}
