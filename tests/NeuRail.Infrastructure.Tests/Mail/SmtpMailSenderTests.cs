using System.Net;
using System.Net.Sockets;
using System.Text;
using NeuRail.Infrastructure.Mail;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Infrastructure.Tests.Mail;

/// <summary>Email through .NET's SMTP client (DEC-036): a server, a pickup folder, or not available at all.</summary>
public sealed class SmtpMailSenderTests : IDisposable
{
    private readonly string _folder = Path.Join(Path.GetTempPath(), "neurail-mail-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void IsAvailable_NothingSetUp_IsFalse() => Assert.False(Sender(new MailOptions()).IsAvailable);

    [Theory]
    [InlineData("smtp.example.com", null)]
    [InlineData(null, "mail")]
    public void IsAvailable_ServerOrFolder_IsTrue(string? host, string? folder) =>
        Assert.True(Sender(new MailOptions { Host = host, PickupDirectory = folder }).IsAvailable);

    [Fact]
    public async Task SendAsync_NotSetUp_Throws()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Sender(new MailOptions()).SendAsync("ada@neurail.test", "Code", "123456", TestContext.Current.CancellationToken));

        Assert.Equal("Email isn't set up on this server.", exception.Message);
    }

    [Theory]
    [InlineData("\"Anyone\" <ada@neurail.test>")]
    [InlineData("not an address")]
    public async Task SendAsync_NotABareAddress_Throws(string to)
    {
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => Sender(new MailOptions { PickupDirectory = _folder }).SendAsync(to, "Code", "Body", TestContext.Current.CancellationToken));

        Assert.Equal("to", exception.ParamName);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task SendAsync_ServerStalls_GivesUpAfterTheTimeout()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var time = new FakeTimeProvider();
        var sender = new SmtpMailSender(
            Options.Create(new MailOptions { Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, EnableSsl = false }), time);

        var sending = sender.SendAsync("ada@neurail.test", "Code", "Body", TestContext.Current.CancellationToken);
        using var connection = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        time.Advance(SmtpMailSender.SendTimeout);

        var exception = await Assert.ThrowsAsync<MailNotSentException>(() => sending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    [Theory]
    [InlineData(" ", "Subject", "Body")]
    [InlineData("ada@neurail.test", " ", "Body")]
    public async Task SendAsync_MissingAddressOrSubject_Throws(string to, string subject, string body) =>
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => Sender(new MailOptions { PickupDirectory = _folder }).SendAsync(to, subject, body, TestContext.Current.CancellationToken));

    [Fact]
    public async Task SendAsync_NoBody_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Sender(new MailOptions { PickupDirectory = _folder }).SendAsync("ada@neurail.test", "Subject", null!, TestContext.Current.CancellationToken));

    [Fact]
    public async Task SendAsync_PickupFolder_WritesTheMessageAsAnEmlFile()
    {
        var sender = Sender(new MailOptions { PickupDirectory = _folder, From = "NeuRail <no-reply@neurail.test>" });

        await sender.SendAsync("ada@neurail.test", "Your NeuRail code", "Your code is 123456.", TestContext.Current.CancellationToken);

        var mail = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_folder, "*.eml")), TestContext.Current.CancellationToken);
        Assert.Contains("To: ada@neurail.test", mail, StringComparison.Ordinal);
        Assert.Contains("From: \"NeuRail\" <no-reply@neurail.test>", mail, StringComparison.Ordinal);
        Assert.Contains("Subject: Your NeuRail code", mail, StringComparison.Ordinal);
        Assert.Contains("Your code is 123456.", mail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_PickupFolderAndServer_UsesTheFolder()
    {
        var sender = Sender(new MailOptions { PickupDirectory = _folder, Host = "smtp.invalid" });

        await sender.SendAsync("ada@neurail.test", "Code", "Body", TestContext.Current.CancellationToken);

        Assert.Single(Directory.GetFiles(_folder, "*.eml"));
    }

    [Fact]
    public async Task SendAsync_Server_DeliversTheMessage()
    {
        await using var server = new FakeSmtpServer();
        var sender = Sender(new MailOptions { Host = "127.0.0.1", Port = server.Port, EnableSsl = false, UserName = "neurail", Password = "not used" });

        await sender.SendAsync("ada@neurail.test", "Your NeuRail code", "Your code is 123456.", TestContext.Current.CancellationToken);

        var transcript = await server.TranscriptAsync();
        Assert.Contains("RCPT TO:<ada@neurail.test>", transcript, StringComparison.Ordinal);
        Assert.Contains("Subject: Your NeuRail code", transcript, StringComparison.Ordinal);
        Assert.Contains("Your code is 123456.", transcript, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_ServerUnreachable_ThrowsMailNotSentWithoutDetails()
    {
        // A port that was just free and now has nothing listening on it.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        listener.Dispose();
        var sender = Sender(new MailOptions { Host = "127.0.0.1", Port = port, EnableSsl = false });

        var exception = await Assert.ThrowsAsync<MailNotSentException>(
            () => sender.SendAsync("ada@neurail.test", "Code", "Body", TestContext.Current.CancellationToken));

        Assert.Equal(new MailNotSentException().Message, exception.Message);
        Assert.NotNull(exception.InnerException);
    }

    [Fact]
    public void MailNotSentException_WithMessage_KeepsIt() =>
        Assert.Equal("Nope.", new MailNotSentException("Nope.").Message);

    [Theory]
    [InlineData("not an address", 587, "Flowchemy:Mail:From")]
    [InlineData("NeuRail <no-reply@example.com>", 0, "Flowchemy:Mail:Port")]
    public void Options_Invalid_SayWhatToFix(string from, int port, string setting)
    {
        var services = new ServiceCollection().AddNeuRailInfrastructure();
        services.Configure<MailOptions>(options => (options.From, options.Port) = (from, port));
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<MailOptions>>().Value);

        Assert.Contains(setting, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_PasswordWithoutTlsToAnotherMachine_AreRefused()
    {
        var exception = Assert.Throws<OptionsValidationException>(() => ResolveOptions(new MailOptions { Host = "smtp.example.com", EnableSsl = false, UserName = "neurail" }));

        Assert.Contains("Flowchemy:Mail:EnableSsl", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("127.0.0.1", false, "neurail")]
    [InlineData("localhost", false, "neurail")]
    [InlineData("smtp.example.com", true, "neurail")]
    [InlineData("smtp.example.com", false, null)]
    public void Options_TlsOrThisMachineOrNoPassword_AreAccepted(string host, bool tls, string? userName) =>
        Assert.Equal(host, ResolveOptions(new MailOptions { Host = host, EnableSsl = tls, UserName = userName }).Host);

    [Fact]
    public void AddNeuRailInfrastructure_RegistersTheSmtpSender()
    {
        using var provider = new ServiceCollection().AddNeuRailInfrastructure().BuildServiceProvider();

        Assert.IsType<SmtpMailSender>(provider.GetRequiredService<IMailSender>());
    }

    private static SmtpMailSender Sender(MailOptions options) => new(Options.Create(options), TimeProvider.System);

    private static MailOptions ResolveOptions(MailOptions configured)
    {
        var services = new ServiceCollection().AddNeuRailInfrastructure();
        services.Configure<MailOptions>(options => (options.Host, options.EnableSsl, options.UserName) = (configured.Host, configured.EnableSsl, configured.UserName));
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MailOptions>>().Value;
    }

    // Just enough SMTP for one message, on the loopback address; it records what the client sent.
    private sealed class FakeSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task<string> _session;

        public FakeSmtpServer()
        {
            _listener.Start();
            _session = ServeAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public Task<string> TranscriptAsync() => _session.WaitAsync(TimeSpan.FromSeconds(10));

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Dispose();
            return ValueTask.CompletedTask;
        }

        private async Task<string> ServeAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
            var transcript = new StringBuilder();
            await writer.WriteLineAsync("220 fake.test ESMTP");
            while (await reader.ReadLineAsync() is { } line)
            {
                transcript.AppendLine(line);
                if (line == "DATA")
                {
                    await writer.WriteLineAsync("354 Go ahead");
                    while (await reader.ReadLineAsync() is { } data && data != ".")
                    {
                        transcript.AppendLine(data);
                    }

                    await writer.WriteLineAsync("250 Queued");
                }
                else if (line == "QUIT")
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync("250 OK");
                }
            }

            return transcript.ToString();
        }
    }
}
