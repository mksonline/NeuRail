using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Client.Tests;

/// <summary>The client's service registrations, which the browser and the server's prerendering share.</summary>
public sealed class ClientServiceCollectionExtensionsTests
{
    [Fact]
    public void AddNeuRailClient_BaseAddress_RegistersTheTypedApiOverIt()
    {
        var services = new ServiceCollection();
        services.AddSingleton<AntiforgeryStateProvider>(new FakeAntiforgery(null));

        services.AddNeuRailClient(new Uri("https://neurail.test/"));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.IsType<NeuRailApi>(scope.ServiceProvider.GetRequiredService<INeuRailApi>());
        Assert.Equal(new Uri("https://neurail.test/"), scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress);
    }

    [Fact]
    public void AddNeuRailClient_NoServices_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ClientServiceCollectionExtensions.AddNeuRailClient(null!, new Uri("https://neurail.test/")));
    }
}
