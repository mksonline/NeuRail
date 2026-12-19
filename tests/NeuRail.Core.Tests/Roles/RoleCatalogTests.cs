using NeuRail.Core.Roles;

namespace NeuRail.Core.Tests.Roles;

/// <summary>The starter roles and their dials (R1.37, R1.52).</summary>
public sealed class RoleCatalogTests
{
    [Fact]
    public void Starter_Always_HasTheEightRolesWithDials()
    {
        Assert.Equal(
            ["data-analyst", "creative-artist", "storyteller", "proof-reader", "teacher", "researcher", "brand-guardian", "critic"],
            RoleCatalog.Starter.Select(role => role.Id));
        Assert.All(RoleCatalog.Starter, role =>
        {
            Assert.NotEmpty(role.Dials);
            Assert.False(string.IsNullOrWhiteSpace(role.GoodAt));
            Assert.False(string.IsNullOrWhiteSpace(role.Instructions));
        });
    }

    [Theory]
    [InlineData("critic", "critic")]
    [InlineData("CRITIC", "critic")]
    [InlineData("nobody", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Find_Id_IgnoresCase(string? id, string? expected) => Assert.Equal(expected, RoleCatalog.Find(id)?.Id);

    [Theory]
    [InlineData("4", 4)]
    [InlineData("9", RoleDial.DefaultLevel)]
    [InlineData("0", RoleDial.DefaultLevel)]
    [InlineData("high", RoleDial.DefaultLevel)]
    public void LevelFrom_TextOutsideOneToFive_IsTheDefault(string level, int expected)
    {
        var dial = RoleCatalog.Find("critic")!.Dials[0];

        Assert.Equal(expected, dial.LevelFrom(new Dictionary<string, string> { [dial.Id] = level }));
    }

    [Fact]
    public void LevelFrom_NoLevel_IsTheDefault()
    {
        var dial = RoleCatalog.Find("critic")!.Dials[0];

        Assert.Equal(RoleDial.DefaultLevel, dial.LevelFrom(null));
    }

    [Fact]
    public void SystemPrompt_RoleAndOwnPrompt_PutsTheRoleFirstWithItsDials()
    {
        var critic = RoleCatalog.Find("critic")!;
        var dial = critic.Dials[0];

        var prompt = RoleCatalog.SystemPrompt(critic, new Dictionary<string, string> { [dial.Id] = "5" }, "Answer in French.");

        Assert.StartsWith(critic.Instructions, prompt, StringComparison.Ordinal);
        Assert.Contains(dial.Describe(5), prompt, StringComparison.Ordinal);
        Assert.EndsWith("\n\nAnswer in French.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemPrompt_NoRole_IsTheOwnPromptOrNone()
    {
        Assert.Equal("Be brief.", RoleCatalog.SystemPrompt(null, null, "Be brief."));
        Assert.Null(RoleCatalog.SystemPrompt(null, null, "  "));
    }

    [Fact]
    public void Describe_Level_SaysWhatTheEndsMean()
    {
        var dial = new RoleDial("depth", "Depth", "skim", "deep dive");

        Assert.Equal("Depth: 2 of 5 (1 is skim, 5 is deep dive).", dial.Describe(2));
    }
}
