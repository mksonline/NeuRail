using System.Collections.Concurrent;
using System.Net.Mail;
using NeuRail.Infrastructure.Mail;
using NeuRail.Web.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// The account mail queue and its worker (R1.45, DEC-037): reset codes can't crowd out change notices, and a failed
/// send is logged without an address or a code while the worker goes on.
/// </summary>
public sealed class AccountMailTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TryEnqueue_ResetCodesPastTheirLimit_AreDroppedButNoticesStillFit()
    {
        var queue = new AccountMailQueue();
        for (var index = 0; index < AccountMailQueue.ResetCodeLimit; index++)
        {
            Assert.True(queue.TryEnqueue(new ResetCodeJob("ada", null)));
        }

        Assert.False(queue.TryEnqueue(new ResetCodeJob("ada", null)));
        for (var index = AccountMailQueue.ResetCodeLimit; index < AccountMailQueue.Capacity; index++)
        {
            Assert.True(queue.TryEnqueue(new NoticeJob("ada@neurail.test", "Subject", "Body")));
        }

        Assert.False(queue.TryEnqueue(new NoticeJob("ada@neurail.test", "Subject", "Body")));
    }

    [Fact]
    public async Task RunAsync_SendFails_LogsWithoutTheAddressAndGoesOn()
    {
        var mail = new RecordingMailSender
        {
            Failure = new MailNotSentException(
                "The email couldn't be sent.",
                new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, "ada@neurail.test", "5.1.1 <ada@neurail.test>: Recipient address rejected")),
        };
        var logs = new ConcurrentQueue<string>();
        var worker = Worker(mail, logs);

        await worker.RunAsync(new NoticeJob("ada@neurail.test", "Your password changed", "Body"), Ct);
        mail.Failure = null;
        await worker.RunAsync(new NoticeJob("ada@neurail.test", "Your password changed", "Body"), Ct);

        var log = Assert.Single(logs);
        Assert.Contains("NoticeJob", log, StringComparison.Ordinal);
        Assert.Contains("MailboxUnavailable", log, StringComparison.Ordinal);
        Assert.DoesNotContain("ada@", log, StringComparison.Ordinal);
        Assert.Single(mail.Sent);
    }

    [Fact]
    public async Task RunAsync_AppStopping_LogsNothing()
    {
        var mail = new RecordingMailSender { Failure = new OperationCanceledException() };
        var logs = new ConcurrentQueue<string>();
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        await Worker(mail, logs).RunAsync(new NoticeJob("ada@neurail.test", "Subject", "Body"), stopped.Token).ContinueWith(_ => { }, TaskScheduler.Default);

        Assert.Empty(logs);
    }

    private static AccountMailWorker Worker(IMailSender mail, ConcurrentQueue<string> logs)
    {
        var services = new ServiceCollection().AddSingleton(mail).BuildServiceProvider();
        return new AccountMailWorker(new AccountMailQueue(), services.GetRequiredService<IServiceScopeFactory>(), new ListLogger(logs));
    }

    private sealed class ListLogger(ConcurrentQueue<string> logs) : ILogger<AccountMailWorker>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Enqueue(formatter(state, exception) + exception);
    }
}
