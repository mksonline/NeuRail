using System.Text;
using NeuRail.Engine;
using NeuRail.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Hosting;

/// <summary><c>Flowchemy:Limits:WidgetTimeouts</c> (DEC-143): how it is written, and what the start says about a mistake.</summary>
public sealed class WidgetTimeoutSettingTests
{
    private const string Key = "Flowchemy:Limits:WidgetTimeouts:";

    [Fact]
    public void WidgetTimeouts_FromAJsonFile_BindIdsWithADotAndADash()
    {
        using var json = new MemoryStream(Encoding.UTF8.GetBytes(
            """{ "Flowchemy": { "Limits": { "WidgetTimeouts": { "flowchemy.agent": 900, "flowchemy.llm-chat": 60 } } } }"""));

        AssertBound(new ConfigurationBuilder().AddJsonStream(json));
    }

    [Fact]
    public void WidgetTimeouts_FromTheCommandLine_BindIdsWithADotAndADash() =>
        AssertBound(new ConfigurationBuilder().AddCommandLine([$"--{Key}flowchemy.agent=900", $"--{Key}flowchemy.llm-chat", "60"]));

    [Fact]
    public void WidgetTimeouts_FromEnvironmentVariables_BindIdsWithADotAndADash()
    {
        // Real variables of this process, behind a prefix no other test reads.
        const string prefix = "NEURAIL_TIMEOUT_TEST_";
        string[] names = [$"{prefix}Flowchemy__Limits__WidgetTimeouts__flowchemy.agent", $"{prefix}Flowchemy__Limits__WidgetTimeouts__flowchemy.llm-chat"];
        try
        {
            Environment.SetEnvironmentVariable(names[0], "900");
            Environment.SetEnvironmentVariable(names[1], "60");

            AssertBound(new ConfigurationBuilder().AddEnvironmentVariables(prefix));
        }
        finally
        {
            Environment.SetEnvironmentVariable(names[0], null);
            Environment.SetEnvironmentVariable(names[1], null);
        }
    }

    [Fact]
    public async Task Start_WidgetTimeouts_ReachTheEngineAndWarnOnlyAboutAnUnknownType()
    {
        await using var factory = new NeuRailAppFactory
        {
            Settings = new() { [$"{Key}Flowchemy.Agent"] = "900", [$"{Key}flowchemy.agnet"] = "60" },
        };

        var options = factory.Services.GetRequiredService<EngineOptions>();

        Assert.Equal((900, 120, 600), (options.WidgetTimeouts["flowchemy.agent"], options.WidgetTimeoutSeconds, options.ToolLoopTimeoutSeconds));
        var warning = Assert.Single(factory.Logs, line => line.Contains("WidgetTimeouts", StringComparison.Ordinal));
        Assert.Contains("names flowchemy.agnet, but no widget has that type id", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_NoWidgetTimeouts_ChangesNothing()
    {
        await using var factory = new NeuRailAppFactory();

        Assert.Empty(factory.Services.GetRequiredService<EngineOptions>().WidgetTimeouts);
        Assert.DoesNotContain(factory.Logs, line => line.Contains("WidgetTimeouts", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0", "gives \"flowchemy.agent\" 0 seconds. Write a whole number of seconds, at least 1")]
    [InlineData("15m", "Flowchemy:Limits:WidgetTimeouts:flowchemy.agent is \"15m\". Write a whole number of seconds")]
    [InlineData("90.5", "is \"90.5\". Write a whole number of seconds")]
    [InlineData("", "is \"\". Write a whole number of seconds")]
    public async Task Start_BadWidgetTimeout_StopsWithTheSettingAndTheValue(string value, string expected)
    {
        await using var factory = new NeuRailAppFactory { Settings = new() { [$"{Key}flowchemy.agent"] = value } };

        var exception = Assert.ThrowsAny<Exception>(() => factory.Services);

        Assert.Contains(expected, exception.ToString(), StringComparison.Ordinal);
    }

    private static void AssertBound(IConfigurationBuilder builder)
    {
        // As NeuRailHost reads it.
        var limits = builder.Build().GetSection("Flowchemy:Limits").Get<NeuRailLimits>()!;

        Assert.Equal(2, limits.WidgetTimeouts.Count);
        Assert.Equal((900, 60), (limits.WidgetTimeouts["flowchemy.agent"], limits.WidgetTimeouts["flowchemy.llm-chat"]));
    }
}
