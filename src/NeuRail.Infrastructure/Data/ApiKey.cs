namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace API key (R1.39, owner decision Q19, DEC-042): a secret that widgets refer to as <c>$api:Name</c>. Its
/// value is stored only encrypted (<see cref="Vaults.ApiKeyVault"/>) and never leaves the server; the name can't
/// change, the value can be replaced.
/// </summary>
public sealed class ApiKey : IWorkspaceOwned
{
    /// <summary>The longest name; the name rule lives with the reference parser.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest value, in characters, before encryption.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>The most hosts a key may be bound to.</summary>
    public const int MaxHosts = 20;

    /// <summary>The longest stored host list, one host per line.</summary>
    public const int MaxHostsLength = MaxHosts * 254;

    /// <summary>The key id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name, unique in the workspace whatever its case (the column compares without case).</summary>
    public required string Name { get; set; }

    /// <summary>An optional description, not secret, to tell keys apart.</summary>
    public string? Description { get; set; }

    /// <summary>The value, encrypted by <see cref="Vaults.ApiKeyVault"/>.</summary>
    public required string ProtectedValue { get; set; }

    /// <summary>When the key was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the key last changed, its description or its value (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>When the value was last set (UTC).</summary>
    public DateTime ValueSetAt { get; set; }

    /// <summary>
    /// The hosts the key may go to, one per line, in lower case (R1.51, DEC-047): <c>api.openai.com</c>, or
    /// <c>*.example.com</c> for every subdomain. A key without hosts (only keys saved before M6) goes nowhere until hosts are added.
    /// </summary>
    public string? Hosts { get; set; }

    /// <summary>The most uses per minute, or no limit.</summary>
    public int? RequestsPerMinute { get; set; }

    /// <summary>The most uses per calendar month (UTC), or no limit.</summary>
    public int? RequestsPerMonth { get; set; }

    /// <summary>The start of the minute <see cref="MinuteUses"/> counts (UTC).</summary>
    public DateTime MinuteStart { get; set; }

    /// <summary>The uses in the minute that started at <see cref="MinuteStart"/>.</summary>
    public int MinuteUses { get; set; }

    /// <summary>The month <see cref="MonthUses"/> counts, as <c>yyyy-MM</c>.</summary>
    public string? Month { get; set; }

    /// <summary>The uses in <see cref="Month"/>.</summary>
    public int MonthUses { get; set; }
}
