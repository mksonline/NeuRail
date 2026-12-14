using System.Threading.Channels;

namespace NeuRail.Web.Hosting;

/// <summary>
/// Account email that is sent after the request has been answered (R1.45, DEC-037): password reset codes asked for on
/// the sign-in page, so the page answers equally fast whether or not an account matches, and change notices, so a
/// slow mail server never holds up a change. At most <see cref="Capacity"/> jobs wait; more are dropped. Reset codes,
/// which anyone can ask for, are taken only while fewer than <see cref="ResetCodeLimit"/> jobs wait, so a flood of
/// them can't crowd out the notices that warn an owner of a change.
/// </summary>
internal sealed class AccountMailQueue
{
    /// <summary>The most jobs that wait at once.</summary>
    public const int Capacity = 100;

    /// <summary>A reset code is dropped once this many jobs wait.</summary>
    public const int ResetCodeLimit = Capacity / 2;

    private readonly Channel<AccountMailJob> _channel = Channel.CreateBounded<AccountMailJob>(
        // Wait, not DropWrite: with Wait, TryWrite answers false when full; with DropWrite it answers true and drops.
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    /// <summary>The jobs, for the worker.</summary>
    public ChannelReader<AccountMailJob> Reader => _channel.Reader;

    /// <summary>Queues a job.</summary>
    /// <param name="job">The job.</param>
    /// <returns><see langword="false"/> when the queue is full, or too full for a reset code, and the job was dropped.</returns>
    public bool TryEnqueue(AccountMailJob job) =>
        (job is not ResetCodeJob || _channel.Reader.Count < ResetCodeLimit) && _channel.Writer.TryWrite(job);
}

/// <summary>A queued account email.</summary>
internal abstract record AccountMailJob;

/// <summary>Sends a password reset code if the email or user name matches an account with a confirmed email.</summary>
/// <param name="Identifier">What was typed on the sign-in page's Forgot password? form.</param>
/// <param name="IpAddress">The client address, for the audit log.</param>
internal sealed record ResetCodeJob(string Identifier, string? IpAddress) : AccountMailJob;

/// <summary>A notice of an account change, with fixed text.</summary>
/// <param name="To">The confirmed address it goes to.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Body">The text.</param>
internal sealed record NoticeJob(string To, string Subject, string Body) : AccountMailJob;
