using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// One allow list of a project's Configuration (R1.24): <see langword="null"/> allows all of the workspace's resources;
/// a list allows only its names. A name in the list that the workspace no longer has stays listed, so it can be unticked.
/// </summary>
public sealed partial class ConfigurationAllowList
{
    /// <summary>What the list holds, such as "Credentials".</summary>
    [Parameter, EditorRequired]
    public string Title { get; set; } = string.Empty;

    /// <summary>The workspace's names.</summary>
    [Parameter]
    public IReadOnlyList<string> Names { get; set; } = [];

    /// <summary>The allowed names, or <see langword="null"/> for all.</summary>
    [Parameter]
    public IReadOnlyList<string>? Allowed { get; set; }

    /// <summary>Called when the allowed names change.</summary>
    [Parameter]
    public EventCallback<IReadOnlyList<string>?> AllowedChanged { get; set; }

    /// <summary>The start of the ids, such as <c>configuration-credentials</c>.</summary>
    [Parameter]
    public string IdPrefix { get; set; } = "allow";

    /// <summary>The server's problem with the list, if any.</summary>
    [Parameter]
    public string? Error { get; set; }

    private bool Limited => Allowed is not null;

    private List<string> Choices =>
        [.. Names.Concat(Allowed ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    private bool IsAllowed(string name) => Allowed?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;

    private Task SetLimitedAsync(bool limited) => AllowedChanged.InvokeAsync(limited ? [.. Names] : null);

    private Task SetAsync(string name, bool allowed)
    {
        var names = (Allowed ?? []).Where(item => !string.Equals(item, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (allowed)
        {
            names.Add(name);
        }

        return AllowedChanged.InvokeAsync(names);
    }
}
