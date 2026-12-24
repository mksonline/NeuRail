using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>The confirmation a project gives a tool before its first run, showing the script it confirms (DEC-033).</summary>
public sealed class ToolConfirmDialogTests : ClientTestContext
{
    private static readonly Guid ProjectId = Guid.NewGuid();

    [Fact]
    public async Task ConfirmAsync_Confirmed_SavesTheHashesShown()
    {
        var tool = Pending("<script>alert(1)</script>");
        var dialogs = RenderHosts();

        var confirming = InvokeConfirm();
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#confirm-Count")));
        Assert.Contains("&lt;script&gt;", dialogs.Find("#confirm-Count").InnerHtml, StringComparison.Ordinal);
        dialogs.On("#tool-confirm-ok", each => each.Click());

        Assert.True(await confirming);
        Assert.Contains($"ConfirmTools {ProjectId} {tool.Id}", Api.Calls);
    }

    [Fact]
    public async Task ConfirmAsync_Declined_SavesNothing()
    {
        Pending("print(1)");
        var dialogs = RenderHosts();

        var confirming = InvokeConfirm();
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#tool-confirm-cancel")));
        dialogs.On("#tool-confirm-cancel", each => each.Click());

        Assert.False(await confirming);
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("ConfirmTools", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConfirmAsync_NothingPending_ShowsNoDialog()
    {
        RenderHosts();

        Assert.False(await InvokeConfirm());
        Assert.False(await ToolConfirmDialog.ConfirmAsync(Services.GetRequiredService<IDialogService>(), Api, ProjectId, [], Xunit.TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true, "only reads")]
    [InlineData(false, "may change something")]
    public async Task ConfirmAsync_Tool_SaysWhetherItOnlyReads(bool onlyReads, string expected)
    {
        Api.PendingTools[Api.PendingTools.IndexOf(Pending("print(1)"))] = Api.PendingTools[^1] with { OnlyReads = onlyReads };
        var dialogs = RenderHosts();

        var confirming = InvokeConfirm();

        dialogs.WaitForAssertion(() => Assert.Contains(expected, dialogs.Markup, StringComparison.Ordinal));
        dialogs.On("#tool-confirm-cancel", each => each.Click());
        Assert.False(await confirming);
    }

    private Task<bool> InvokeConfirm() =>
        ToolConfirmDialog.ConfirmAsync(Services.GetRequiredService<IDialogService>(), Api, ProjectId, ["Count"], Xunit.TestContext.Current.CancellationToken);

    private ToolDto Pending(string script)
    {
        var tool = new ToolDto(
            Guid.NewGuid(), "Count", "Counts words", ToolLanguage.Python, script, [], [], new Dictionary<string, string> { ["KEY"] = "OpenAIKey" }, 30, true, "HASH",
            DateTime.UnixEpoch, DateTime.UnixEpoch);
        Api.PendingTools.Add(tool);
        return tool;
    }
}
