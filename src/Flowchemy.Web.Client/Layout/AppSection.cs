namespace Flowchemy.Web.Client.Layout;

/// <summary>A section of the app in the left navigation (R1.24).</summary>
/// <param name="Href">The page address, relative to the app, such as <c>projects</c>.</param>
/// <param name="Title">The name in the navigation and on the page.</param>
/// <param name="Icon">The MudBlazor icon.</param>
/// <param name="Description">What the section is for, in one sentence.</param>
public sealed record AppSection(string Href, string Title, string Icon, string Description);
