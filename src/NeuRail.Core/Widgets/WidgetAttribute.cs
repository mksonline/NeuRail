namespace NeuRail.Core.Widgets;

/// <summary>Marks a class as a widget and gives the metadata the widget panel shows (<c>docs/WIDGET_GUIDE.md</c>).</summary>
/// <param name="typeId">
/// The stable type id stored in workflow files, for example <c>flowchemy.llm-chat</c>: lowercase segments separated
/// by dots. Never change a published type id: the built-in ids keep the <c>flowchemy.</c> prefix on purpose (DEC-061).
/// </param>
/// <param name="name">The display name, for example <c>LLM Chat</c>.</param>
/// <param name="category">The widget panel category, for example <c>Inputs</c>; any text works.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WidgetAttribute(string typeId, string name, string category) : Attribute
{
    /// <summary>The stable type id stored in workflow files (named <c>Id</c> because <see cref="Attribute.TypeId"/> is taken).</summary>
    public string Id { get; } = typeId;

    /// <summary>The display name.</summary>
    public string Name { get; } = name;

    /// <summary>The widget panel category.</summary>
    public string Category { get; } = category;

    /// <summary>A Material icon name as used by MudBlazor, for example <c>TextFields</c>.</summary>
    public string? Icon { get; set; }

    /// <summary>A one-sentence description shown in the widget panel.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Words people search for that the name doesn't hold (R4.18), separated by commas, such as <c>excel, xlsx, csv</c>.
    /// Only true ones: what the widget really reads, writes or does. <see langword="null"/> for none.
    /// </summary>
    public string? Keywords { get; set; }

    /// <summary>Who the widget panel offers the widget to (R4.20); everyone by default.</summary>
    public WidgetAudience Audience { get; set; } = WidgetAudience.Everyone;

    /// <summary>The widget version. Bump it, with a migration, when ports or properties change incompatibly.</summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// The C# name of the property that holds the names of the run variables the widget sets (DEC-074), such as
    /// <c>nameof(Name)</c>: a string property holds one name, a dictionary property holds one name per key, and a list of
    /// <see cref="Variables.VariableRow"/> one per row. The server's
    /// checks count those names as known <c>$var:</c> references. <see langword="null"/> for widgets that set none.
    /// </summary>
    public string? VariablesProperty { get; set; }

    /// <summary>
    /// Whether each variable of <see cref="VariablesProperty"/> is an output of the widget too (R9.10), named after it. The
    /// widget sets one with <see cref="IWidgetContext.SetVariableOutput"/>.
    /// </summary>
    public bool VariableOutputs { get; set; }

    /// <summary>
    /// What the widget does less in a draft run (DEC-089), in a few words such as <c>one round</c> or <c>Markdown only</c>;
    /// <see langword="null"/> when it runs the same in every mode. The editor offers drafts for workflows that hold such a
    /// widget, and the engine keeps its draft and final steps apart.
    /// </summary>
    public string? DraftProfile { get; set; }

    /// <summary>
    /// Whether the widget publishes a result itself (<see cref="IWidgetContext.Publish"/>), as Chart does, so its card says
    /// that it shows one whatever is linked to it (DEC-160).
    /// </summary>
    public bool PublishesResult { get; set; }
}
