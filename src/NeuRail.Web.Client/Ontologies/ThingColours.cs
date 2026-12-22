using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The eight colours a thing can have (spec §6.5). A thing's colour is the thing and says nothing about its state, which
/// is a line style and a word. Every fill keeps its text at 4.5:1 or better; the dark theme's are lighter tints of the same
/// hues with dark text. The first six stay apart under the common kinds of colour blindness.
/// </summary>
public static class ThingColours
{
    private static readonly string[] Light = ["#5B3FD1", "#0B7A6C", "#7A6200", "#27348B", "#0F5CAE", "#6A4532", "#8E1F5F", "#2E7D32"];

    private static readonly string[] Dark = ["#B3A4F7", "#5CCDBC", "#D9BC57", "#9DABF5", "#7FB8F0", "#D3A68D", "#EE9CC5", "#8CCB90"];

    /// <summary>What each colour is called, for the panel.</summary>
    public static IReadOnlyList<string> Names { get; } = ["Violet", "Teal", "Ochre", "Navy", "Blue", "Brown", "Wine", "Green"];

    /// <summary>How many colours there are.</summary>
    public static int Count => OntologyLayout.Colours;

    /// <summary>A circle's fill.</summary>
    /// <param name="colour">The colour's number; one out of range wraps round.</param>
    /// <param name="dark">Whether the dark theme is on.</param>
    /// <returns>The colour as <c>#RRGGBB</c>.</returns>
    public static string Fill(int colour, bool dark) => (dark ? Dark : Light)[((colour % Count) + Count) % Count];

    /// <summary>The text on every fill.</summary>
    /// <param name="dark">Whether the dark theme is on.</param>
    /// <returns>The colour as <c>#RRGGBB</c>.</returns>
    public static string Text(bool dark) => dark ? "#12131C" : "#FFFFFF";
}
