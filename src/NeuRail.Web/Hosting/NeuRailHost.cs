using NeuRail.Core.Catalog;
using NeuRail.Core.Services;
using NeuRail.Engine;
using NeuRail.Infrastructure;
using NeuRail.Infrastructure.Accounts;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Mail;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.Web.Api;
using NeuRail.Web.Client;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Components;
using NeuRail.Widgets.Inputs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Hosting;

/// <summary>The composition root: every service and the request pipeline of the NeuRail server.</summary>
internal static class NeuRailHost
{
    /// <summary>Registers every service, reading <c>Flowchemy:*</c> configuration.</summary>
    /// <param name="builder">The application builder.</param>
    /// <returns>The builder, for chaining.</returns>
    public static WebApplicationBuilder AddNeuRail(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;
        // The Flowchemy: configuration keys keep the old name on purpose (DEC-061), so existing settings and environment variables keep working.
        var dataDirectory = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, configuration["Flowchemy:DataDirectory"] ?? "App_Data"));
        var limits = configuration.GetSection("Flowchemy:Limits").Get<NeuRailLimits>() ?? new NeuRailLimits();

        // The binder leaves out a map's value that isn't a whole number without a word, so the limit would silently not count (DEC-143).
        if (configuration.GetSection("Flowchemy:Limits:WidgetTimeouts").GetChildren().FirstOrDefault(entry => !limits.WidgetTimeouts.ContainsKey(entry.Key)) is { } unread)
        {
            throw new InvalidOperationException($"{unread.Path} is \"{unread.Value}\". Write a whole number of seconds, at least 1, or remove the line.");
        }

        // HTTPS outside `dotnet run` (Q9, DEC-063): a configured certificate file, created self-signed when missing.
        if (HttpsCertificate.ResolvePath(configuration, dataDirectory) is { } certificatePath)
        {
            var certificate = HttpsCertificate.LoadOrCreate(certificatePath, configuration[HttpsCertificate.PasswordKey], TimeProvider.System);
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
        }
        services.AddSingleton(limits);
        services.Configure<StorageOptions>(options => options.DataDirectory = dataDirectory);
        services.Configure<NetworkOptions>(configuration.GetSection("Flowchemy:Network"));
        services.Configure<DocumentStoreOptions>(configuration.GetSection("Flowchemy:DocumentStores"));
        services.Configure<NeuRail.Infrastructure.Tools.ToolOptions>(configuration.GetSection("Flowchemy:Tools"));
        services.Configure<NeuRail.Infrastructure.Media.MediaOptions>(configuration.GetSection(NeuRail.Infrastructure.Media.MediaOptions.Section));
        services.Configure<NeuRail.Infrastructure.Artifacts.ArtifactOptions>(configuration.GetSection(NeuRail.Infrastructure.Artifacts.ArtifactOptions.Section));

        // Mail (Q17, DEC-036): an SMTP server from configuration; in Development without one, the mail folder in the
        // data directory. A relative pickup folder is resolved against the data directory, like every other data path.
        services.Configure<MailOptions>(configuration.GetSection("Flowchemy:Mail"));
        var development = builder.Environment.IsDevelopment();
        services.PostConfigure<MailOptions>(options =>
        {
            if (development && string.IsNullOrWhiteSpace(options.Host) && string.IsNullOrWhiteSpace(options.PickupDirectory))
            {
                options.PickupDirectory = Path.Join(dataDirectory, "mail");
            }
            else if (!string.IsNullOrWhiteSpace(options.PickupDirectory) && !Path.IsPathFullyQualified(options.PickupDirectory))
            {
                options.PickupDirectory = Path.GetFullPath(Path.Join(dataDirectory, options.PickupDirectory));
            }
        });

        // Domain: workspace-scoped infrastructure, widgets, engine and document parsers.
        services.AddHttpContextAccessor();
        services.AddScoped<IWorkspaceContext, HttpWorkspaceContext>();
        // Empty in every request's scope; a run worker's own scope takes its run's workspace here (R8.9).
        services.AddScoped<RunWorkspace>();
        services.AddNeuRailInfrastructure();
        services.AddNeuRailWidgets(typeof(TextInputWidget).Assembly);
        services.AddSingleton<WorkflowReading>();
        services.AddNeuRailEngine(new EngineOptions
        {
            MaxWidgetsPerRun = limits.MaxWidgetsPerRun,
            MaxItemsPerFrame = limits.MaxItemsPerFrame,
            MaxWidgetRunsPerRun = limits.MaxWidgetRunsPerRun,
            PauseLimitMinutes = limits.PauseLimitMinutes,
            WidgetTimeoutSeconds = limits.WidgetTimeoutSeconds,
            ToolLoopTimeoutSeconds = limits.ToolLoopTimeoutSeconds,
            WidgetTimeouts = limits.WidgetTimeouts,
            MaxPreviewLength = limits.MaxPreviewLength,
            MaxOutputCharacters = limits.MaxOutputCharacters,
            StepCacheSize = limits.StepCacheSize,
            StepCacheMinutes = limits.StepCacheMinutes,
            SlowStepSeconds = limits.SlowStepSeconds,
        });
        // The artifact workspace behind each step's artifact store and the read-aware step cache (DEC-092).
        services.AddSingleton<Artifacts.ArtifactWorkspaceAdapter>();
        services.AddSingleton<Artifacts.ArtifactSweeper>();
        services.AddSingleton<IArtifactWorkspace>(provider => provider.GetRequiredService<Artifacts.ArtifactWorkspaceAdapter>());
        services.AddSingleton<ISourceFingerprints>(provider => provider.GetRequiredService<Artifacts.ArtifactWorkspaceAdapter>());
        services.AddSingleton<ISourceTags>(provider => provider.GetRequiredService<Artifacts.ArtifactWorkspaceAdapter>());
        services.AddSingleton<IDocumentParser, PlainTextDocumentParser>();
        services.AddSingleton<DocumentParserRegistry>();
        // The only services a widget can resolve (DEC-106); everything else in this container is out of its reach.
        services.AddNeuRailWidgetServices();

        // Identity: local accounts, 12+ character passwords, 15-minute lockout after 5 failures (R1.6).
        // The application name keeps the old Flowchemy name on purpose (DEC-061): the key ring and every stored secret are tied to it.
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Join(dataDirectory, "keys"))).SetApplicationName("Flowchemy");
        services.AddIdentityCore<NeuRailUser>(options =>
            {
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
                options.User.RequireUniqueEmail = true;

                // Codes for resets and email changes come from the code store, not Identity's time-based codes (DEC-037).
                options.Tokens.PasswordResetTokenProvider = EmailCodeTokenProvider.ProviderName;
                options.Tokens.ChangeEmailTokenProvider = EmailCodeTokenProvider.ProviderName;
                options.Tokens.EmailConfirmationTokenProvider = EmailCodeTokenProvider.ProviderName;
            })
            .AddEntityFrameworkStores<NeuRailDbContext>()
            .AddTokenProvider<EmailCodeTokenProvider>(EmailCodeTokenProvider.ProviderName)
            .AddSignInManager()
            .AddClaimsPrincipalFactory<WorkspaceClaimsPrincipalFactory>();
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();

        // A password change or reset signs other sessions out within a minute, not Identity's default 30 (DEC-037).
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));
        // Cookies are Secure in every environment: NeuRail only serves HTTPS (owner decision Q9, DEC-027).
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "Flowchemy.Auth"; // keeps the old Flowchemy name on purpose (DEC-061), so sign-ins survive the rename
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.LoginPath = AccountPages.LoginPath;
            options.AccessDeniedPath = AccountPages.AccessDeniedPath;
            options.Events.OnRedirectToLogin = context => ApiAwareRedirect(context, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context => ApiAwareRedirect(context, StatusCodes.Status403Forbidden);
        });
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(WorkspaceClaimsPrincipalFactory.AdministratorPolicy, policy => policy.RequireAuthenticatedUser().RequireClaim(WorkspaceClaimsPrincipalFactory.AdministratorClaim, "true"));
        services.AddAntiforgery(options =>
        {
            options.HeaderName = NeuRailApi.AntiforgeryHeader;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        });

        // Pages: global WebAssembly interactivity; account pages stay static (DEC-002, spike S2).
        services.AddRazorComponents().AddInteractiveWebAssemblyComponents().AddAuthenticationStateSerialization();
        services.AddCascadingAuthenticationState();
        services.AddNeuRailClient(new Uri("http://localhost/"));

        services.AddProblemDetails();
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.MaxDepth = 64);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            foreach (var policy in RateLimits.All)
            {
                options.AddPolicy(policy, context => RateLimits.Partition(policy, context, limits));
            }
        });

        services.AddSingleton<SetupState>();
        services.AddScoped<SetupService>();
        services.AddScoped<UserPreferences>();
        services.AddScoped<AccountService>();
        services.AddScoped<NeuRail.Engine.IWorkspaceReferences, Runs.WorkspaceReferences>();
        services.AddScoped<NeuRail.Engine.IRequirementChecker, Runs.RequirementChecker>();
        services.AddScoped<Runs.RunChecks>();
        services.AddScoped<Runs.RunHistory>();
        services.AddSingleton<Runs.RunRegistry>();
        // The run service (R8.8, R8.9): accepted runs wait in the queue; the worker runs each in a scope of its own.
        services.AddSingleton<Runs.RunQueue>();
        services.AddScoped<Runs.RunExecution>();
        services.AddScoped<Runs.RunLog>();

        // Before the worker: the runs the last stop cut short are marked before any new run is taken (R8.15).
        services.AddHostedService<Runs.RunRecovery>();
        services.AddHostedService<Runs.RunWorker>();
        services.AddScoped<Runs.RunChatSession>();
        services.AddScoped<Runs.ChatMemory>();
        services.AddScoped<NeuRail.Core.Services.IChatSession>(provider => provider.GetRequiredService<Runs.RunChatSession>());
        services.AddScoped<Runs.CostEstimator>();
        services.AddSingleton<AccountMailQueue>();
        services.AddHostedService<AccountMailWorker>();
        return builder;
    }

    /// <summary>
    /// Builds the request pipeline: HTTPS, hardening, first-run, authentication, endpoints and pages. Plain HTTP only
    /// redirects to HTTPS, in every environment (DEC-027); HSTS stays out of Development, because browsers would apply
    /// it to every app on <c>localhost</c>.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The application, for chaining.</returns>
    public static WebApplication UseNeuRail(this WebApplication app)
    {
        // A pickup folder outside Development sends nothing and keeps live codes on disk, so the log says so.
        if (!app.Environment.IsDevelopment() && app.Services.GetRequiredService<IOptions<MailOptions>>().Value.PickupDirectory is { Length: > 0 } folder)
        {
            app.Logger.LogWarning("Mail is written to {Folder}, not sent; set Flowchemy:Mail:Host to send it", folder);
        }

        // A mistyped type id would change nothing without a word. It isn't a failure: a widget package may be gone for now.
        var catalog = app.Services.GetRequiredService<IWidgetCatalog>();
        foreach (var type in app.Services.GetRequiredService<NeuRailLimits>().WidgetTimeouts.Keys
            .Where(type => !catalog.Descriptors.Any(widget => string.Equals(widget.TypeId, type, StringComparison.OrdinalIgnoreCase))))
        {
            app.Logger.LogWarning("Flowchemy:Limits:WidgetTimeouts names {WidgetType}, but no widget has that type id, so its time limit isn't used", type);
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseWebAssemblyDebugging();
        }
        else
        {
            app.UseExceptionHandler();
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseStatusCodePages();
        app.UseMiddleware<FirstRunMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseAntiforgery();

        app.MapStaticAssets().AllowAnonymous();
        app.MapGet("/healthz", () => TypedResults.Text("ok")).AllowAnonymous();
        app.MapAccountEndpoints();
        app.MapNeuRailApi();
        app.MapRazorComponents<App>()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(Routes).Assembly);
        return app;
    }

    // API callers get a status code; pages get the sign-in or access-denied page.
    private static Task ApiAwareRedirect(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = status;
        }
        else
        {
            context.Response.Redirect(context.RedirectUri);
        }

        return Task.CompletedTask;
    }
}
