using System.Globalization;
using System.Text.Json.Nodes;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>Versions of a widget's text (R1.52, <see cref="Editors.Versions"/>), kept at Save.</summary>
public sealed partial class EditorModel
{
    /// <summary>The most versions a widget keeps; the oldest goes first.</summary>
    public const int MaxVersions = 10;

    /// <summary>
    /// For every widget with a versions property, adds its text (the first multi-line text property) as a new version
    /// when it differs from the latest one. Called just before a save.
    /// </summary>
    /// <returns>How many widgets got a new version.</returns>
    public int RecordVersions()
    {
        var added = 0;
        foreach (var node in _nodes.ToList())
        {
            if (node.Descriptor is not { } descriptor
                || descriptor.Properties.FirstOrDefault(property => property.Editor == Editors.Versions) is not { } versionsProperty
                || descriptor.Properties.FirstOrDefault(property => property.Editor == Editors.MultilineText) is not { } textProperty
                || node.Properties[textProperty.Id] is not JsonValue value
                || !value.TryGetValue<string>(out var text)
                || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var versions = Versions(node.Properties[versionsProperty.Id]);
            if (versions.Count > 0 && versions[^1].Text == text)
            {
                continue;
            }

            versions.Add((versions.Count == 0 ? 1 : versions[^1].Number + 1, text));
            var kept = new JsonObject();
            foreach (var (number, versionText) in versions.Skip(Math.Max(0, versions.Count - MaxVersions)))
            {
                kept[number.ToString(CultureInfo.InvariantCulture)] = versionText;
            }

            SetProperty(node.Id, versionsProperty.Id, kept);
            added++;
        }

        return added;
    }

    /// <summary>Reads a versions property: the versions in order of their number; other keys are left out.</summary>
    /// <param name="value">The property's value.</param>
    /// <returns>The versions, oldest first.</returns>
    public static List<(int Number, string Text)> Versions(JsonNode? value) =>
        value is not JsonObject versions
            ? []
            : [.. versions
                .Select(pair => (Ok: int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var number), Number: number, Value: pair.Value))
                .Where(item => item.Ok && item.Number > 0 && item.Value is JsonValue text && text.TryGetValue<string>(out _))
                .Select(item => (item.Number, item.Value!.GetValue<string>()))
                .OrderBy(item => item.Number)];
}
