using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Prompts;

/// <summary>
/// Says what to do in plain words (R1.52): Prompt Template's successor, filling <c>{input}</c> and <c>{name}</c> the same
/// way (<see cref="TemplateWidgetBase"/>), and keeping its earlier texts as numbered versions. One Brief can feed several
/// widgets, so tone and audience stay the same everywhere.
/// </summary>
[Widget("flowchemy.brief", "Brief", "Prompts", Icon = "Assignment", Keywords = "prompt, instructions, template, placeholders, versions",
    Description = "Says what to do in plain words, with {input} and {name} placeholders, and keeps earlier versions.")]
public sealed class BriefWidget : TemplateWidgetBase
{
    /// <summary>The most versions a Brief keeps; the oldest goes first.</summary>
    public const int MaxVersions = 10;

    /// <summary>What to do, for example <c>Explain {input} to new hires in under 6 minutes; friendly, no jargon.</c></summary>
    [Property("Brief", Editor = Editors.MultilineText, Required = true, Placeholder = "e.g. Explain {input} to new hires; friendly, no jargon.")]
    public string Brief { get; set; } = string.Empty;

    /// <summary>Values for the text's other placeholders, by name.</summary>
    [Property("Variables", Group = PropertyGroup.Advanced, Description = "Values for {name} placeholders other than {input}.")]
    public Dictionary<string, string> Variables { get; set; } = [];

    /// <summary>Earlier texts by version number from 1; the editor adds one when the brief changes at Save.</summary>
    [Property("Versions", Editor = Editors.Versions, Group = PropertyGroup.Advanced, Description = "Earlier versions of the brief; restore one from here.")]
    public Dictionary<string, string> Versions { get; set; } = [];

    /// <inheritdoc />
    protected override string Body => Brief;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string> Values => Variables;

    /// <inheritdoc />
    protected override string BodyPropertyId => "brief";
}
