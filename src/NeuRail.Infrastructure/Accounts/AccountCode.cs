namespace NeuRail.Infrastructure.Accounts;

/// <summary>
/// The current 6-digit code of one account for one purpose, such as resetting the password (DEC-037). The code is kept
/// encrypted with Data Protection together with the full purpose it was sent for (for an email change, the new
/// address), so a copied database alone gives nothing away. There is one row per account and purpose: a new code
/// replaces the old one, and the row also counts the codes sent, to limit how often an account can be emailed.
/// </summary>
public sealed class AccountCode
{
    /// <summary>The longest purpose name the table keeps.</summary>
    public const int MaxPurposeLength = 32;

    /// <summary>The row id.</summary>
    public int Id { get; set; }

    /// <summary>The account.</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>What the code is for, one of <see cref="AccountCodePurposes"/>.</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary>The encrypted code and full purpose, or <see langword="null"/> once it was used, burned or never sent.</summary>
    public string? ProtectedCode { get; set; }

    /// <summary>The account's security stamp when the code was sent; a code stops working when the stamp changes.</summary>
    public string? SecurityStamp { get; set; }

    /// <summary>When the code stops working (UTC).</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Wrong tries since the code was sent; the code is burned at <see cref="AccountCodeStore.MaxFailedAttempts"/>.</summary>
    public int FailedAttempts { get; set; }

    /// <summary>When the last code was sent (UTC).</summary>
    public DateTime LastSentAt { get; set; }

    /// <summary>When the current hour of sending began (UTC).</summary>
    public DateTime WindowStartedAt { get; set; }

    /// <summary>Codes sent since <see cref="WindowStartedAt"/>.</summary>
    public int SentInWindow { get; set; }
}
