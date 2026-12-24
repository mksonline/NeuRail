using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Core.Validation;

/// <summary>
/// The rules for a widget's links that the browser and the server share (R7.13, DEC-146): ports that fit (FCH4003), one
/// link into an input that takes one (FCH4004) and a required input that is linked (FCH4006). Loops are <see cref="WorkflowLoops"/>.
/// </summary>
public static class LinkRules
{
    /// <summary>Checks that what an output gives is what an input takes, by type or through a converter (FCH4003).</summary>
    /// <param name="from">The output port.</param>
    /// <param name="output">Its descriptor.</param>
    /// <param name="to">The input port.</param>
    /// <param name="input">Its descriptor.</param>
    /// <param name="dataTypes">The data types and their converters.</param>
    /// <param name="name">The named input the link feeds, or <see langword="null"/>.</param>
    /// <returns>The error, on the input port, or <see langword="null"/> when the ports fit.</returns>
    public static ValidationIssue? Types(PortAddress from, PortDescriptor output, PortAddress to, PortDescriptor input, DataTypeRegistry dataTypes, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(dataTypes);
        return dataTypes.CanLink(output.DataType, input.DataType) ? null : ValidationIssue.Error(
            IssueCodes.IncompatibleDataTypes,
            $"\"{from}\" sends {output.DataType}, but \"{to}\" takes {input.DataType}.",
            $"Link ports of the same type, or add a widget that turns {output.DataType} into {input.DataType}.") with
        {
            Target = new IssueTarget { WidgetId = to.WidgetId, Port = to.PortId, Link = new Link(from.ToString(), to.ToString()) { Name = name } },
        };
    }

    /// <summary>The error for a second link into an input that takes one value (FCH4004).</summary>
    /// <param name="to">The input port.</param>
    /// <param name="link">The link.</param>
    /// <returns>The error, on the input port.</returns>
    public static ValidationIssue TooMany(PortAddress to, Link link) => ValidationIssue.Error(
        IssueCodes.TooManyLinks,
        $"\"{to}\" takes a single value, but more than one link goes into it.",
        "Remove the extra links, or use a widget that accepts several.") with
    {
        Target = new IssueTarget { WidgetId = to.WidgetId, Port = to.PortId, Link = link },
    };

    /// <summary>Finds a widget's required inputs that nothing is linked to.</summary>
    /// <param name="widgetId">The widget's id.</param>
    /// <param name="descriptor">Its descriptor.</param>
    /// <param name="isLinked">Whether an input, by id, has a link.</param>
    /// <param name="severity">An error where it stops a run; a warning on import.</param>
    /// <returns>One issue per input, on its port.</returns>
    public static IEnumerable<ValidationIssue> Unlinked(string widgetId, WidgetDescriptor descriptor, Func<string, bool> isLinked, IssueSeverity severity = IssueSeverity.Error)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(isLinked);
        return descriptor.Inputs.Where(input => input.Required && !isLinked(input.Id)).Select(input =>
            new ValidationIssue(IssueCodes.RequiredInputNotLinked, severity, $"The input \"{input.Label}\" of widget \"{widgetId}\" isn't linked.", "Link an upstream widget to it.")
            {
                Target = new IssueTarget { WidgetId = widgetId, Port = input.Id },
            });
    }
}
