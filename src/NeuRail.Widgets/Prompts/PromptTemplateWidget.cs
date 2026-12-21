using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Prompts;

/// <summary>
/// Builds a prompt from a template (<see cref="TemplateWidgetBase"/>). Brief succeeds it (R1.52); workflows that use it
/// keep working.
/// </summary>
[Widget("flowchemy.prompt-template", "Prompt Template", "Prompts", Icon = "Notes", Keywords = "prompt, placeholders, variables, fill",
    Description = "Fills a template with text and variables to build a prompt. Brief does the same and keeps versions.")]
public sealed class PromptTemplateWidget : TemplateWidgetBase
{
    /// <summary>The template, for example <c>Write a cheerful one-line hello to {input}.</c></summary>
    [Property("Template", Editor = Editors.MultilineText, Required = true, Placeholder = "e.g. Write a cheerful one-line hello to {input}.")]
    public string Template { get; set; } = string.Empty;

    /// <summary>Values for the text's other placeholders, by name.</summary>
    [Property("Variables", Group = PropertyGroup.Advanced, Description = "Values for {name} placeholders other than {input}.")]
    public Dictionary<string, string> Variables { get; set; } = [];

    /// <inheritdoc />
    protected override string Body => Template;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string> Values => Variables;

    /// <inheritdoc />
    protected override string BodyPropertyId => "template";
}
