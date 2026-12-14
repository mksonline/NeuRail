using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using NeuRail.Infrastructure.Mail;

namespace NeuRail.Web.Tests;

/// <summary>Records the mail the server sends instead of sending it, so tests can read the codes.</summary>
public sealed partial class RecordingMailSender : IMailSender
{
    private readonly ConcurrentQueue<SentMail> _sent = new();
    private readonly SemaphoreSlim _arrived = new(0);

    /// <summary>Whether the server may send mail; tests of a server without email turn it off.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Thrown by every send when set, as a failing mail server would.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Every message sent, oldest first.</summary>
    public IReadOnlyCollection<SentMail> Sent => _sent;

    /// <inheritdoc />
    public Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("Email isn't set up on this server.");
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        _sent.Enqueue(new SentMail(to, subject, body));
        _arrived.Release();
        return Task.CompletedTask;
    }

    /// <summary>Waits for a message, which the mail queue may send a moment after the request.</summary>
    /// <param name="match">Which message.</param>
    /// <returns>The first matching message.</returns>
    public async Task<SentMail> WaitForAsync(Func<SentMail, bool> match)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (_sent.FirstOrDefault(match) is { } mail)
            {
                return mail;
            }

            await _arrived.WaitAsync(timeout.Token);
        }
    }
}

/// <summary>A message the server sent.</summary>
/// <param name="To">The recipient.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Body">The text.</param>
public sealed partial record SentMail(string To, string Subject, string Body)
{
    /// <summary>The 6-digit code in the text, or an empty string.</summary>
    public string Code => SixDigits().Match(Body).Value;

    [GeneratedRegex(@"\b[0-9]{6}\b")]
    private static partial Regex SixDigits();
}
