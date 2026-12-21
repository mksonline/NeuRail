using NeuRail.Infrastructure;
using NeuRail.Web.Hosting;

// The container's health check runs this same program with --health-check instead of a server (DEC-063).
if (args.Contains(HealthCheck.Switch))
{
    return await HealthCheck.RunAsync(args, Console.Out);
}

var builder = WebApplication.CreateBuilder(args);
builder.AddNeuRail();

var app = builder.Build();
await app.Services.InitializeNeuRailStorageAsync();
app.UseNeuRail();
await app.RunAsync();
return 0;

/// <summary>The web host's entry point. Public so the integration tests can start it with WebApplicationFactory.</summary>
public sealed partial class Program;
