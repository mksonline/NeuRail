using System.Reflection;
using Flowchemy.Core.Serialization;

namespace Flowchemy.Web.Api;

/// <summary>
/// Flowchemy's starter templates (R1.42): project files embedded in this assembly under <c>Templates/</c>, each named
/// by its file name, such as <c>hello-world</c>. They run on the built-in Echo model, so a new project works at once.
/// </summary>
internal static class StarterTemplates
{
    private const string Suffix = ".flowchemy.json";

    private static readonly Lazy<IReadOnlyList<Starter>> Loaded = new(Load);

    /// <summary>The starters, in the order the Marketplace shows them.</summary>
    public static IReadOnlyList<Starter> All => Loaded.Value;

    private static IReadOnlyList<Starter> Load()
    {
        var assembly = typeof(StarterTemplates).Assembly;
        var order = new[] { "hello-world", "summarise-document" };
        return [.. assembly.GetManifestResourceNames()
            .Where(name => name.EndsWith(Suffix, StringComparison.Ordinal) && name.Contains(".Templates.", StringComparison.Ordinal))
            .Select(name => Read(assembly, name))
            .OrderBy(starter => Array.IndexOf(order, starter.Id) is var index and >= 0 ? index : int.MaxValue)
            .ThenBy(starter => starter.Id, StringComparer.Ordinal)];
    }

    private static Starter Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        var project = ProjectSerializer.Read(text).Project
            ?? throw new InvalidOperationException($"The starter template {resource} can't be read.");
        var name = resource[(resource.IndexOf(".Templates.", StringComparison.Ordinal) + ".Templates.".Length)..^Suffix.Length];
        return new Starter(name, project.Name, project.Description, project.Category, text);
    }

    /// <summary>A starter template.</summary>
    /// <param name="Id">Its id, the file name without <c>.flowchemy.json</c>.</param>
    /// <param name="Title">Its title, the project's name.</param>
    /// <param name="Description">Its description.</param>
    /// <param name="Category">Its category.</param>
    /// <param name="Text">The project file.</param>
    internal sealed record Starter(string Id, string Title, string? Description, string? Category, string Text);
}
