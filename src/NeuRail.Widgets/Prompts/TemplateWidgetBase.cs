using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Prompts;

/// <summary>
/// What Prompt Template and Brief share (rule of two): <c>{input}</c> is the linked text (several links are joined by a
/// blank line), other <c>{name}</c> placeholders come from named inputs ("+ input") and then from
/// <see cref="Values"/>, and <c>{{</c> and <c>}}</c> give literal braces. A derived widget declares the text property
/// first and a Variables property after it (properties show in declaration order, base classes first), and returns them
/// from <see cref="Body"/> and <see cref="Values"/>.
/// </summary>
public abstract class TemplateWidgetBase : WidgetBase
{
    private const string InputPlaceholder = "input";

    /// <summary>The text for <c>{input}</c>; several links are joined by a blank line.</summary>
    [Input("Input", Required = false, Multiple = true)]
    public Input<string> Input { get; } = new();

    /// <summary>The filled text.</summary>
    [Output("Prompt")]
    public Output<string> Prompt { get; } = new();

    /// <summary>The text with its placeholders, from the derived widget's property.</summary>
    protected abstract string Body { get; }

    /// <summary>Values for the text's other placeholders, by name, from the derived widget's Variables property.</summary>
    protected abstract IReadOnlyDictionary<string, string> Values { get; }

    /// <summary>The id of the property <see cref="Body"/> reads, for issue paths; also the word messages use for it, such as "template".</summary>
    protected abstract string BodyPropertyId { get; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate() =>
        TemplateText.Placeholders(Body)
            .Where(name => name != InputPlaceholder && !Values.ContainsKey(name))
            .Select(name => ValidationIssue.Warning(
                    IssueCodes.PlaceholderWithoutValue,
                    $"The placeholder {{{name}}} has no value.",
                    $"Add \"{name}\" under Variables, or remove it from the {BodyPropertyId}.")
                .AtPath(BodyPropertyId));

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(Values, StringComparer.Ordinal);
        foreach (var (name, value) in context.GetNamed(Input))
        {
            values[name] = value;
        }

        var inputs = context.GetAll(Input);
        if (inputs.Count > 0)
        {
            values[InputPlaceholder] = string.Join("\n\n", inputs);
        }
        else if (!values.ContainsKey(InputPlaceholder) && TemplateText.Placeholders(Body).Contains(InputPlaceholder))
        {
            throw new WidgetException(
                $"The {BodyPropertyId} uses {{input}}, but nothing is linked to Input.",
                $"Link a widget to Input, or remove {{input}} from the {BodyPropertyId}.");
        }

        context.Set(Prompt, TemplateText.Fill(Body, values));
        return Task.CompletedTask;
    }
}
