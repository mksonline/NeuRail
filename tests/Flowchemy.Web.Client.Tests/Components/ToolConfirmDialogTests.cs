using Bunit;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Components;
using Flowchemy.Web.Client.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Flowchemy.Web.Client.Tests.Components;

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
        dialogs.Find("#tool-confirm-ok").Click();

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
        dialogs.Find("#tool-confirm-cancel").Click();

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
