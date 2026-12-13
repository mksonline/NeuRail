using Flowchemy.Web.Client.Api;

namespace Flowchemy.Web.Client.Pages;

/// <summary>
/// The administrator's Environment page (R1.54, DEC-051): each external component with its detected version, the
/// widgets that declare it and the workflows that depend on it, and whether tools can run. Anyone else sees the
/// server's refusal.
/// </summary>
public sealed partial class Environment
{
    private EnvironmentDto? Data { get; set; }

    private string ToolsText => Data!.Tools switch
    {
        { Enabled: false } => "Tools are turned off (Flowchemy:Tools:Enabled).",
        { NetworkIsolation: true } => "Tools are on, and tools without network permission run cut off from the network.",
        { AllowWithoutNetworkIsolation: true } => "Tools are on. This server can't cut tools off from the network, and tools without network permission run anyway.",
        _ => "Tools are on. This server can't cut tools off from the network, so only tools with network permission run (Flowchemy:Tools:AllowWithoutNetworkIsolation).",
    };

    /// <summary>The status chip's text, such as "Python 3.12.6 (python3)".</summary>
    /// <param name="component">The component.</param>
    /// <returns>The text.</returns>
    public static string StatusText(EnvironmentComponentDto component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var version = component.Version is null ? "Found" : component.Version;
        return component.Command is null ? version : $"{version} ({component.Command})";
    }

    /// <inheritdoc />
    protected override async Task LoadAsync() => Data = await Api.GetEnvironmentAsync(false, PageToken);

    /// <inheritdoc />
    protected override string MessageFor(ApiException exception) =>
        exception?.Status == 403 ? "Only the administrator, the account that set this server up, sees the Environment page." : base.MessageFor(exception!);

    private Task RefreshAsync() => RunAsync(async () => Data = await Api.GetEnvironmentAsync(true, PageToken));
}
