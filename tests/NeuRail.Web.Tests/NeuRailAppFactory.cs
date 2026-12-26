using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Mail;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.TestKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NeuRail.Web.Tests;

/// <summary>
/// The real NeuRail server in memory: Production environment (unless a test picks another) over HTTPS, a temporary
/// data folder, no private networks (so outbound calls never leave the test) and every log message captured.
/// </summary>
public sealed partial class NeuRailAppFactory : WebApplicationFactory<Program>
{
    /// <summary>The header the WebAssembly client sends its antiforgery token in.</summary>
    public const string AntiforgeryHeader = "X-XSRF-TOKEN";

    /// <summary>The HTTPS port plain-HTTP requests are redirected to, as a real server knows it from its addresses.</summary>
    public const int HttpsPort = 7443;

    private readonly string _dataDirectory = Path.Join(Path.GetTempPath(), "neurail-web-tests", Guid.NewGuid().ToString("N"));
    private TestServer? _testServer;

    public NeuRailAppFactory()
    {
        ClientOptions.BaseAddress = new Uri("https://localhost/");
        ClientOptions.AllowAutoRedirect = false;
    }

    /// <summary>Sign-in, setup and credential tests allowed per minute; high so only the rate-limit tests hit it.</summary>
    public int SensitiveRequestsPerMinute { get; init; } = 1000;

    /// <summary>Gets the rate limit of Check and the run-control commands; by default the server's own.</summary>
    public int? EditingRequestsPerMinute { get; init; }

    /// <summary>The upload limit in bytes.</summary>
    public long UploadBytes { get; init; } = 4096;

    /// <summary>The largest project file to import or workflow to save; the server's default unless set.</summary>
    public int? ImportBytes { get; init; }

    /// <summary>How many runs Executions keeps per workspace; the app's default when not set.</summary>
    public int? MaxRunsPerWorkspace { get; init; }

    /// <summary>Whether outbound calls may reach private and loopback addresses; off unless a test needs a local server.</summary>
    public bool AllowPrivateNetworks { get; init; }

    /// <summary>The hosting environment; Production unless a test checks Development behaviour.</summary>
    public string EnvironmentName { get; init; } = "Production";

    /// <summary>More configuration, by key, as a command line or an environment variable would set it.</summary>
    public Dictionary<string, string> Settings { get; init; } = [];

    /// <summary>Every message the server logged.</summary>
    public ConcurrentQueue<string> Logs { get; } = new();

    /// <summary>Whether the OneDrive app is configured, against a fake authority that is never called.</summary>
    public bool OneDriveConfigured { get; init; }

    /// <summary>A chat model provider in place of the credentials' (such as an <see cref="TestKit.EchoChatClientProvider"/> with scripted JSON); <see langword="null"/> keeps the real one.</summary>
    public NeuRail.Core.Services.IChatClientProvider? ChatClients { get; init; }

    /// <summary>Gets whether tools are turned on (Flowchemy:Tools:Enabled).</summary>
    public bool ToolsEnabled { get; init; }

    /// <summary>
    /// Gets what the environment detector reports, so tests never depend on the machine: Python found, PowerShell
    /// missing, and network isolation as set here.
    /// </summary>
    public bool NetworkIsolation { get; init; } = true;

    /// <summary>The default document store root, <c>&lt;data&gt;/documents</c>.</summary>
    public string DocumentsDirectory => Path.Join(_dataDirectory, "documents");

    /// <summary>Gets the app's data folder, unique to this factory.</summary>
    public string DataDirectory => _dataDirectory;

    /// <summary>The mail the server sent, recorded instead of sent; on by default.</summary>
    public RecordingMailSender Mail { get; } = new();

    /// <summary>The server's clock, when a test needs to move time; the system clock otherwise.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Whether the pinned environment reports FFmpeg and Flite as installed (the media widgets' demos).</summary>
    public bool MediaTools { get; init; }

    /// <summary>Whether the app detects this machine's real programs (FFmpeg, voices) instead of a pinned environment: the opt-in real-tools demo.</summary>
    public bool RealTools { get; init; }

    /// <summary>Extra service replacements, such as fake voices and video encoders, applied after the app's own.</summary>
    public Action<IServiceCollection>? ExtraServices { get; init; }

    /// <summary>Creates an account in a workspace of its own, as an administrator would.</summary>
    /// <param name="email">The email.</param>
    /// <param name="password">The password.</param>
    /// <param name="userName">The username; by default the email, as accounts from before usernames have.</param>
    /// <param name="emailConfirmed">Whether a code confirmed the email; setup leaves it unconfirmed.</param>
    /// <param name="administrator">Whether the account is the server's administrator, as the setup account is.</param>
    /// <returns>The account.</returns>
    public async Task<NeuRailUser> AddUserAsync(string email, string password, string? userName = null, bool emailConfirmed = false, bool administrator = true)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var workspace = new Workspace { Id = Guid.NewGuid(), Name = email, CreatedAt = DateTime.UnixEpoch };
        db.Workspaces.Add(workspace);
        await db.SaveChangesAsync();
        var user = new NeuRailUser { UserName = userName ?? email, Email = email, EmailConfirmed = emailConfirmed, WorkspaceId = workspace.Id, IsAdministrator = administrator };
        var result = await scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>().CreateAsync(user, password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));
        return user;
    }

    /// <summary>
    /// Changes rows directly in the database inside their workspace, as the app does: a database context without a
    /// current workspace refuses to change or delete a workspace's rows.
    /// </summary>
    /// <param name="workspaceId">The workspace the rows belong to.</param>
    /// <param name="change">Loads and changes the rows; the changes are saved afterwards.</param>
    /// <returns>A task that completes when the changes are saved.</returns>
    public async Task ChangeInWorkspaceAsync(Guid workspaceId, Func<NeuRailDbContext, Task> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        await using var scope = Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>();
        await using var db = new NeuRailDbContext(options, new FixedWorkspaceContext(workspaceId));
        await change(db);
        await db.SaveChangesAsync();
    }

    /// <summary>Replaces the document of a project's workflow directly in the database.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="document">The new document.</param>
    /// <param name="workflowId">The workflow; by default the project's only one.</param>
    /// <returns>A task that completes when the document is saved.</returns>
    public async Task SetWorkflowDocumentAsync(Guid projectId, string document, string? workflowId = null)
    {
        Guid workspaceId;
        await using (var scope = Services.CreateAsyncScope())
        {
            workspaceId = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters()
                .Where(project => project.Id == projectId).Select(project => project.WorkspaceId).SingleAsync();
        }

        await ChangeInWorkspaceAsync(workspaceId, async db =>
        {
            var workflow = await db.Workflows.SingleAsync(row => row.ProjectId == projectId && (workflowId == null || row.WorkflowId == workflowId));
            workflow.Document = document;
        });
    }

    /// <summary>Creates an account and returns a client signed in as it, with the API antiforgery header set.</summary>
    /// <param name="email">The email.</param>
    /// <param name="userName">The username; by default the email.</param>
    /// <param name="emailConfirmed">Whether the email is confirmed.</param>
    /// <returns>The signed-in client.</returns>
    public async Task<HttpClient> SignedInClientAsync(string email, string? userName = null, bool emailConfirmed = false)
    {
        const string password = "correct horse battery";
        await AddUserAsync(email, password, userName, emailConfirmed);
        return await SignInAsync(email, password);
    }

    /// <summary>Adds a member, not an administrator, to another account's workspace and signs them in.</summary>
    /// <param name="ownerEmail">An account of the workspace.</param>
    /// <param name="email">The member's email.</param>
    /// <returns>The member's signed-in client.</returns>
    public async Task<HttpClient> MemberOfAsync(string ownerEmail, string email)
    {
        const string password = "correct horse battery";
        var member = await AddUserAsync(email, password, administrator: false);
        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            var owner = await db.Users.SingleAsync(user => user.Email == ownerEmail);
            (await db.Users.SingleAsync(user => user.Id == member.Id)).WorkspaceId = owner.WorkspaceId;
            await db.SaveChangesAsync();
        }

        return await SignInAsync(email, password);
    }

    /// <summary>Signs in through the sign-in page and returns the client, with the API antiforgery header set.</summary>
    /// <param name="identifier">The email or username.</param>
    /// <param name="password">The password.</param>
    /// <returns>The signed-in client.</returns>
    public async Task<HttpClient> SignInAsync(string identifier, string password)
    {
        var client = CreateClient();
        var response = await PostFormAsync(client, "/account/login", "login", new() { ["Input.Identifier"] = identifier, ["Input.Password"] = password });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotEqual("/account/lockout", response.Headers.Location?.OriginalString);
        client.DefaultRequestHeaders.Add(AntiforgeryHeader, await AntiforgeryTokenAsync(client));
        return client;
    }

    /// <summary>Reads a fresh antiforgery token (bound to the client's current user) from the sign-in form.</summary>
    /// <param name="client">The client, whose cookies hold the token's other half.</param>
    /// <param name="page">A page with a static form.</param>
    /// <returns>The request token.</returns>
    public static async Task<string> AntiforgeryTokenAsync(HttpClient client, string page = "/account/login")
    {
        var html = await client.GetStringAsync(new Uri(page, UriKind.Relative));
        var match = TokenPattern().Match(html);
        Assert.True(match.Success, "The page has no antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    /// <summary>Posts a static Blazor form the way a browser does: the handler name, the fields and the page's token.</summary>
    /// <param name="client">The client.</param>
    /// <param name="page">The page with the form.</param>
    /// <param name="formName">The form's <c>FormName</c>.</param>
    /// <param name="fields">The fields.</param>
    /// <returns>The response.</returns>
    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string page, string formName, Dictionary<string, string> fields)
    {
        var token = await AntiforgeryTokenAsync(client, page);
        fields["_handler"] = formName;
        fields["__RequestVerificationToken"] = token;
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(new Uri(page, UriKind.Relative), content);
    }

    /// <summary>Creates a project through the API.</summary>
    /// <param name="client">A signed-in client.</param>
    /// <param name="name">The project name.</param>
    /// <returns>The new project's id.</returns>
    public static async Task<Guid> CreateProjectAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("api/v1/projects", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdOnly>())!.Id;
    }

    /// <summary>
    /// Gives a project its agents (DEC-172), in place of the ones it had: what a test's widgets name in their Agent
    /// property. The rest of the project's Configuration is kept.
    /// </summary>
    /// <param name="client">A signed-in client.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="agents">The agents.</param>
    /// <returns>A task that completes when the project has them.</returns>
    public static async Task SetAgentsAsync(HttpClient client, Guid projectId, params NeuRail.Core.Model.AgentDefinition[] agents)
    {
        var project = await client.GetFromJsonAsync<NeuRail.Web.Client.Api.ProjectDto>($"api/v1/projects/{projectId}");
        var configuration = (project!.Configuration ?? new NeuRail.Core.Model.ProjectConfiguration()) with { Agents = agents };
        var response = await client.PutAsJsonAsync($"api/v1/projects/{projectId}/configuration", configuration);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>The agents of the Hello World sample (<see cref="Fixtures.HelloWorld"/>): "LLM Chat" on the assistant "Local Ollama".</summary>
    public static NeuRail.Core.Model.AgentDefinition[] SampleAgents { get; } =
        [.. NeuRail.Core.Serialization.ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Configuration!.Agents!];

    /// <summary>Creates a project with the agents of the Hello World sample, for tests that run the sample's workflow in it.</summary>
    /// <param name="client">A signed-in client.</param>
    /// <param name="name">The project name.</param>
    /// <returns>The new project's id.</returns>
    public static async Task<Guid> CreateSampleProjectAsync(HttpClient client, string name)
    {
        var id = await CreateProjectAsync(client, name);
        await SetAgentsAsync(client, id, SampleAgents);
        return id;
    }

    /// <summary>An agent that talks through an assistant, with the model given or the assistant's first.</summary>
    /// <param name="name">The agent's name.</param>
    /// <param name="assistant">The assistant's name; the built-in Echo when not given.</param>
    /// <param name="model">The model; the assistant's first when <see langword="null"/>.</param>
    /// <returns>The agent.</returns>
    public static NeuRail.Core.Model.AgentDefinition Agent(string name, string assistant = "Echo", string? model = null) =>
        new() { Name = name, Assistant = assistant, Model = model };

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("https_port", HttpsPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Flowchemy:DataDirectory", _dataDirectory);
        builder.UseSetting("Flowchemy:Network:AllowPrivateNetworks", AllowPrivateNetworks ? "true" : "false");
        builder.UseSetting("Flowchemy:Limits:SensitiveRequestsPerMinute", SensitiveRequestsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (EditingRequestsPerMinute is { } editing)
        {
            builder.UseSetting("Flowchemy:Limits:EditingRequestsPerMinute", editing.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        builder.UseSetting("Flowchemy:Limits:UploadBytes", UploadBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (ImportBytes is { } importBytes)
        {
            builder.UseSetting("Flowchemy:Limits:ImportBytes", importBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (MaxRunsPerWorkspace is { } maxRuns)
        {
            builder.UseSetting("Flowchemy:Limits:MaxRunsPerWorkspace", maxRuns.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (OneDriveConfigured)
        {
            builder.UseSetting("Flowchemy:DocumentStores:OneDrive:ClientId", "test-client");
            builder.UseSetting("Flowchemy:DocumentStores:OneDrive:ClientSecret", "test-client-secret");
            builder.UseSetting("Flowchemy:DocumentStores:OneDrive:AuthorityHost", "https://login.test/");
        }

        builder.UseSetting("Flowchemy:Tools:Enabled", ToolsEnabled ? "true" : "false");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(new CapturingLoggerProvider(Logs)));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IMailSender>(Mail);
            if (!RealTools)
            {
                services.AddSingleton(PinnedEnvironment(NetworkIsolation, MediaTools));
            }

            ExtraServices?.Invoke(services);
            if (ChatClients is { } chatClients)
            {
                services.AddSingleton(chatClients);
            }
            if (Time is { } time)
            {
                services.AddSingleton(time);
            }
        });
    }

    /// <inheritdoc />
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        _testServer = host.GetTestServer();
        return host;
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_testServer is not null)
        {
            RateLimiterRelease.Release(_testServer);
        }

        SqliteConnection.ClearAllPools();
        TempFolder.DeleteQuietly(_dataDirectory);
    }

    private static Infrastructure.Readiness.EnvironmentDetector PinnedEnvironment(bool isolation, bool media)
    {
        static Infrastructure.Readiness.ComponentStatus Status(string id, bool found) => new(
            Infrastructure.Readiness.EnvironmentDetector.Components.Single(component => component.Id == id),
            found,
            found ? "3.12.6" : null,
            found ? id : null,
            found ? id : null);
        var detector = new Infrastructure.Readiness.EnvironmentDetector(TimeProvider.System);
        detector.Pin(
        [
            Status(Infrastructure.Readiness.EnvironmentDetector.Python, true),
            Status(Infrastructure.Readiness.EnvironmentDetector.PowerShell, false),
            Status(Infrastructure.Readiness.EnvironmentDetector.Ocr, false),
            Status(Infrastructure.Readiness.EnvironmentDetector.LibreOffice, false),
            Status(Infrastructure.Readiness.EnvironmentDetector.NetworkIsolation, isolation),
            .. media ? [Status(Infrastructure.Readiness.EnvironmentDetector.Ffmpeg, true), Status(Infrastructure.Readiness.EnvironmentDetector.Flite, true)] : Array.Empty<Infrastructure.Readiness.ComponentStatus>(),
        ]);
        return detector;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    private sealed record IdOnly(Guid Id);

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> messages) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(messages);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            messages.Enqueue(formatter(state, exception) + exception);
    }
}
