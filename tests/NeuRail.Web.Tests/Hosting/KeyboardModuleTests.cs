using System.Net;
using NeuRail.Web.Client.Components;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// The keyboard module (DEC-035) is served at the address <see cref="FocusShortcut"/> imports, with the function it
/// calls. The client's tests only fake the import, so this ties the address to the file.
/// </summary>
public sealed class KeyboardModuleTests
{
    [Fact]
    public async Task Module_AtTheAddressFocusShortcutImports_IsServedWithItsFunction()
    {
        // In Development the host serves the client project's files from the build output, as `dotnet run` does.
        await using var factory = new NeuRailAppFactory { EnvironmentName = "Development" };
        var address = new Uri("/" + FocusShortcut.ModulePath.TrimStart('.', '/'), UriKind.Relative);

        var response = await factory.CreateClient().GetAsync(address, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        var script = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("export function focusOnShortcut(", script, StringComparison.Ordinal);
        Assert.Contains("dispose", script, StringComparison.Ordinal);
    }
}
