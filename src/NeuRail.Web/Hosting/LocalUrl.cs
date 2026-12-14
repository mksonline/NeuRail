using System.Diagnostics.CodeAnalysis;

namespace NeuRail.Web.Hosting;

/// <summary>Checks that a return address stays on this site, so the sign-in page can't send people elsewhere.</summary>
internal static class LocalUrl
{
    /// <summary>
    /// Whether <paramref name="url"/> is a path on this site: <c>/</c> alone, or <c>/</c> followed by anything but
    /// <c>/</c> or <c>\</c>, with no control characters. Browsers drop tabs and line breaks from addresses, which would
    /// turn <c>/\t/evil.example</c> into the protocol-relative <c>//evil.example</c>.
    /// </summary>
    /// <param name="url">The address to check.</param>
    /// <returns><see langword="true"/> when the address is local.</returns>
    public static bool IsLocal([NotNullWhen(true)] string? url) =>
        url is "/" or ['/', not '/' and not '\\', ..] && !url.Any(char.IsControl);

    /// <summary>Returns <paramref name="url"/> when it is local, otherwise <c>/</c>.</summary>
    /// <param name="url">The address to check.</param>
    /// <returns>A local address.</returns>
    public static string OrRoot(string? url) => IsLocal(url) ? url : "/";
}
