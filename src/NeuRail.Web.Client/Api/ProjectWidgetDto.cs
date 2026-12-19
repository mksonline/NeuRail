namespace NeuRail.Web.Client.Api;

/// <summary>A widget type a project uses, as its tile shows it.</summary>
/// <param name="Type">The widget type id, for example <c>flowchemy.llm-chat</c>.</param>
/// <param name="Name">The display name; the type id when this installation doesn't know the type.</param>
/// <param name="Icon">The widget's Material icon name, such as <c>SmartToy</c>, if it has one.</param>
public sealed record ProjectWidgetDto(string Type, string Name, string? Icon);
