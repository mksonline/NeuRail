using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NeuRail.Core.Services;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The dialog that asks for a run's values (R2.18, R9.9).</summary>
public sealed class RunInputsDialogTests : ClientTestContext
{
    [Fact]
    public async Task Default_NamesASharedVariable_LeavesTheFieldEmptyAndRuns()
    {
        var (dialogs, values) = Ask(new RunInput("Year", VariableType.Number, Required: true, "$var:DefaultYear"));

        Assert.True(string.IsNullOrEmpty(dialogs.Find("#run-input-Year").GetAttribute("value")));
        Assert.Contains("Empty: $var:DefaultYear, read when the run starts.", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#run-inputs-run", button => button.Click());

        // Nothing is sent for it, so the server reads the default.
        Assert.Empty((await values)!);
    }

    [Fact]
    public async Task Default_IsAValue_FillsTheFieldAndIsSent()
    {
        var (dialogs, values) = Ask(new RunInput("Year", VariableType.Number, Required: true, "2026"));

        Assert.Equal("2026", dialogs.Find("#run-input-Year").GetAttribute("value"));
        dialogs.On("#run-inputs-run", button => button.Click());

        Assert.Equal("2026", (await values)!["Year"]);
    }

    [Theory]
    [InlineData("", "Required.")]
    [InlineData("soon", "number")]
    [InlineData("$var:Other", "$var:")]
    public void Answer_ThatDoesntFit_SaysWhyAndWaits(string answer, string expected)
    {
        var (dialogs, _) = Ask(new RunInput("Year", VariableType.Number, Required: true, null));

        dialogs.On("#run-input-Year", field => field.Input(answer));

        dialogs.WaitForAssertion(() => Assert.Contains(dialogs.FindAll(".mud-input-error"), each => each.TextContent.Contains(expected, StringComparison.Ordinal)));
        Assert.True(dialogs.Find("#run-inputs-run").HasAttribute("disabled"));
    }

    private (IRenderedComponent<MudDialogProvider> Dialogs, Task<Dictionary<string, string>?> Values) Ask(RunInput input)
    {
        var dialogs = RenderHosts();
        Task<Dictionary<string, string>?>? values = null;
        dialogs.InvokeAsync(() => { values = RunInputsDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), [input], new Dictionary<string, string>()); });
        dialogs.WaitForElement("#run-inputs-run");
        return (dialogs, values!);
    }
}
