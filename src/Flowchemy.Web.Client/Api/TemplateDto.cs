namespace Flowchemy.Web.Client.Api;

/// <summary>A template in the Marketplace (R1.42).</summary>
/// <param name="Id">The template id: a built-in starter's name, such as <c>hello-world</c>, or the workspace template's GUID.</param>
/// <param name="Title">The title, which names the projects made from it.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Category">An optional category.</param>
/// <param name="BuiltIn">Whether it is one of Flowchemy's starters, which can't be deleted.</param>
/// <param name="Widgets">The widget types its workflows use, each once.</param>
/// <param name="CreatedAt">When it was saved (UTC); <see langword="null"/> for a starter.</param>
public sealed record TemplateDto(
    string Id,
    string Title,
    string? Description,
    string? Category,
    bool BuiltIn,
    IReadOnlyList<ProjectWidgetDto> Widgets,
    DateTime? CreatedAt);
