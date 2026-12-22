using System.Text.RegularExpressions;

namespace NeuRail.Core.Security;

/// <summary>
/// The one set of secret patterns (DEC-080). <see cref="LooksSecret"/> finds text that looks like a connection string,
/// a credential or a secret, which an ontology never holds (spec §2 anti-goals, FCH7109). <see cref="Redact(string)"/>
/// masks secret-looking parts before text leaves the server in a preview, a trace or a published result (R1.47 step 6,
/// R1.53). Both are built from the same key shapes of well-known providers; detection also knows connection-string
/// keys and URLs with a password, which redaction leaves alone because ordinary text has them too.
/// </summary>
public static partial class SecretText
{
    /// <summary>What a secret is replaced with.</summary>
    public const string Mask = "[redacted]";

    /// <summary>The shortest known secret replaced by value; shorter ones would mask ordinary text.</summary>
    public const int MinKnownLength = 4;

    // The key shapes of well-known providers, shared by both patterns: OpenAI-style, AWS, GitHub, Slack and Google keys.
    private const string ProviderKeys =
        @"\bsk-[A-Za-z0-9_\-]{16,}"
        + @"|\bAKIA[0-9A-Z]{16}\b"
        + @"|\bgh[pousr]_[A-Za-z0-9]{30,}"
        + @"|\bxox[abprs]-[A-Za-z0-9\-]{10,}"
        + @"|\bAIza[0-9A-Za-z_\-]{35}";

    /// <summary>Whether text looks like a secret.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it does; also when the text is too slow to check.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static bool LooksSecret(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Detect().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// Whether text holds a secret someone typed or pasted (DEC-109): a provider key, a bearer token, a private key, a
    /// URL with a password, or a key, secret, token or password with a value. Narrower than <see cref="LooksSecret"/>,
    /// which also matches the words of a connection string with no value (<c>uid =</c>, <c>host = …;</c>) and so would
    /// flag an ordinary query or prompt.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it does; also when the text is too slow to check.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static bool HoldsTypedSecret(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Typed().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>Replaces known secrets (such as the API key values a run filled in), then every secret-looking part, with <see cref="Mask"/>.</summary>
    /// <param name="text">The text to show.</param>
    /// <param name="known">The secret values to replace wherever they appear; those shorter than <see cref="MinKnownLength"/> are ignored.</param>
    /// <returns>The text with secrets masked.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="known"/> is <see langword="null"/>.</exception>
    public static string Redact(string text, IReadOnlyCollection<string> known)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(known);
        foreach (var secret in known.Where(secret => secret.Length >= MinKnownLength))
        {
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        }

        return Redact(text);
    }

    /// <summary>Replaces every secret-looking part of <paramref name="text"/> with <see cref="Mask"/>.</summary>
    /// <param name="text">The text to show.</param>
    /// <returns>The text with secrets masked; the same instance when nothing matched; only <see cref="Mask"/> when the text is too slow to check.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Shown().Replace(text, Mask);
        }
        catch (RegexMatchTimeoutException)
        {
            // Text that makes the pattern slow is not shown at all, rather than shown unredacted.
            return Mask;
        }
    }

    [GeneratedRegex(
        @"\b(?:password|pwd|user\s?id|uid|integrated\s+security|trusted_connection|account\s?key|shared\s?access\s?key)\s*="
        + @"|\b(?:server|data\s+source|initial\s+catalog|database|host|address)\s*=[^;\r\n]*;"
        + @"|\b[a-z][a-z0-9+.\-]*://[^\s/:@]+:[^\s/@]+@"
        + @"|\b(?:api[_\-]?key|secret|access[_\-]?key|token|client[_\-]?secret)\s*[:=]\s*(?=\S*\d)(?=\S*[a-z])\S{12,}"
        + @"|-----BEGIN [A-Z ]*PRIVATE KEY-----"
        + @"|\bbearer\s+[A-Za-z0-9\-._~+/]{16,}"
        + "|" + ProviderKeys,
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex Detect();

    // A password needs a value that isn't a parameter, a reference or a placeholder (@p1, $var:x, :name, {{x}}, ?).
    [GeneratedRegex(
        @"\b(?:password|pwd|account\s?key|shared\s?access\s?key)\s*=\s*(?![@$:{?'""\s])[^;\s'""]{6,}"
        + @"|\b[a-z][a-z0-9+.\-]*://[^\s/:@]+:[^\s/@]+@"
        + @"|\b(?:api[_\-]?key|secret|access[_\-]?key|token|client[_\-]?secret)\s*[:=]\s*(?=\S*\d)(?=\S*[a-z])\S{12,}"
        + @"|-----BEGIN [A-Z ]*PRIVATE KEY-----"
        + @"|\bbearer\s+[A-Za-z0-9\-._~+/]{16,}"
        + "|" + ProviderKeys,
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex Typed();

    [GeneratedRegex(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----"
        + @"|\b[Bb]earer\s+[A-Za-z0-9\-._~+/]{16,}=*"
        + "|" + ProviderKeys,
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Shown();
}
