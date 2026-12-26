using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Assistants;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tests.Assistants;

/// <summary>Assistants are read by name in the request's workspace (R1.36).</summary>
public sealed class AssistantProviderTests : IDisposable
{
    private readonly TestDatabase _database = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAsync_NameInAnyCase_ReturnsItsSettings()
    {
        var workspace = _database.AddWorkspace();
        Add(workspace, "Reviewer", "{\"harshness\":\"4\"}");
        await using var db = _database.CreateContext(workspace);

        var settings = await new AssistantProvider(db).GetAsync(new AssistantRef("reviewer"), Token);

        // The assistant is its own connection since the vault (DEC-171): a widget opens it by the assistant's name.
        Assert.Equal((new CredentialRef("Reviewer"), "llama3.2", "critic", "Be brief.", 0.3, 100), (settings.Credential, settings.Model, settings.Role, settings.SystemPrompt, settings.Temperature, settings.MaxOutputTokens));
        Assert.Equal("4", settings.RoleDials!["harshness"]);
    }

    [Fact]
    public async Task GetAsync_AnotherWorkspacesAssistant_IsNotFound()
    {
        Add(_database.AddWorkspace("Other"), "Reviewer", null);
        var mine = _database.AddWorkspace();
        await using var db = _database.CreateContext(mine);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => new AssistantProvider(db).GetAsync(new AssistantRef("Reviewer"), Token));

        Assert.Equal("This workspace has no assistant named \"Reviewer\".", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void ReadDials_Unreadable_IsEmpty(string? json) => Assert.Empty(AssistantProvider.ReadDials(json));

    public void Dispose() => _database.Dispose();

    private void Add(Guid workspace, string name, string? dials)
    {
        using var db = _database.CreateContext(workspace);
        var now = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        db.Assistants.Add(new Assistant
        {
            Id = Guid.NewGuid(),
            Name = name,
            CredentialName = "Local",
            Model = "llama3.2",
            Role = "critic",
            RoleDials = dials,
            SystemPrompt = "Be brief.",
            Temperature = 0.3,
            MaxOutputTokens = 100,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.SaveChanges();
    }
}
