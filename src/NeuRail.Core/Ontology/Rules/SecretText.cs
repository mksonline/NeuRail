using System.Text.RegularExpressions;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// Finds text that looks like a connection string, a credential or a secret, which an ontology never holds (spec §2
/// anti-goals, FCH7109): <c>Password=</c> and other connection-string keys, a URL with a user and password, and the
/// key shapes of well-known providers.
/// </summary>
/// <remarks>The provider key shapes match the Engine's redactor; the two move into one Core helper when a third needs them.</remarks>
internal static partial class SecretText
{
    /// <summary>Whether text looks like a secret.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it does; also when the text is too slow to check.</returns>
    public static bool LooksSecret(string text)
    {
        try
        {
            return Secrets().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    [GeneratedRegex(
        @"\b(?:password|pwd|user\s?id|uid|integrated\s+security|trusted_connection|account\s?key|shared\s?access\s?key)\s*="
        + @"|\b(?:server|data\s+source|initial\s+catalog|database|host|address)\s*=[^;\r\n]*;"
        + @"|\b[a-z][a-z0-9+.\-]*://[^\s/:@]+:[^\s/@]+@"
        + @"|\b(?:api[_\-]?key|secret|access[_\-]?key|token|client[_\-]?secret)\s*[:=]\s*(?=\S*\d)(?=\S*[a-z])\S{12,}"
        + @"|-----BEGIN [A-Z ]*PRIVATE KEY-----"
        + @"|\bsk-[A-Za-z0-9_\-]{16,}"
        + @"|\bbearer\s+[A-Za-z0-9\-._~+/]{16,}"
        + @"|\bAKIA[0-9A-Z]{16}\b"
        + @"|\bgh[pousr]_[A-Za-z0-9]{30,}"
        + @"|\bxox[abprs]-[A-Za-z0-9\-]{10,}"
        + @"|\bAIza[0-9A-Za-z_\-]{35}",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex Secrets();
}
