using AngleSharp.Dom;
using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Security page (owner decision Q17, R1.43): the username, and the password with the current one or a code from
/// the email; problems on their fields, a locked account's message, and no request when the passwords differ.
/// </summary>
public sealed class SecurityTests : ClientTestContext
{
    private const string Password = "correct horse battery";
    private const string NewPassword = "a brand new passphrase";

    [Fact]
    public void Render_AccountWithoutAUsername_SaysSoAndOffersToChooseOne()
    {
        var cut = Render<Security>();

        Assert.Equal("Security", cut.Find("h1#title").TextContent);
        Assert.NotNull(cut.Find("#no-username"));
        Assert.Contains("Choose a username", cut.Markup, StringComparison.Ordinal);
        Assert.True(string.IsNullOrEmpty(Field(cut, "username").GetAttribute("value")));
    }

    [Fact]
    public void Render_AccountWithAUsername_ShowsIt()
    {
        Api.Account = Api.Account with { UserName = "ada", HasUserName = true };

        var cut = Render<Security>();

        Assert.Contains("ada", cut.Find("#username-now").TextContent, StringComparison.Ordinal);
        Assert.Equal("ada", Field(cut, "username").GetAttribute("value"));
    }

    [Fact]
    public void Username_SaveButton_WaitsForANewNameAndThePassword()
    {
        var cut = Render<Security>();
        Assert.True(cut.Find("#save-username").HasAttribute("disabled"));

        cut.On(screen => Field(screen, "username").Input("ada.l"));
        Assert.True(cut.Find("#save-username").HasAttribute("disabled"));

        cut.On(screen => Field(screen, "username-password").Input(Password));
        Assert.False(cut.Find("#save-username").HasAttribute("disabled"));
    }

    [Fact]
    public void Username_Saved_ChangesItAndLoadsThePageAgain()
    {
        var cut = Render<Security>();
        cut.On(screen => Field(screen, "username").Input(" ada.l "));
        cut.On(screen => Field(screen, "username-password").Input(Password));

        cut.On(screen => Form(screen, "username-title").Submit());

        cut.WaitForAssertion(() => Assert.EndsWith("settings/security?changed=username", Navigation.Uri, StringComparison.Ordinal));
        Assert.True(Navigation.History.First().Options.ForceLoad);
        Assert.Contains($"ChangeUserName ada.l|{Password}", Api.Calls);
    }

    [Fact]
    public void Username_AfterTheReload_SaysItChanged()
    {
        Api.Account = Api.Account with { UserName = "ada.l", HasUserName = true };
        Navigation.NavigateTo("settings/security?changed=username");

        var cut = Render<Security>();

        Assert.Contains("Your username is now ada.l.", cut.Find("#username-saved").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Username_Problems_ShowOnTheirFields()
    {
        Api.FailWith(nameof(INeuRailApi.ChangeUserNameAsync), Problem("currentPassword", "That isn't your current password."));
        var cut = Render<Security>();
        cut.On(screen => Field(screen, "username").Input("ada.l"));
        cut.On(screen => Field(screen, "username-password").Input("wrong password"));

        cut.On(screen => Form(screen, "username-title").Submit());

        cut.WaitForAssertion(() => Assert.Contains("That isn't your current password.", cut.Markup, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll("#username-error"));
    }

    [Fact]
    public void Username_Locked_SaysWhatToDo()
    {
        Api.FailWith(nameof(INeuRailApi.ChangeUserNameAsync), new ApiException("For your safety, wait 15 minutes and try again.", 423));
        var cut = Render<Security>();
        cut.On(screen => Field(screen, "username").Input("ada.l"));
        cut.On(screen => Field(screen, "username-password").Input(Password));

        cut.On(screen => Form(screen, "username-title").Submit());

        cut.WaitForAssertion(() => Assert.Equal("For your safety, wait 15 minutes and try again.", cut.Find("#username-error").TextContent.Trim()));
    }

    [Fact]
    public void Password_WithTheCurrentOne_ChangesItAndClearsTheFields()
    {
        var cut = Render<Security>();
        cut.On(screen => Field(screen, "current-password").Input(Password));
        cut.On(screen => Field(screen, "new-password").Input(NewPassword));
        cut.On(screen => Field(screen, "confirm-password").Input(NewPassword));

        cut.On(screen => Form(screen, "password-title").Submit());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#password-saved")));
        Assert.Contains($"ChangePassword {Password}|{NewPassword}", Api.Calls);
        Assert.True(string.IsNullOrEmpty(Field(cut, "new-password").GetAttribute("value")));
    }

    [Fact]
    public void Password_ConfirmationDiffers_SaysSoWithoutAsking()
    {
        var cut = Render<Security>();
        cut.On(screen => Field(screen, "current-password").Input(Password));
        cut.On(screen => Field(screen, "new-password").Input(NewPassword));
        cut.On(screen => Field(screen, "confirm-password").Input("another passphrase"));

        cut.On(screen => Form(screen, "password-title").Submit());

        Assert.Contains("The new passwords don't match.", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("ChangePassword", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, true, "Codes go only to a confirmed email")]
    [InlineData(true, false, "can't send email yet")]
    public void Password_CodesUnavailable_SaysWhyAndOffersOnlyTheCurrentPassword(bool confirmed, bool mailAvailable, string why)
    {
        Api.Account = Api.Account with { EmailConfirmed = confirmed, MailAvailable = mailAvailable };

        var cut = Render<Security>();

        Assert.Contains(why, cut.Find("#codes-unavailable").InnerHtml, StringComparison.Ordinal);
        Assert.True(cut.Find("#proof-code").HasAttribute("disabled"));
    }

    [Fact]
    public void Password_WithACode_SendsItThenChangesThePassword()
    {
        Api.Account = Api.Account with { EmailConfirmed = true };
        var cut = Render<Security>();

        cut.On("#proof-code", each => each.Click());
        cut.On("#send-code", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#code-sent")));
        cut.On(screen => Field(screen, "code").Input("123 456"));
        cut.On(screen => Field(screen, "new-password").Input(NewPassword));
        cut.On(screen => Field(screen, "confirm-password").Input(NewPassword));
        cut.On(screen => Form(screen, "password-title").Submit());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#password-saved")));
        Assert.Equal(["GetAccount", "SendPasswordCode", $"ResetPassword 123 456|{NewPassword}"], Api.Calls);
    }

    [Fact]
    public void Password_WrongCode_ShowsOnTheCodeField()
    {
        Api.Account = Api.Account with { EmailConfirmed = true };
        Api.FailWith(nameof(INeuRailApi.ResetPasswordAsync), Problem("code", "That code is wrong or has expired."));
        var cut = Render<Security>();
        cut.On("#proof-code", each => each.Click());
        cut.On("#send-code", each => each.Click());
        cut.On(screen => Field(screen, "code").Input("000000"));
        cut.On(screen => Field(screen, "new-password").Input(NewPassword));
        cut.On(screen => Field(screen, "confirm-password").Input(NewPassword));

        cut.On(screen => Form(screen, "password-title").Submit());

        cut.WaitForAssertion(() => Assert.Contains("That code is wrong or has expired.", cut.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Password_ProblemForAFieldTheCardDoesntShow_ShowsInItsAlert()
    {
        Api.Account = Api.Account with { EmailConfirmed = true };
        Api.FailWith(nameof(INeuRailApi.SendPasswordCodeAsync), Problem("email", "Confirm your email first."));
        var cut = Render<Security>();
        cut.On("#proof-code", each => each.Click());

        cut.On("#send-code", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Confirm your email first.", cut.Find("#password-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Password_CodeSent_SaysSoAsAStatusAndLabelsTheChoice()
    {
        Api.Account = Api.Account with { EmailConfirmed = true };
        var cut = Render<Security>();
        cut.On("#proof-code", each => each.Click());

        cut.On("#send-code", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("status", cut.Find("#code-sent").GetAttribute("role")));
        Assert.Equal("proof-label", cut.Find("[aria-labelledby=proof-label]").GetAttribute("aria-labelledby"));
        Assert.NotNull(cut.Find("#proof-label"));
    }

    [Fact]
    public void Load_Fails_SaysWhy()
    {
        Api.FailWith(nameof(INeuRailApi.GetAccountAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));

        var cut = Render<Security>();

        Assert.Contains("reach the server", cut.Find("#error").TextContent, StringComparison.Ordinal);
    }

    private static ApiException Problem(string field, string message) =>
        new("Check the highlighted fields.", 400, new Dictionary<string, string[]> { [field] = [message] });

    private static IElement Form(IRenderedComponent<Security> cut, string cardTitleId) => cut.Find($"section[aria-labelledby={cardTitleId}] form");
}
