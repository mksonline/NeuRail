using System.Net;
using System.Net.Mail;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Accounts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Mail;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Search;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Tables.Engines;
using NeuRail.Infrastructure.Vaults;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure;

/// <summary>Registers NeuRail's infrastructure with dependency injection.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Adds the database (SQLite in the data directory), the credential vault, kinds and service, the chat client
    /// provider (as <see cref="IChatClientProvider"/>), the workspace file store (as <see cref="IFileStore"/>), the
    /// outbound request guard with its guarded <see cref="HttpClient"/>, the audit log, the mail sender
    /// (<see cref="IMailSender"/>) and the account code store (<see cref="AccountCodeStore"/>, which the host plugs into
    /// Identity through <see cref="EmailCodeTokenProvider"/>). The host configures <see cref="StorageOptions"/>, <see cref="NetworkOptions"/> and
    /// <see cref="MailOptions"/>, registers Data Protection (for the vault) and replaces the default
    /// <see cref="IWorkspaceContext"/>, which has no workspace.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddNeuRailInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<StorageOptions>();
        services.AddOptions<NetworkOptions>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IWorkspaceContext>(_ => FixedWorkspaceContext.None);
        services.AddDbContext<NeuRailDbContext>((provider, options) =>
            options.UseSqlite(provider.GetRequiredService<IOptions<StorageOptions>>().Value.ConnectionString));

        services.TryAddSingleton<CredentialVault>();
        services.TryAddSingleton<ApiKeyVault>();
        services.TryAddSingleton<DocumentStoreVault>();
        services.AddOptions<DocumentStoreOptions>();
        services.TryAddSingleton<DocumentStoreRoots>();
        services.TryAddSingleton<CloudSignIns>();
        services.AddHttpClient<OneDriveClient>(OneDriveClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient<GoogleDriveClient>(GoogleDriveClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
        services.TryAddEnumerable(ServiceDescriptor.Transient<CloudDriveClient, OneDriveClient>(provider => provider.GetRequiredService<OneDriveClient>()));
        services.TryAddEnumerable(ServiceDescriptor.Transient<CloudDriveClient, GoogleDriveClient>(provider => provider.GetRequiredService<GoogleDriveClient>()));
        services.TryAddScoped<CloudDriveConnector>();
        services.TryAddScoped<FolderStoreProvider>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<DocumentStoreProvider, FolderStoreProvider>(provider => provider.GetRequiredService<FolderStoreProvider>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<DocumentStoreProvider, OneDriveStoreProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<DocumentStoreProvider, GoogleDriveStoreProvider>());
        services.TryAddScoped<DocumentStoreProviders>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, EchoCredentialKind>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, OllamaCredentialKind>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, OpenAICompatibleCredentialKind>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, ClaudeCredentialKind>());
        // A database engine (DEC-128) is one class and one line here; the credential form, the readers and QueryGuard follow.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<DatabaseEngine, SqliteEngine>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<DatabaseEngine, SqlServerEngine>());
        services.TryAddSingleton<DatabaseEngines>();
        services.TryAddSingleton(provider => new DatabaseCredentialKind(provider.GetRequiredService<DatabaseEngines>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICredentialKind, DatabaseCredentialKind>(provider => provider.GetRequiredService<DatabaseCredentialKind>()));
        services.TryAddSingleton<CredentialKindRegistry>();
        services.TryAddScoped<CredentialService>();
        services.TryAddScoped<ModelConnections>();
        services.TryAddScoped<VaultMove>();
        services.TryAddScoped<CredentialChatClientProvider>();
        services.TryAddScoped<IChatClientProvider>(provider => provider.GetRequiredService<CredentialChatClientProvider>());
        services.TryAddScoped<CredentialEmbeddingProvider>();
        services.TryAddScoped<IEmbeddingProvider>(provider => provider.GetRequiredService<CredentialEmbeddingProvider>());
        services.TryAddScoped<IVectorIndex, SqliteVectorIndex>();
        services.TryAddScoped<SearchIndexBuilder>();
        services.TryAddScoped<IKnowledgeSearch, KnowledgeSearch>();
        services.TryAddScoped<WorkspaceFileStore>();
        services.TryAddScoped<IFileStore>(provider => provider.GetRequiredService<WorkspaceFileStore>());
        services.TryAddScoped<AuditLog>();
        services.TryAddScoped<ApiKeys.ApiKeyUsage>();
        services.TryAddScoped<IAssistantProvider, Assistants.AssistantProvider>();
        services.TryAddScoped<IWidgetHttp, Http.WidgetHttpClient>();
        services.TryAddScoped<IDocumentStores, WorkspaceDocumentStores>();
        services.TryAddScoped<IOntologies, Ontologies.WorkspaceOntologies>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Core.Ontology.IQueryDialect, Core.Ontology.SqliteQueryDialect>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Core.Ontology.IQueryDialect, Tables.SqlServerQueryDialect>());
        services.TryAddScoped<DocumentStores.StoreFileReader>();
        services.TryAddScoped<Tables.TableFileReader>();
        services.TryAddScoped<Tables.DataTableSource>();
        services.TryAddScoped(provider => new Descriptions.SourceDescriber(provider.GetRequiredService<Tables.DataTableSource>(), provider.GetRequiredService<Descriptions.SourceDescriptionStore>(), provider.GetRequiredService<Descriptions.SourceEditStore>()));
        services.TryAddScoped<IDataTableSource>(provider => provider.GetRequiredService<Tables.DataTableSource>());
        services.TryAddScoped<Ontologies.DatabaseOntologyIntrospector>();
        services.TryAddScoped<Ontologies.FileOntologyIntrospector>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<Core.Ontology.IOntologyIntrospector, Ontologies.DatabaseOntologyIntrospector>(provider => provider.GetRequiredService<Ontologies.DatabaseOntologyIntrospector>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<Core.Ontology.IOntologyIntrospector, Ontologies.FileOntologyIntrospector>(provider => provider.GetRequiredService<Ontologies.FileOntologyIntrospector>()));
        services.TryAddSingleton<Core.Services.DocumentParserRegistry>();
        services.TryAddScoped<Ontologies.DocumentOntologyIntrospector>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<Core.Ontology.IOntologyIntrospector, Ontologies.DocumentOntologyIntrospector>(provider => provider.GetRequiredService<Ontologies.DocumentOntologyIntrospector>()));
        services.TryAddScoped<Ontologies.OntologySuggestions>();
        services.TryAddScoped<Ontologies.OntologyHelpers>();
        services.TryAddScoped<Core.Ontology.IOntologySampleChecker, Ontologies.OntologySampleChecker>();
        services.TryAddSingleton<ISpreadsheetWriter, Spreadsheets.OpenXmlSpreadsheetWriter>();
        services.TryAddSingleton<IDocumentWriter, Documents.DocumentWriter>();
        services.TryAddSingleton<IWorkbookReader, Parsers.OpenXmlWorkbookReader>();
        services.TryAddSingleton<IStoryboardFileReader, Parsers.StoryboardDocxReader>();
        services.TryAddSingleton<IDeckWriter, Presentations.OpenXmlDeckWriter>();

        // The artifact workspace (DEC-092): files and catalog, clean-up, and source fingerprints.
        services.AddOptions<Artifacts.ArtifactOptions>();
        services.TryAddSingleton<Artifacts.FileArtifactStore>();
        services.TryAddSingleton<Artifacts.ArtifactMaintenance>();
        services.TryAddSingleton<Artifacts.ArtifactCatalog>();
        services.TryAddSingleton<Artifacts.SourceFingerprints>();

        // What NeuRail finds out about each table and file by itself (DEC-132).
        services.TryAddSingleton<Descriptions.SourceDescriptionStore>();
        services.TryAddSingleton<Descriptions.SourceEditStore>();
        services.TryAddSingleton<Descriptions.TableDescriber>();
        services.AddOptions<Tools.ToolOptions>();
        services.TryAddSingleton<Readiness.EnvironmentDetector>();
        services.TryAddScoped<Tools.ToolRunGate>();
        services.TryAddScoped<Tools.ToolCatalog>();
        services.TryAddScoped<IToolCatalog>(provider => provider.GetRequiredService<Tools.ToolCatalog>());
        services.TryAddScoped<IToolRunner, Tools.ToolRunner>();
        services.TryAddSingleton<Media.MediaPrograms>();
        services.TryAddScoped<ISpeechEngines, Media.SpeechEngines>();
        services.AddOptions<Media.MediaOptions>();
        services.TryAddSingleton<Media.FontFinder>();
        services.TryAddSingleton<IVideoEncoder, Media.FfmpegVideoEncoder>();
        services.TryAddSingleton<IAudioEncoder, Media.FfmpegAudioEncoder>();
        services.TryAddSingleton<IFrameRenderer, Media.SkiaFrameRenderer>();

        // Document parsers beyond plain text (R1.56); the host adds the plain-text one from Core.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.PdfDocumentParser>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.WordDocumentParser>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.PresentationDocumentParser>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.SpreadsheetDocumentParser>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.CsvDocumentParser>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDocumentParser, Parsers.HtmlDocumentParser>());
        services.AddOptions<MailOptions>()
            .Validate(options => MailAddress.TryCreate(options.From, out _), "Flowchemy:Mail:From must be an email address, such as NeuRail <no-reply@example.com>.")
            .Validate(options => options.Port is > 0 and <= 65535, "Flowchemy:Mail:Port must be between 1 and 65535.")
            .Validate(
                options => string.IsNullOrEmpty(options.UserName) || options.EnableSsl || IsLoopback(options.Host),
                "Flowchemy:Mail:EnableSsl must stay true when a user name is set, so the password never crosses the network unencrypted.")
            .ValidateOnStart();
        services.TryAddSingleton<IMailSender, SmtpMailSender>();
        services.TryAddScoped<AccountCodeStore>();

        services.TryAddSingleton<IHostResolver, SystemHostResolver>();
        services.TryAddSingleton<OutboundRequestGuard>();
        services.AddHttpClient(OutboundRequestGuard.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5))
            .ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<OutboundRequestGuard>().CreateHandler());
        return services;
    }

    // A mail server on this machine may take a password without TLS: it never crosses the network.
    private static bool IsLoopback(string? host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

    /// <summary>Creates the data directory and brings the database up to date. Call it once at startup.</summary>
    /// <param name="services">The application's root service provider.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the database is ready.</returns>
    public static async Task InitializeNeuRailStorageAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var storage = services.GetRequiredService<IOptions<StorageOptions>>().Value;
        Directory.CreateDirectory(storage.FilesDirectory);

        // Checks the administrator's roots at start-up, so a misconfigured one stops the server with its reason.
        services.GetRequiredService<DocumentStoreRoots>().CreateDefaultFolder();
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        // Rows of before the vault (DEC-171): a connection to a model becomes an assistant and a credential. It needs the
        // key ring, so it can't be part of the schema's migration; it does nothing once they have moved.
        await scope.ServiceProvider.GetRequiredService<VaultMove>().RunAsync(cancellationToken).ConfigureAwait(false);
    }
}
