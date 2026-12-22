using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// The base of every property editor (a UI extension point, ARCHITECTURE §9): it edits one property of one widget,
/// reads the value from the widget or its default, writes changes to the workflow and shows the value's problems.
/// Register a derived component under an editor key in <see cref="PropertyEditorRegistry"/>.
/// </summary>
public abstract class PropertyEditorBase : ComponentBase
{
    /// <summary>The widget being edited.</summary>
    [Parameter]
    [EditorRequired]
    public EditorNode Node { get; set; } = default!;

    /// <summary>The property being edited.</summary>
    [Parameter]
    [EditorRequired]
    public PropertyDescriptor Property { get; set; } = default!;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    /// <summary>Gets the property's value: the one set, else the default.</summary>
    protected JsonNode? Value => Node.ValueOf(Property);

    /// <summary>Gets the value as text, or empty.</summary>
    protected string Text => Value is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    /// <summary>
    /// Gets the field's errors for its helper line (R4.13), or <see langword="null"/>: the browser's own checks and the
    /// server's issues on this property, each with its advice and code. Warnings and advice show under the field
    /// (<c>PropertyField</c>), so every editor has the three levels without code of its own.
    /// </summary>
    protected string? ErrorText => EditorIssues.Text(Session.IssuesOf(Node, Property.Id), NeuRail.Core.Validation.IssueSeverity.Error);

    /// <summary>Gets an id for the field, unique on the canvas.</summary>
    protected string FieldId => $"{Node.Id}-{Property.Id}";

    /// <summary>Sets the value, or the default when <see langword="null"/>.</summary>
    /// <param name="value">The new value.</param>
    protected void Set(JsonNode? value) => Session.Model.SetProperty(Node.Id, Property.Id, value);

    /// <summary>Sets a text value; empty text clears an optional property so its default applies.</summary>
    /// <param name="text">The new text.</param>
    protected void SetText(string? text) =>
        Set(string.IsNullOrEmpty(text) && !Property.Required ? null : JsonValue.Create(text ?? string.Empty));
}
