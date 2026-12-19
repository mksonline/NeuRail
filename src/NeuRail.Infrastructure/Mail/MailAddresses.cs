using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;

namespace NeuRail.Infrastructure.Mail;

/// <summary>
/// Email addresses as NeuRail accepts them: a bare address such as <c>ada@example.com</c>, never a display name
/// with an address in angle brackets, so what a user types can't put text into a header of the mail the server sends
/// (DEC-036).
/// </summary>
public static class MailAddresses
{
    /// <summary>The longest address accepted, as in Identity's schema.</summary>
    public const int MaxLength = 256;

    /// <summary>Checks an address and returns it trimmed.</summary>
    /// <param name="input">What the user typed.</param>
    /// <param name="address">The bare address, when it is one.</param>
    /// <returns><see langword="true"/> when <paramref name="input"/> is a bare address of at most <see cref="MaxLength"/> characters.</returns>
    public static bool TryNormalize(string? input, [NotNullWhen(true)] out string? address)
    {
        address = null;
        var trimmed = input?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength
            || !MailAddress.TryCreate(trimmed, out var parsed) || parsed.DisplayName.Length > 0 || parsed.Address != trimmed)
        {
            return false;
        }

        address = parsed.Address;
        return true;
    }
}
