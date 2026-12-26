using NeuRail.Infrastructure.Workspaces;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Data;

/// <summary>
/// NeuRail's database: Identity, workspaces and the workspace-owned tables. Every query on a workspace-owned table
/// is filtered to the current workspace, and saving checks that every new, changed or deleted row belongs to it, so
/// one workspace can never read or write another's data (<c>docs/SECURITY.md</c>).
/// </summary>
public sealed class NeuRailDbContext : IdentityDbContext<NeuRailUser>
{
    private readonly IWorkspaceContext _workspace;

    /// <summary>Creates the context for a request.</summary>
    /// <param name="options">The EF Core options, including the SQLite connection.</param>
    /// <param name="workspace">The workspace the request works in.</param>
    public NeuRailDbContext(DbContextOptions<NeuRailDbContext> options, IWorkspaceContext workspace)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        _workspace = workspace;
    }

    /// <summary>The workspaces.</summary>
    public DbSet<Workspace> Workspaces => Set<Workspace>();

    /// <summary>The current workspace's projects.</summary>
    public DbSet<Project> Projects => Set<Project>();

    /// <summary>The current workspace's workflows.</summary>
    public DbSet<ProjectWorkflow> Workflows => Set<ProjectWorkflow>();

    /// <summary>The current workspace's credentials.</summary>
    public DbSet<Credential> Credentials => Set<Credential>();

    /// <summary>What NeuRail found out about the current workspace's tables and files (DEC-132).</summary>
    public DbSet<SourceDescription> SourceDescriptions => Set<SourceDescription>();

    /// <summary>What people said about the workspace's tables and files.</summary>
    public DbSet<SourceEdit> SourceEdits => Set<SourceEdit>();

    /// <summary>The workspace's variables (R1.38).</summary>
    public DbSet<Variable> Variables => Set<Variable>();

    /// <summary>The API keys of the current workspace (R1.39); their values are encrypted.</summary>
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    /// <summary>The workspace's assistants.</summary>
    public DbSet<Assistant> Assistants => Set<Assistant>();

    /// <summary>The document stores of the current workspace (R1.40); their tokens are encrypted.</summary>
    public DbSet<DocumentStore> DocumentStores => Set<DocumentStore>();

    /// <summary>The passages of the stores' search indexes.</summary>
    public DbSet<SearchChunk> SearchChunks => Set<SearchChunk>();

    /// <summary>The workspace's tools (R1.37).</summary>
    public DbSet<Tool> Tools => Set<Tool>();

    /// <summary>The projects' tool confirmations (DEC-033).</summary>
    public DbSet<ToolConfirmation> ToolConfirmations => Set<ToolConfirmation>();

    /// <summary>The workspace's ontologies (DEC-069).</summary>
    public DbSet<OntologyRecord> Ontologies => Set<OntologyRecord>();

    /// <summary>The current workspace's uploaded files.</summary>
    public DbSet<StoredFile> Files => Set<StoredFile>();

    /// <summary>The stored runs (Executions, R1.41).</summary>
    public DbSet<RunRecord> Runs => Set<RunRecord>();

    /// <summary>The logs of the runs that are running (R8.12): gone once a run is over and its record holds its events.</summary>
    public DbSet<RunLogChunk> RunLogChunks => Set<RunLogChunk>();

    /// <summary>The workflows' versions and the drafts runs name (R8.4, R8.6).</summary>
    public DbSet<WorkflowVersion> WorkflowVersions => Set<WorkflowVersion>();

    /// <summary>The remembered Chat tab conversations (R2.7), each its user's own.</summary>
    public DbSet<Conversation> Conversations => Set<Conversation>();

    /// <summary>The current workspace's pinned sample data (R3.24, DEC-091), never exported.</summary>
    public DbSet<PinRecord> Pins => Set<PinRecord>();

    /// <summary>The artifact catalog (DEC-092).</summary>
    public DbSet<ArtifactRecord> Artifacts => Set<ArtifactRecord>();

    /// <summary>Which steps used which artifacts (DEC-092).</summary>
    public DbSet<ArtifactUseRecord> ArtifactUses => Set<ArtifactUseRecord>();

    /// <summary>Source file fingerprints (DEC-092).</summary>
    public DbSet<FingerprintRecord> Fingerprints => Set<FingerprintRecord>();

    /// <summary>The workspace's own templates (R1.42).</summary>
    public DbSet<Template> Templates => Set<Template>();

    /// <summary>The audit log.</summary>
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    /// <summary>The accounts' current 6-digit codes (DEC-037); they belong to accounts, not workspaces.</summary>
    public DbSet<Accounts.AccountCode> AccountCodes => Set<Accounts.AccountCode>();

    /// <summary>The workspace queries are scoped to; <see langword="null"/> matches no workspace-owned row.</summary>
    public Guid? CurrentWorkspaceId => _workspace.WorkspaceId;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">A row belongs to another workspace, or a new row has no workspace.</exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckWorkspaces();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">A row belongs to another workspace, or a new row has no workspace.</exception>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        CheckWorkspaces();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);

        builder.Entity<Workspace>().Property(workspace => workspace.Name).HasMaxLength(Workspace.MaxNameLength);
        builder.Entity<NeuRailUser>(user =>
        {
            user.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
            user.Property(row => row.Preferences).HasMaxLength(NeuRailUser.MaxPreferencesLength);
            user.Property(row => row.FullName).HasMaxLength(NeuRailUser.MaxFullNameLength);

            // Identity checks that emails are unique; the database makes sure, so a sign-in by email finds one account.
            user.HasIndex(row => row.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
        });

        builder.Entity<Accounts.AccountCode>(code =>
        {
            code.Property(row => row.Purpose).HasMaxLength(Accounts.AccountCode.MaxPurposeLength);
            code.HasIndex(row => new { row.UserId, row.Purpose }).IsUnique();
            code.HasOne<NeuRailUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Project>(project =>
        {
            project.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            project.Property(row => row.Name).HasMaxLength(Project.MaxNameLength);
            project.Property(row => row.Description).HasMaxLength(Project.MaxDescriptionLength);
            project.Property(row => row.Category).HasMaxLength(Project.MaxCategoryLength);
            project.Property(row => row.Configuration).HasMaxLength(Project.MaxConfigurationLength);
            project.Property(row => row.CreatedBy).HasMaxLength(AuditEvent.MaxUserIdLength);
            project.Property(row => row.UpdatedBy).HasMaxLength(AuditEvent.MaxUserIdLength);
            project.HasIndex(row => new { row.WorkspaceId, row.UpdatedAt });
            project.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
            project.HasMany(row => row.Workflows).WithOne().HasForeignKey(workflow => workflow.ProjectId).OnDelete(DeleteBehavior.Cascade);
            project.HasMany(row => row.Files).WithOne().HasForeignKey(file => file.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProjectWorkflow>(workflow =>
        {
            workflow.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            workflow.HasIndex(row => new { row.ProjectId, row.WorkflowId }).IsUnique();
            workflow.Property(row => row.Version).IsConcurrencyToken();
            workflow.Property(row => row.UpdatedBy).HasMaxLength(AuditEvent.MaxUserIdLength);
        });

        builder.Entity<Credential>(credential =>
        {
            credential.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            credential.Property(row => row.Name).HasMaxLength(Credential.MaxNameLength);
            credential.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            credential.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Variable>(variable =>
        {
            variable.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);

            // NOCASE compares ASCII without case, and names are ASCII, so Audience and audience can't both exist.
            variable.Property(row => row.Name).HasMaxLength(Variable.MaxNameLength).UseCollation("NOCASE");
            variable.Property(row => row.Value).HasMaxLength(Variable.MaxValueLength);
            variable.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            variable.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ApiKey>(key =>
        {
            key.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            key.Property(row => row.Name).HasMaxLength(ApiKey.MaxNameLength).UseCollation("NOCASE");
            key.Property(row => row.Description).HasMaxLength(ApiKey.MaxDescriptionLength);
            key.Property(row => row.Hosts).HasMaxLength(ApiKey.MaxHostsLength);
            key.Property(row => row.Month).HasMaxLength(7);
            key.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            key.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Assistant>(assistant =>
        {
            assistant.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            assistant.Property(row => row.Name).HasMaxLength(Assistant.MaxNameLength).UseCollation("NOCASE");
            assistant.Property(row => row.Description).HasMaxLength(Assistant.MaxDescriptionLength);
            assistant.Property(row => row.CredentialName).HasMaxLength(Credential.MaxNameLength);
            assistant.Property(row => row.Provider).HasMaxLength(50);
            assistant.Property(row => row.Settings).HasMaxLength(Assistant.MaxJsonLength);
            assistant.Property(row => row.Models).HasMaxLength(Assistant.MaxJsonLength);
            assistant.Property(row => row.Model).HasMaxLength(Assistant.MaxModelLength);
            assistant.Property(row => row.Role).HasMaxLength(64);
            assistant.Property(row => row.RoleDials).HasMaxLength(Assistant.MaxRoleDialsLength);
            assistant.Property(row => row.SystemPrompt).HasMaxLength(Assistant.MaxSystemPromptLength);
            assistant.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            assistant.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DocumentStore>(store =>
        {
            store.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            store.Property(row => row.Name).HasMaxLength(DocumentStore.MaxNameLength).UseCollation("NOCASE");
            store.Property(row => row.Description).HasMaxLength(DocumentStore.MaxDescriptionLength);
            store.Property(row => row.Kind).HasConversion<string>().HasMaxLength(16);
            store.Property(row => row.Root).HasMaxLength(global::NeuRail.Infrastructure.DocumentStores.DocumentStoreRoots.MaxNameLength);
            store.Property(row => row.Folder).HasMaxLength(global::NeuRail.Infrastructure.DocumentStores.StorePaths.MaxLength);
            store.Property(row => row.FileTypes).HasMaxLength(DocumentStore.MaxFileTypesLength);
            store.Property(row => row.Account).HasMaxLength(DocumentStore.MaxAccountLength);
            store.Property(row => row.IndexCredential).HasMaxLength(Credential.MaxNameLength);
            store.Property(row => row.IndexModel).HasMaxLength(DocumentStore.MaxModelLength);
            store.Property(row => row.Sensitivity).HasConversion<string>().HasMaxLength(16).HasDefaultValue(Core.Data.Sensitivity.Internal).HasSentinel((Core.Data.Sensitivity)(-1));
            store.Ignore(row => row.FileTypeList);
            store.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            store.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SearchChunk>(chunk =>
        {
            chunk.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            chunk.Property(row => row.Path).HasMaxLength(global::NeuRail.Infrastructure.DocumentStores.StorePaths.MaxLength);
            chunk.Property(row => row.FileHash).HasMaxLength(SearchChunk.FileHashLength);
            chunk.Property(row => row.Location).HasMaxLength(SearchChunk.MaxLocationLength);
            chunk.HasIndex(row => new { row.StoreId, row.Path });
            chunk.HasOne<DocumentStore>().WithMany().HasForeignKey(row => row.StoreId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Tool>(tool =>
        {
            tool.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            tool.Property(row => row.Name).HasMaxLength(Tool.MaxNameLength).UseCollation("NOCASE");
            tool.Property(row => row.Description).HasMaxLength(Tool.MaxDescriptionLength);
            tool.Property(row => row.Language).HasConversion<string>().HasMaxLength(16);
            tool.Property(row => row.Script).HasMaxLength(Tool.MaxScriptLength);
            tool.Property(row => row.Inputs).HasMaxLength(Tool.MaxDeclarationLength);
            tool.Property(row => row.Outputs).HasMaxLength(Tool.MaxDeclarationLength);
            tool.Property(row => row.Environment).HasMaxLength(Tool.MaxDeclarationLength);
            tool.Property(row => row.ScriptHash).HasMaxLength(64);
            tool.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            tool.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ToolConfirmation>(confirmation =>
        {
            confirmation.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            confirmation.Property(row => row.ScriptHash).HasMaxLength(64);
            confirmation.HasIndex(row => new { row.ProjectId, row.ToolId, row.ScriptHash }).IsUnique();
            confirmation.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);
            confirmation.HasOne<Tool>().WithMany().HasForeignKey(row => row.ToolId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<StoredFile>(file =>
        {
            file.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            file.Property(row => row.FileName).HasMaxLength(StoredFile.MaxFileNameLength);
        });

        builder.Entity<RunRecord>(run =>
        {
            run.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            run.Property(row => row.WorkflowId).HasMaxLength(RunRecord.MaxWorkflowIdLength);
            run.Property(row => row.TargetWidgetId).HasMaxLength(RunRecord.MaxWorkflowIdLength);
            run.Property(row => row.Message).HasMaxLength(RunRecord.MaxMessageLength);
            run.Property(row => row.StartedBy).HasMaxLength(AuditEvent.MaxUserIdLength);
            run.Property(row => row.WorkflowHash).HasMaxLength(RunRecord.WorkflowHashLength);
            run.Property(row => row.Trigger).HasMaxLength(RunRecord.MaxTriggerLength);
            run.HasIndex(row => new { row.WorkspaceId, row.StartedAt });
            run.HasIndex(row => new { row.ProjectId, row.StartedAt });
            run.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);

            // A run names its version (R8.6); a draft that goes leaves the run, which still holds its hash.
            run.HasOne<WorkflowVersion>().WithMany().HasForeignKey(row => row.WorkflowVersionId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<RunLogChunk>(chunk =>
        {
            chunk.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            chunk.HasIndex(row => new { row.RunId, row.First }).IsUnique();
            chunk.HasOne<RunRecord>().WithMany().HasForeignKey(row => row.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WorkflowVersion>(version =>
        {
            version.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            version.Property(row => row.WorkflowId).HasMaxLength(RunRecord.MaxWorkflowIdLength);
            version.Property(row => row.Hash).HasMaxLength(WorkflowVersion.HashLength);
            version.Property(row => row.CreatedBy).HasMaxLength(AuditEvent.MaxUserIdLength);

            // One number per workflow; drafts have none, and the database treats their nulls as distinct.
            version.HasIndex(row => new { row.ProjectId, row.WorkflowId, row.Number }).IsUnique();
            version.HasIndex(row => new { row.ProjectId, row.WorkflowId, row.Hash });
            version.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Conversation>(conversation =>
        {
            conversation.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            conversation.Property(row => row.Title).HasMaxLength(Conversation.MaxTitleLength);
            conversation.HasIndex(row => new { row.UserId, row.UpdatedAt });
            conversation.HasIndex(row => new { row.ProjectId, row.UserId, row.UpdatedAt });
            conversation.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);
            conversation.HasOne<NeuRailUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PinRecord>(pin =>
        {
            pin.ToTable("PortPins");
            pin.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            pin.Property(row => row.WorkflowId).HasMaxLength(PinRecord.MaxIdLength);
            pin.Property(row => row.WidgetId).HasMaxLength(PinRecord.MaxIdLength);
            pin.Property(row => row.PortId).HasMaxLength(PinRecord.MaxIdLength);
            pin.Property(row => row.DataType).HasMaxLength(PinRecord.MaxIdLength);
            pin.HasIndex(row => new { row.ProjectId, row.WorkflowId, row.WidgetId, row.PortId }).IsUnique();
            pin.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ArtifactRecord>(artifact =>
        {
            artifact.ToTable("Artifacts");
            artifact.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            artifact.Property(row => row.WorkflowId).HasMaxLength(ArtifactRecord.MaxIdLength);
            artifact.Property(row => row.NodeId).HasMaxLength(ArtifactRecord.MaxIdLength);
            artifact.Property(row => row.DefinitionHash).HasMaxLength(64);
            artifact.Property(row => row.Folder).HasConversion<string>().HasMaxLength(16);
            artifact.Property(row => row.Kind).HasMaxLength(Core.Artifacts.ArtifactNames.MaxKindLength);
            artifact.Property(row => row.Subject).HasMaxLength(Core.Artifacts.ArtifactNames.MaxSubjectLength);
            artifact.Property(row => row.Qualifier).HasMaxLength(Core.Artifacts.ArtifactNames.MaxKindLength);
            artifact.Property(row => row.Hash).HasMaxLength(64);
            artifact.Property(row => row.OpKey).HasMaxLength(64);
            artifact.Property(row => row.RelativePath).HasMaxLength(ArtifactRecord.MaxPathLength);
            artifact.Property(row => row.MediaType).HasMaxLength(100);
            artifact.Property(row => row.Sensitivity).HasConversion<string>().HasMaxLength(16);
            artifact.Property(row => row.Status).HasConversion<string>().HasMaxLength(16);
            artifact.Property(row => row.ProducerVersion).HasMaxLength(140);
            artifact.HasIndex(row => new { row.WorkspaceId, row.ProjectId, row.WorkflowId, row.NodeId, row.OpKey });
            artifact.HasIndex(row => new { row.WorkspaceId, row.Status, row.LastUsedAt });
            artifact.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ArtifactUseRecord>(use =>
        {
            use.ToTable("ArtifactUses");
            use.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            use.Property(row => row.RootRunId).HasMaxLength(64);
            use.Property(row => row.RunId).HasMaxLength(64);
            use.Property(row => row.CallPath).HasMaxLength(ArtifactRecord.MaxPathLength);
            use.Property(row => row.StepId).HasMaxLength(140);
            use.Property(row => row.Role).HasMaxLength(16);
            use.HasIndex(row => row.ArtifactId);
            use.HasIndex(row => new { row.WorkspaceId, row.RunId });
            use.HasOne<ArtifactRecord>().WithMany().HasForeignKey(row => row.ArtifactId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FingerprintRecord>(fingerprint =>
        {
            fingerprint.ToTable("Fingerprints");
            fingerprint.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            fingerprint.Property(row => row.Store).HasMaxLength(DocumentStore.MaxNameLength);
            fingerprint.Property(row => row.Path).HasMaxLength(FingerprintRecord.MaxPathLength);
            fingerprint.Property(row => row.ETag).HasMaxLength(200);
            fingerprint.Property(row => row.Sha256).HasMaxLength(64);
            fingerprint.HasIndex(row => new { row.WorkspaceId, row.Store, row.Path }).IsUnique();
            fingerprint.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SourceDescription>(description =>
        {
            description.ToTable("SourceDescriptions");
            description.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            description.Property(row => row.Source).HasMaxLength(SourceDescription.MaxNameLength);
            description.Property(row => row.Table).HasMaxLength(SourceDescription.MaxNameLength);
            description.Property(row => row.Object).HasMaxLength(SourceDescription.MaxNameLength);
            description.Property(row => row.SourceName).HasMaxLength(SourceDescription.MaxNameLength);
            description.Property(row => row.Name).HasMaxLength(SourceDescription.MaxNameLength);
            description.Property(row => row.Fingerprint).HasMaxLength(64);
            description.Property(row => row.ReadHash).HasMaxLength(64);
            description.Property(row => row.Version).IsConcurrencyToken();
            description.HasIndex(row => new { row.WorkspaceId, row.Source, row.Table, row.Object }).IsUnique();
            description.HasIndex(row => new { row.WorkspaceId, row.UsedAt });
            description.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SourceEdit>(edit =>
        {
            edit.ToTable("SourceEdits");
            edit.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            edit.Property(row => row.Source).HasMaxLength(SourceDescription.MaxNameLength);
            edit.Property(row => row.Table).HasMaxLength(SourceDescription.MaxNameLength);
            edit.Property(row => row.Object).HasMaxLength(SourceDescription.MaxNameLength);
            edit.Property(row => row.SourceName).HasMaxLength(SourceDescription.MaxNameLength);
            edit.Property(row => row.Name).HasMaxLength(SourceDescription.MaxNameLength);
            edit.Property(row => row.Edits).HasMaxLength(SourceEdit.MaxEditsLength);
            edit.Property(row => row.UpdatedBy).HasMaxLength(OntologyRecord.MaxUpdatedByLength);
            edit.Property(row => row.Version).IsConcurrencyToken();
            edit.HasIndex(row => new { row.WorkspaceId, row.Source, row.Table, row.Object }).IsUnique();
            edit.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Template>(template =>
        {
            template.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            template.Property(row => row.Title).HasMaxLength(Template.MaxTitleLength);
            template.Property(row => row.Description).HasMaxLength(Template.MaxDescriptionLength);
            template.Property(row => row.Category).HasMaxLength(Template.MaxCategoryLength);
            template.HasIndex(row => new { row.WorkspaceId, row.CreatedAt });
            template.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<OntologyRecord>(ontology =>
        {
            ontology.ToTable("Ontologies");
            ontology.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            ontology.Property(row => row.Name).HasMaxLength(OntologyRecord.MaxNameLength).UseCollation("NOCASE");
            ontology.Property(row => row.Description).HasMaxLength(OntologyRecord.MaxDescriptionLength);
            ontology.Property(row => row.Format).HasConversion<string>().HasMaxLength(8);
            ontology.Property(row => row.Document).HasMaxLength(Core.Ontology.OntologyLimits.MaxBytes);
            ontology.Property(row => row.Suggested).HasMaxLength(Core.Ontology.OntologyLimits.MaxBytes);
            ontology.Property(row => row.Layout).HasMaxLength(OntologyRecord.MaxLayoutLength);
            ontology.Property(row => row.UpdatedBy).HasMaxLength(OntologyRecord.MaxUpdatedByLength);
            ontology.Property(row => row.Version).IsConcurrencyToken();
            ontology.HasIndex(row => new { row.WorkspaceId, row.Name }).IsUnique();
            ontology.HasOne<Workspace>().WithMany().HasForeignKey(row => row.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AuditEvent>(audit =>
        {
            // A workspace reads only its own events (R4.10); events with no workspace, such as a failed sign-in, are read
            // only where there is no current workspace. AuditEvent isn't IWorkspaceOwned: an event may have no workspace,
            // and events are only ever added.
            audit.HasQueryFilter(row => row.WorkspaceId == CurrentWorkspaceId);
            audit.Property(row => row.Type).HasMaxLength(AuditEvent.MaxTypeLength);
            audit.Property(row => row.Details).HasMaxLength(AuditEvent.MaxDetailsLength);
            audit.HasIndex(row => new { row.WorkspaceId, row.OccurredAt });
            audit.HasIndex(row => row.OccurredAt);
        });
    }

    /// <summary>
    /// Stamps new rows with the current workspace and refuses rows of any other workspace. Without a current
    /// workspace, only new rows that name their workspace may be saved (first-run setup adds the Echo credential that
    /// way); changing or deleting a workspace's rows needs that workspace to be the current one.
    /// </summary>
    private void CheckWorkspaces()
    {
        foreach (var entry in ChangeTracker.Entries<IWorkspaceOwned>().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (CurrentWorkspaceId is null && entry.State is not EntityState.Added)
            {
                throw new InvalidOperationException($"A {entry.Metadata.ClrType.Name} can't be changed or deleted without a current workspace.");
            }

            if (entry.Entity.WorkspaceId == Guid.Empty)
            {
                entry.Entity.WorkspaceId = CurrentWorkspaceId
                    ?? throw new InvalidOperationException($"A new {entry.Metadata.ClrType.Name} needs a workspace, and there is no current one.");
            }
            else if (CurrentWorkspaceId is { } current && entry.Entity.WorkspaceId != current)
            {
                throw new InvalidOperationException($"A {entry.Metadata.ClrType.Name} of another workspace can't be saved here.");
            }
        }
    }
}
