using System.Text.RegularExpressions;

namespace NeuRail.Engine;

/// <summary>
/// Masks text that looks like a secret before it leaves the server in a preview or a published result (R1.47 step 6,
/// R1.53): API keys of well-known providers, bearer tokens and private keys. Values passed between widgets are not
/// changed.
/// </summary>
internal static partial class SecretRedactor
{
    /// <summary>What a secret is replaced with.</summary>
    public const string Mask = "[redacted]";

    /// <summary>The shortest known secret replaced by value; shorter ones would mask ordinary text.</summary>
    public const int MinKnownLength = 4;

    /// <summary>Replaces the run's known secrets (the API key values it filled in), then every secret-looking part, with <see cref="Mask"/>.</summary>
    /// <param name="text">The text to show.</param>
    /// <param name="known">The secret values to replace wherever they appear.</param>
    /// <returns>The text with secrets masked.</returns>
    public static string Redact(string text, IReadOnlyCollection<string> known)
    {
        foreach (var secret in known.Where(secret => secret.Length >= MinKnownLength))
        {
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        }

        return Redact(text);
    }

    /// <summary>Replaces every secret-looking part of <paramref name="text"/> with <see cref="Mask"/>.</summary>
    /// <param name="text">The text to show.</param>
    /// <returns>The text with secrets masked; the same instance when nothing matched.</returns>
    public static string Redact(string text)
    {
        try
        {
            return Secrets().Replace(text, Mask);
        }
        catch (RegexMatchTimeoutException)
        {
            // Text that makes the pattern slow is not shown at all, rather than shown unredacted.
            return Mask;
        }
    }

    [GeneratedRegex(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----"
        + @"|\bsk-[A-Za-z0-9_\-]{16,}"
        + @"|\b[Bb]earer\s+[A-Za-z0-9\-._~+/]{16,}=*"
        + @"|\bAKIA[0-9A-Z]{16}\b"
        + @"|\bgh[pousr]_[A-Za-z0-9]{30,}"
        + @"|\bxox[abprs]-[A-Za-z0-9\-]{10,}"
        + @"|\bAIza[0-9A-Za-z_\-]{35}",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Secrets();
}
