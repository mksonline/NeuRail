namespace NeuRail.Infrastructure.Data;

/// <summary>A security-relevant event, such as a sign-in or a credential change. It never contains a secret.</summary>
public sealed class AuditEvent
{
    /// <summary>The longest event type.</summary>
    public const int MaxTypeLength = 64;

    /// <summary>The longest subject the audit log keeps; longer ones, such as an oversized sign-in email, are cut.</summary>
    public const int MaxSubjectLength = 256;

    /// <summary>The longest details the audit log keeps.</summary>
    public const int MaxDetailsLength = 1000;

    /// <summary>The longest user id kept as an actor, here and on projects, workflows and runs.</summary>
    public const int MaxUserIdLength = 450;

    /// <summary>The event id.</summary>
    public long Id { get; set; }

    /// <summary>When it happened (UTC).</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>What happened, one of the <see cref="Audit.AuditEventTypes"/>.</summary>
    public required string Type { get; set; }

    /// <summary>The user involved, if known.</summary>
    public string? UserId { get; set; }

    /// <summary>The workspace involved, if any.</summary>
    public Guid? WorkspaceId { get; set; }

    /// <summary>What it happened to, such as a credential name or a sign-in email; never a secret.</summary>
    public string? Subject { get; set; }

    /// <summary>
    /// More about the event as a small JSON object of ids, hashes, counts and statuses (R4.10), such as a run's id and its
    /// workflow's hash; never a name, a prompt, a value or file content.
    /// </summary>
    public string? Details { get; set; }

    /// <summary>The client address of the request, if known.</summary>
    public string? IpAddress { get; set; }
}
