using NeuRail.Infrastructure;
using NeuRail.Web.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.AddNeuRail();

var app = builder.Build();
await app.Services.InitializeNeuRailStorageAsync();
app.UseNeuRail();
await app.RunAsync();

/// <summary>The web host's entry point. Public so the integration tests can start it with WebApplicationFactory.</summary>
public sealed partial class Program;
