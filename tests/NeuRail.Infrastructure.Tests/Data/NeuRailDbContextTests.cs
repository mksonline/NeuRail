using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Tests.Data;

/// <summary>Workspace isolation lives in the database context, so it is tested on a real (in-memory) SQLite database.</summary>
public sealed class NeuRailDbContextTests : IDisposable
{
    private readonly TestDatabase _database = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Migrations_Applied_MatchTheModel()
    {
        using var db = _database.CreateContext(null);

        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Query_RowsOfAnotherWorkspace_AreNeverFound()
    {
        var mine = _database.AddWorkspace("Mine");
        var theirs = _database.AddWorkspace("Theirs");
        var project = _database.AddProject(theirs);
        await using var db = _database.CreateContext(mine);

        Assert.Empty(await db.Projects.ToListAsync(Token));
        Assert.Null(await db.Projects.FirstOrDefaultAsync(row => row.Id == project.Id, Token));
        Assert.Null(await db.Projects.FindAsync([project.Id], Token));
    }

    [Fact]
    public async Task Query_WithoutAWorkspace_FindsNothing()
    {
        _database.AddProject(_database.AddWorkspace());
        await using var db = _database.CreateContext(null);

        Assert.Empty(await db.Projects.ToListAsync(Token));
        Assert.Empty(await db.Credentials.ToListAsync(Token));
    }

    [Fact]
    public async Task SaveChanges_NewRowWithoutWorkspace_TakesTheCurrentOne()
    {
        var workspace = _database.AddWorkspace();
        await using var db = _database.CreateContext(workspace);
        var project = new Project { Id = Guid.NewGuid(), Name = "Stamped" };

        db.Projects.Add(project);
        await db.SaveChangesAsync(Token);

        Assert.Equal(workspace, project.WorkspaceId);
    }

    [Fact]
    public async Task SaveChanges_RowOfAnotherWorkspace_IsRefused()
    {
        var mine = _database.AddWorkspace("Mine");
        var theirs = _database.AddWorkspace("Theirs");
        await using var db = _database.CreateContext(mine);

        db.Projects.Add(new Project { Id = Guid.NewGuid(), WorkspaceId = theirs, Name = "Sneaky" });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Token));
        Assert.Contains("another workspace", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveChanges_NewRowAndNoWorkspace_IsRefused()
    {
        using var db = _database.CreateContext(null);

        db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = "Homeless" });

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void SaveChanges_NoCurrentWorkspaceAndAnExplicitOne_IsAccepted()
    {
        var workspace = _database.AddWorkspace();
        using (var setup = _database.CreateContext(null))
        {
            setup.Credentials.Add(new Credential { Id = Guid.NewGuid(), WorkspaceId = workspace, Name = "Echo", Kind = "echo" });
            setup.SaveChanges();
        }

        using var db = _database.CreateContext(workspace);
        Assert.Equal("Echo", Assert.Single(db.Credentials).Name);
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public void SaveChanges_NoCurrentWorkspaceChangingAWorkspacesRow_IsRefused(EntityState state)
    {
        var workspace = _database.AddWorkspace();
        var id = Guid.NewGuid();
        using (var setup = _database.CreateContext(workspace))
        {
            setup.Credentials.Add(new Credential { Id = id, Name = "Echo", Kind = "echo" });
            setup.SaveChanges();
        }

        using (var db = _database.CreateContext(null))
        {
            var row = new Credential { Id = id, WorkspaceId = workspace, Name = "Renamed", Kind = "echo" };
            db.Credentials.Attach(row);
            db.Entry(row).State = state;

            var exception = Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
            Assert.Contains("without a current workspace", exception.Message, StringComparison.Ordinal);
        }

        using var check = _database.CreateContext(workspace);
        Assert.Equal("Echo", Assert.Single(check.Credentials).Name);
    }

    [Fact]
    public async Task SaveChanges_DuplicateCredentialName_IsRefusedInTheSameWorkspaceOnly()
    {
        var mine = _database.AddWorkspace("Mine");
        var theirs = _database.AddWorkspace("Theirs");
        await using (var other = _database.CreateContext(theirs))
        {
            other.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Local Ollama", Kind = "ollama" });
            await other.SaveChangesAsync(Token);
        }

        await using var db = _database.CreateContext(mine);
        db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Local Ollama", Kind = "ollama" });
        await db.SaveChangesAsync(Token);
        db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Local Ollama", Kind = "echo" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
    }

    [Fact]
    public async Task Delete_Project_DeletesItsWorkflowsAndFiles()
    {
        var workspace = _database.AddWorkspace();
        var project = _database.AddProject(workspace);
        await using (var setup = _database.CreateContext(workspace))
        {
            setup.Workflows.Add(new ProjectWorkflow { Id = Guid.NewGuid(), ProjectId = project.Id, WorkflowId = "main", Document = "{}" });
            setup.Files.Add(new StoredFile { Id = Guid.NewGuid(), ProjectId = project.Id, FileName = "sample.md" });
            await setup.SaveChangesAsync(Token);
        }

        await using var db = _database.CreateContext(workspace);
        db.Projects.Remove(await db.Projects.SingleAsync(Token));
        await db.SaveChangesAsync(Token);

        Assert.Empty(await db.Workflows.ToListAsync(Token));
        Assert.Empty(await db.Files.ToListAsync(Token));
    }

    [Fact]
    public void Constructor_NullWorkspaceContext_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new NeuRailDbContext(new DbContextOptionsBuilder<NeuRailDbContext>().Options, null!));
    }

    public void Dispose() => _database.Dispose();
}
