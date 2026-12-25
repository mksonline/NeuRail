using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tools;

/// <summary>A declared input or output of a tool.</summary>
/// <param name="Name">Its name: a lowercase letter, then letters and digits (the named-input rule), unique in the tool whatever its case.</param>
/// <param name="Description">What it holds, at most 200 characters.</param>
public sealed record ToolPort(string Name, string? Description);

/// <summary>
/// Reads, checks and writes a tool's declarations (R1.37): its inputs and outputs, and the environment variables that
/// receive API keys. Also computes the hash a project confirms (DEC-033).
/// </summary>
public static partial class ToolDeclarations
{
    /// <summary>The most inputs or outputs a tool declares.</summary>
    public const int MaxPorts = 20;

    /// <summary>The most environment variables a tool declares.</summary>
    public const int MaxEnvironment = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Reads declared ports from their stored JSON; a broken value reads as none.</summary>
    /// <param name="json">The stored JSON.</param>
    /// <returns>The ports.</returns>
    public static IReadOnlyList<ToolPort> ReadPorts(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<ToolPort>>(json ?? "[]", Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Reads the environment declaration (variable name → API key name); a broken value reads as none.</summary>
    /// <param name="json">The stored JSON.</param>
    /// <returns>The declaration.</returns>
    public static IReadOnlyDictionary<string, string> ReadEnvironment(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json ?? "{}", Json) ?? [];
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>The JSON to store for ports.</summary>
    /// <param name="ports">The ports.</param>
    /// <returns>The JSON.</returns>
    public static string Write(IEnumerable<ToolPort> ports) => JsonSerializer.Serialize(ports.ToList(), Json);

    /// <summary>The JSON to store for the environment declaration.</summary>
    /// <param name="environment">The declaration.</param>
    /// <returns>The JSON.</returns>
    public static string Write(IReadOnlyDictionary<string, string> environment) =>
        JsonSerializer.Serialize(environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal), Json);

    /// <summary>Checks ports: names follow the variable rule and are unique; descriptions are short.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="what">"input" or "output", for messages.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? CheckPorts(IReadOnlyList<ToolPort>? ports, string what)
    {
        if (ports is null)
        {
            return null;
        }

        if (ports.Count > MaxPorts)
        {
            return $"A tool declares at most {MaxPorts} {what}s.";
        }

        // The rule of named inputs ("+ input", DEC-045), so each declared input can be one on Run Tool.
        if (ports.FirstOrDefault(port => port.Name is null || !PortName().IsMatch(port.Name)) is { } invalid)
        {
            return $"The {what} \"{invalid.Name}\": start with a lowercase letter, then use letters and digits only (at most 64), for example text.";
        }

        if (ports.GroupBy(port => port.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            return $"Two {what}s are named \"{twice.Key}\".";
        }

        return ports.Any(port => port.Description is { Length: > 200 } || port.Description?.Any(char.IsControl) == true)
            ? $"Keep each {what}'s description to 200 characters on one line."
            : null;
    }

    /// <summary>Checks the environment declaration: upper-case variable names, and API key names.</summary>
    /// <param name="environment">The declaration.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? CheckEnvironment(IReadOnlyDictionary<string, string>? environment)
    {
        if (environment is null)
        {
            return null;
        }

        if (environment.Count > MaxEnvironment)
        {
            return $"A tool declares at most {MaxEnvironment} environment variables.";
        }

        if (environment.Keys.FirstOrDefault(name => !IsVariableName(name)) is { } variable)
        {
            return $"\"{variable}\" isn't an environment variable name: use upper-case letters, digits and _, starting with a letter (at most 64).";
        }

        return environment.Values.FirstOrDefault(key => !ReferenceNames.IsValid(key)) is { } key ? $"\"{key}\" isn't an API key name. {ReferenceNames.Rule}" : null;
    }

    /// <summary>
    /// The hash of what a tool runs and may reach: its language, script, network permission and environment
    /// declaration. A project confirms a tool for this hash, so any change to them asks again (DEC-033). "Only reads" is
    /// part of it when it is on (DEC-138): turning it on asks again, and a tool confirmed before the setting existed keeps
    /// its hash. The language comes first otherwise, so the two forms can't be mistaken for each other.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <returns>The SHA-256, hex.</returns>
    public static string Hash(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var text = string.Join('\n', tool.Language, tool.AllowNetwork, Write(ReadEnvironment(tool.Environment)), tool.Script);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tool.OnlyReads ? "only-reads\n" + text : text)));
    }

    // Environment names that a tool may set: never ones that change how the interpreter or system behaves.
    private static bool IsVariableName(string name) =>
        name is { Length: > 0 and <= 64 } && char.IsAsciiLetterUpper(name[0]) && name.All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character) || character == '_')
        && !Reserved.Contains(name) && !name.StartsWith("PYTHON", StringComparison.Ordinal) && !name.StartsWith("DOTNET_", StringComparison.Ordinal)
        && !name.StartsWith("PS", StringComparison.Ordinal) && !name.StartsWith("LD_", StringComparison.Ordinal) && !name.StartsWith("DYLD_", StringComparison.Ordinal);

    // The named-input rule of Core's project validator (a lowercase letter, then letters and digits, at most 64).
    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z][A-Za-z0-9]{0,63}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex PortName();

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "PATH", "PATHEXT", "HOME", "USERPROFILE", "TEMP", "TMP", "TMPDIR", "SYSTEMROOT", "WINDIR", "COMSPEC", "APPDATA", "LOCALAPPDATA",
        "LANG", "LC_ALL", "SHELL", "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "ALL_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "REQUESTS_CA_BUNDLE",
        "POWERSHELL_TELEMETRY_OPTOUT", "POWERSHELL_UPDATECHECK",
    };
}
