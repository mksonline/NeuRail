namespace NeuRail.Infrastructure.ApiKeys;

/// <summary>
/// The host list of an API key (R1.51, DEC-047): host names such as <c>api.openai.com</c>, or <c>*.example.com</c> for
/// every subdomain of <c>example.com</c> (not <c>example.com</c> itself), stored one per line in lower case and in their
/// ASCII (punycode) form. A pasted address keeps only its host.
/// </summary>
public static class ApiKeyHosts
{
    private const string Wildcard = "*.";

    /// <summary>Reads hosts typed by a person, one per line or separated by commas or spaces.</summary>
    /// <param name="text">The hosts as typed; empty means none.</param>
    /// <param name="hosts">The hosts, normalized and without duplicates.</param>
    /// <param name="problem">What is wrong, when it returns <see langword="false"/>.</param>
    /// <returns>Whether every host is valid and there are at most <see cref="Data.ApiKey.MaxHosts"/>.</returns>
    public static bool TryParse(string? text, out IReadOnlyList<string> hosts, out string? problem)
    {
        var found = new List<string>();
        hosts = found;
        problem = null;
        foreach (var part in (text ?? string.Empty).Split([',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Normalize(part) is not { } host)
            {
                problem = $"\"{(part.Length > 60 ? part[..60] + "…" : part)}\" isn't a host name. Write one like api.openai.com or *.example.com.";
                return false;
            }

            if (!found.Contains(host))
            {
                found.Add(host);
            }
        }

        if (found.Count > Data.ApiKey.MaxHosts)
        {
            problem = $"A key can be bound to at most {Data.ApiKey.MaxHosts} hosts.";
            return false;
        }

        return true;
    }

    /// <summary>Reads the stored list.</summary>
    /// <param name="stored">The hosts, one per line, or <see langword="null"/>.</param>
    /// <returns>The hosts.</returns>
    public static IReadOnlyList<string> Read(string? stored) =>
        string.IsNullOrWhiteSpace(stored) ? [] : stored.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Writes a list for storing, or <see langword="null"/> when it is empty.</summary>
    /// <param name="hosts">Normalized hosts.</param>
    /// <returns>The hosts, one per line.</returns>
    public static string? Write(IReadOnlyList<string> hosts) => hosts.Count == 0 ? null : string.Join('\n', hosts);

    /// <summary>Whether a key bound to <paramref name="hosts"/> may go to <paramref name="host"/>; a key without hosts goes nowhere.</summary>
    /// <param name="hosts">The key's hosts.</param>
    /// <param name="host">The target host, in its ASCII form, or <see langword="null"/> when unknown.</param>
    /// <returns>Whether it may.</returns>
    public static bool Allows(IReadOnlyList<string> hosts, string? host)
    {
        if (hosts.Count == 0 || string.IsNullOrEmpty(host))
        {
            return false;
        }

        host = host.ToLowerInvariant().TrimEnd('.');
        return hosts.Any(bound => bound.StartsWith(Wildcard, StringComparison.Ordinal)
            ? host.EndsWith(bound[1..], StringComparison.Ordinal) && host.Length > bound.Length - 1
            : string.Equals(bound, host, StringComparison.Ordinal));
    }

    private static string? Normalize(string text)
    {
        text = text.Trim();
        var wildcard = text.StartsWith(Wildcard, StringComparison.Ordinal);
        var name = wildcard ? text[Wildcard.Length..] : text;
        if (name.Contains("://", StringComparison.Ordinal))
        {
            if (wildcard || !Uri.TryCreate(name, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") || url.UserInfo.Length > 0)
            {
                return null;
            }

            name = url.Host;
        }

        if (name.Contains('*', StringComparison.Ordinal)
            || !Uri.TryCreate("https://" + name.TrimEnd('.'), UriKind.Absolute, out var parsed)
            || parsed.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || parsed.PathAndQuery != "/"
            || !parsed.IsDefaultPort
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || (wildcard && parsed.HostNameType != UriHostNameType.Dns))
        {
            return null;
        }

        var host = parsed.IdnHost.ToLowerInvariant();
        return wildcard ? Wildcard + host : host;
    }
}
