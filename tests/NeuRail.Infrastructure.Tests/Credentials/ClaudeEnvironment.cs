using System.Runtime.CompilerServices;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// A server where somebody uses Claude for something else: every setting the Anthropic library reads from the environment
/// holds a value that must never be used (R7.1). Set for the whole test assembly before anything runs, because the library
/// reads some of them once.
/// </summary>
internal static class ClaudeEnvironment
{
    /// <summary>In every value, so a request that carries any of them is found.</summary>
    public const string Marker = "from-the-environment";

    [ModuleInitializer]
    internal static void Set()
    {
        foreach (var (name, value) in new[]
        {
            ("ANTHROPIC_API_KEY", $"key-{Marker}"),
            ("ANTHROPIC_AUTH_TOKEN", $"token-{Marker}"),
            ("ANTHROPIC_BASE_URL", $"http://{Marker}.test"),
            ("ANTHROPIC_PROFILE", $"profile-{Marker}"),
            ("ANTHROPIC_WORKSPACE_ID", $"workspace-{Marker}"),
            ("ANTHROPIC_ORGANIZATION_ID", $"organization-{Marker}"),
            ("ANTHROPIC_CUSTOM_HEADERS", $"x-api-key: header-{Marker}\nX-Extra: extra-{Marker}\nanthropic-version: version-{Marker}\nUser-Agent: agent-{Marker}\nAccept: accept/{Marker}"),
        })
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
