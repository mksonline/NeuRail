using NeuRail.Infrastructure.Mail;

namespace NeuRail.Web.Hosting;

/// <summary>
/// Sends the queued account email, one job at a time, each in a scope of its own. A failed job is logged without its
/// address or code and the worker goes on; the person can ask again.
/// </summary>
/// <param name="queue">The queue.</param>
/// <param name="scopes">Creates a scope per job.</param>
/// <param name="logger">The log.</param>
internal sealed class AccountMailWorker(AccountMailQueue queue, IServiceScopeFactory scopes, ILogger<AccountMailWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await RunAsync(job, stoppingToken);
        }
    }

    /// <summary>Runs one job; failures are logged, not thrown.</summary>
    /// <param name="job">The job.</param>
    /// <param name="cancellationToken">Stops the job when the app stops.</param>
    /// <returns>A task that completes when the job is done or failed.</returns>
    internal async Task RunAsync(AccountMailJob job, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            switch (job)
            {
                case ResetCodeJob request:
                    await scope.ServiceProvider.GetRequiredService<AccountService>().SendResetCodeAsync(request, cancellationToken);
                    break;
                case NoticeJob notice:
                    await scope.ServiceProvider.GetRequiredService<IMailSender>().SendAsync(notice.To, notice.Subject, notice.Body, cancellationToken);
                    break;
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The job and exception types only: the log never holds an address or a code, and a mail server's
            // answer often repeats the address.
            logger.LogWarning("An account email ({Job}) couldn't be sent: {Failure}", job.GetType().Name, MailNotSentException.Describe(exception));
        }
    }
}
