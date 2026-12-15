using System.Text.RegularExpressions;

namespace NeuRail.Core.Model;

/// <summary>The id rules of the workflow format.</summary>
internal static partial class Identifiers
{
    /// <summary>Returns whether <paramref name="value"/> is a valid workflow or widget id: lowercase letters, digits and <c>-</c>, 1 to 64 characters.</summary>
    public static bool IsValidId(string value) => IdPattern().IsMatch(value);

    /// <summary>Returns whether <paramref name="value"/> is a valid port id: a camelCase name of 1 to 64 letters and digits.</summary>
    public static bool IsValidPortId(string value) => PortIdPattern().IsMatch(value);

    /// <summary>
    /// Returns whether <paramref name="value"/> is a valid widget type id: two or more dot-separated segments of
    /// lowercase letters, digits and <c>-</c>, such as <c>flowchemy.text-input</c>, at most 100 characters.
    /// </summary>
    public static bool IsValidTypeId(string? value) => value is { Length: <= 100 } && TypeIdPattern().IsMatch(value);

    [GeneratedRegex(@"^[a-z0-9-]+(\.[a-z0-9-]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypeIdPattern();

    [GeneratedRegex(@"^[a-z0-9-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[a-z][A-Za-z0-9]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PortIdPattern();
}
