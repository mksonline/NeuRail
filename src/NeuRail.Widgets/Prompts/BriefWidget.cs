using System.Text;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Prompts;

/// <summary>
/// Says what to do in plain words (R1.52, R9.6): <c>{input}</c> is the linked text (several links are joined by a blank
/// line), other <c>{name}</c> placeholders come from named inputs ("+ input"), and <c>{{</c> and <c>}}</c> give literal
/// braces. Audience, tone, length and format are optional: each adds one line under the text, an empty one nothing. Its
/// earlier texts are kept as numbered versions. One Brief can feed several widgets, so tone and audience stay the same
/// everywhere.
/// </summary>
[Widget(TypeId, "Brief", WidgetCategories.Think, Version = 2, Icon = "Assignment", Keywords = "prompt, prompt template, instructions, template, placeholders, versions, audience, tone",
    Description = "Says what to do in plain words, with {input} and {name} placeholders, and keeps earlier versions.")]
public sealed class BriefWidget : WidgetBase, IPlaceholderWidget
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.brief";

    /// <summary>The most versions a Brief keeps; the oldest goes first.</summary>
    public const int MaxVersions = 10;

    /// <summary>The longest audience, tone, length or format.</summary>
    public const int MaxDetailLength = 200;

    internal const string InputPlaceholder = "input";

    /// <summary>The text for <c>{input}</c>; several links are joined by a blank line.</summary>
    [Input("Input", Required = false, Multiple = true)]
    public Input<string> Input { get; } = new();

    /// <summary>The filled text.</summary>
    [Output("Prompt")]
    public Output<string> Prompt { get; } = new();

    /// <summary>What to do, for example <c>Explain {input} to new hires in under 6 minutes; friendly, no jargon.</c></summary>
    [Property("Brief", Editor = Editors.MultilineText, Required = true, Placeholder = "e.g. Explain {input} to new hires; friendly, no jargon.")]
    public string Brief { get; set; } = string.Empty;

    /// <summary>Who it is for.</summary>
    [Property("Audience", Placeholder = "e.g. new hires", Description = "Optional. Who it is for.", MaxLength = MaxDetailLength)]
    public string? Audience { get; set; }

    /// <summary>How it should sound.</summary>
    [Property("Tone", Placeholder = "e.g. friendly, no jargon", Description = "Optional. How it should sound.", MaxLength = MaxDetailLength)]
    public string? Tone { get; set; }

    /// <summary>How long it should be.</summary>
    [Property("Length", Placeholder = "e.g. under 200 words", Description = "Optional. How long it should be.", MaxLength = MaxDetailLength)]
    public string? Length { get; set; }

    /// <summary>What it should look like.</summary>
    [Property("Format", Placeholder = "e.g. three bullets", Description = "Optional. What it should look like.", MaxLength = MaxDetailLength)]
    public string? Format { get; set; }

    /// <summary>Earlier texts by version number from 1; the editor adds one when the brief changes at Save.</summary>
    [Property("Versions", Editor = Editors.Versions, Group = PropertyGroup.Advanced, Description = "Earlier versions of the brief; restore one from here.")]
    public Dictionary<string, string> Versions { get; set; } = [];

    /// <inheritdoc />
    Port IPlaceholderWidget.PlaceholderInput => Input;

    /// <inheritdoc />
    string IPlaceholderWidget.PlaceholderProperty => "brief";

    /// <inheritdoc />
    IReadOnlyList<string> IPlaceholderWidget.Placeholders => [.. TemplateText.Placeholders(Brief).Where(name => name != InputPlaceholder)];

    /// <inheritdoc />
    public string Preview() => Compose(new Dictionary<string, string>());

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var values = context.GetNamed(Input).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var inputs = context.GetAll(Input);
        if (inputs.Count > 0)
        {
            values[InputPlaceholder] = string.Join("\n\n", inputs);
        }
        else if (!values.ContainsKey(InputPlaceholder) && TemplateText.Placeholders(Brief).Contains(InputPlaceholder))
        {
            throw new WidgetException("The brief uses {input}, but nothing is linked to Input.", "Link a widget to Input, or remove {input} from the brief.");
        }

        context.Set(Prompt, Compose(values));
        return Task.CompletedTask;
    }

    // The text, then one line per detail that is set, so the model reads them as what they are.
    private string Compose(IReadOnlyDictionary<string, string> values)
    {
        var text = new StringBuilder(TemplateText.Fill(Brief, values));
        var first = true;
        foreach (var (name, value) in new[] { ("Audience", Audience), ("Tone", Tone), ("Length", Length), ("Format", Format) })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                text.Append(first ? "\n\n" : "\n").Append(name).Append(": ").Append(value.Trim());
                first = false;
            }
        }

        return text.ToString();
    }
}
