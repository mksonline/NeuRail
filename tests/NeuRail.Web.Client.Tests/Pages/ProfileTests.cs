using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Profile page (owner decision Q17, R1.44): the personal details saved together, and the email confirmed or
/// changed in its dialog with a code, or without one on a server that can't send email.
/// </summary>
public sealed class ProfileTests : ClientTestContext
{
    private const string Password = "correct horse battery";

    [Fact]
    public void Render_Account_ShowsTheDetailsAndTheEmailState()
    {
        Api.Account = Api.Account with { FullName = "Ada Lovelace", PhoneNumber = "+44 20 7946 0958", DateOfBirth = new DateOnly(1990, 12, 10) };

        var cut = Render<Profile>();

        Assert.Equal("Profile", cut.Find("h1#title").TextContent);
        Assert.Equal(("Ada Lovelace", "+44 20 7946 0958", "1990-12-10"), (Field(cut, "full-name").GetAttribute("value"), Field(cut, "phone").GetAttribute("value"), Field(cut, "date-of-birth").GetAttribute("value")));
        Assert.Equal("ada@neurail.test", cut.Find("#email").TextContent.Trim());
        Assert.Contains("Not confirmed", cut.Find("#email-state").TextContent, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("#confirm-email"));
    }

    [Fact]
    public void Render_ConfirmedEmail_OffersOnlyAChange()
    {
        Api.Account = Api.Account with { EmailConfirmed = true };

        var cut = Render<Profile>();

        Assert.Contains("Confirmed", cut.Find("#email-state").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#confirm-email"));
        Assert.NotNull(cut.Find("#change-email"));
    }

    [Fact]
    public void Render_ServerWithoutMail_SaysTheAddressCantBeConfirmed()
    {
        Api.Account = Api.Account with { MailAvailable = false };

        var cut = Render<Profile>();

        Assert.Contains("can't send email yet", cut.Find("#email-note").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#confirm-email"));
    }

    [Fact]
    public void Save_Details_SendsThemAndSaysSaved()
    {
        Api.Account = Api.Account with { DateOfBirth = new DateOnly(1990, 12, 10) };
        var cut = Render<Profile>();
        cut.On(screen => Field(screen, "full-name").Change("Ada Lovelace"));
        cut.On(screen => Field(screen, "phone").Change("+44 20 7946 0958"));

        cut.On("section[aria-labelledby=details-title] form", each => each.Submit());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#profile-saved")));
        Assert.Contains("SaveProfile Ada Lovelace|+44 20 7946 0958|1990-12-10", Api.Calls);
    }

    [Fact]
    public void Save_Problems_ShowOnTheirFields()
    {
        Api.FailWith(
            nameof(INeuRailApi.SaveProfileAsync),
            new ApiException("Check the highlighted fields.", 400, new Dictionary<string, string[]> { ["phoneNumber"] = ["Use digits, spaces and + ( ) -, at most 32 characters."] }));
        var cut = Render<Profile>();
        cut.On(screen => Field(screen, "phone").Change("call me"));

        cut.On("section[aria-labelledby=details-title] form", each => each.Submit());

        cut.WaitForAssertion(() => Assert.Contains("Use digits, spaces and + ( ) -", cut.Markup, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll("#profile-saved"));
    }

    [Fact]
    public void ConfirmEmail_WithTheCode_ConfirmsIt()
    {
        var dialogs = RenderHosts();
        var cut = Render<Profile>();

        cut.On("#confirm-email", each => each.Click());

        dialogs.WaitForElement("#email-cancel");
        dialogs.On("#email-send", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#email-code-sent")));
        dialogs.On(screen => Field(screen, "email-code").Input("123456"));
        dialogs.On("#email-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Email confirmed.", cut.Find("#email-saved").TextContent.Trim()));
        Assert.Contains("Confirmed", cut.Find("#email-state").TextContent, StringComparison.Ordinal);
        Assert.Equal(["GetAccount", "SendEmailCode ada@neurail.test|", "ChangeEmail ada@neurail.test|123456"], Api.Calls);
    }

    [Fact]
    public void ChangeEmail_WithThePasswordAndTheCode_MovesIt()
    {
        var dialogs = RenderHosts();
        var cut = Render<Profile>();

        cut.On("#change-email", each => each.Click());

        // The dialog renders asynchronously; on a slow run it isn't there yet right after the click.
        dialogs.WaitForAssertion(() => Field(dialogs, "new-email"));
        dialogs.On(screen => Field(screen, "new-email").Input(" new@neurail.test "));
        dialogs.On(screen => Field(screen, "email-password").Input(Password));
        dialogs.On("#email-send", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("new@neurail.test", dialogs.Find("#email-code-sent").TextContent, StringComparison.Ordinal));
        dialogs.On(screen => Field(screen, "email-code").Input("654321"));
        dialogs.On("#email-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Your email is now new@neurail.test. Use it to sign in.", cut.Find("#email-saved").TextContent, StringComparison.Ordinal));
        Assert.Contains($"SendEmailCode new@neurail.test|{Password}", Api.Calls);
        Assert.Contains("ChangeEmail new@neurail.test|654321", Api.Calls);
    }

    [Fact]
    public void ChangeEmail_ServerWithoutMail_SavesItUnconfirmed()
    {
        Api.Account = Api.Account with { MailAvailable = false };
        var dialogs = RenderHosts();
        var cut = Render<Profile>();

        cut.On("#change-email", each => each.Click());

        dialogs.WaitForElement("#email-cancel");
        Assert.NotNull(dialogs.Find("#email-no-mail"));
        dialogs.On(screen => Field(screen, "new-email").Input("new@neurail.test"));
        dialogs.On(screen => Field(screen, "email-password").Input(Password));
        dialogs.On("#email-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("stays unconfirmed", cut.Find("#email-saved").TextContent, StringComparison.Ordinal));
        Assert.Contains($"SetEmail new@neurail.test|{Password}", Api.Calls);
    }

    [Fact]
    public void EmailDialog_Cancelled_ChangesNothing()
    {
        var dialogs = RenderHosts();
        var cut = Render<Profile>();

        cut.On("#change-email", each => each.Click());

        dialogs.WaitForElement("#email-cancel");
        dialogs.On("#email-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#email-cancel")));
        Assert.Empty(cut.FindAll("#email-saved"));
        Assert.Equal(["GetAccount"], Api.Calls);
    }

    [Fact]
    public void EmailDialog_UseADifferentAddress_GoesBackToTheAddress()
    {
        var dialogs = RenderHosts();
        Render<Profile>().On("#change-email", each => each.Click());
        dialogs.WaitForElement("#email-cancel");
        dialogs.On(screen => Field(screen, "new-email").Input("new@neurail.test"));
        dialogs.On(screen => Field(screen, "email-password").Input(Password));
        dialogs.On("#email-send", each => each.Click());
        dialogs.WaitForElement("#email-code-sent");

        dialogs.On("#email-other", each => each.Click());

        // MudButton calls OnClick from its own async handler, so the dialog can change after Click returns (Iteration 4 close).
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#email-code")));
        Assert.NotNull(Field(dialogs, "new-email"));
    }

    [Fact]
    public void EmailDialog_WrongCode_ShowsOnTheCodeField()
    {
        Api.FailWith(nameof(INeuRailApi.ChangeEmailAsync), new ApiException("Check the highlighted fields.", 400, new Dictionary<string, string[]> { ["code"] = ["That code is wrong or has expired."] }));
        var dialogs = RenderHosts();
        Render<Profile>().On("#confirm-email", each => each.Click());
        dialogs.WaitForElement("#email-cancel");
        dialogs.On("#email-send", each => each.Click());
        dialogs.WaitForElement("#email-code-sent");
        dialogs.On(screen => Field(screen, "email-code").Input("000000"));

        dialogs.On("#email-confirm", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("That code is wrong or has expired.", dialogs.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void EmailDialog_AddressProblemAtTheCodeStep_ShowsInTheAlert()
    {
        Api.FailWith(nameof(INeuRailApi.ChangeEmailAsync), new ApiException("Check the highlighted fields.", 400, new Dictionary<string, string[]> { ["email"] = ["Another account uses this email."] }));
        var dialogs = RenderHosts();
        Render<Profile>().On("#confirm-email", each => each.Click());
        dialogs.WaitForElement("#email-cancel");
        dialogs.On("#email-send", each => each.Click());
        dialogs.WaitForElement("#email-code-sent");
        dialogs.On(screen => Field(screen, "email-code").Input("123456"));

        dialogs.On("#email-confirm", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Another account uses this email.", dialogs.Find("#email-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void EmailDialog_SendingFails_SaysWhy()
    {
        Api.FailWith(nameof(INeuRailApi.SendEmailCodeAsync), new ApiException("You've asked for a code a moment ago. Wait a minute, then try again.", 429));
        var dialogs = RenderHosts();
        Render<Profile>().On("#confirm-email", each => each.Click());
        dialogs.WaitForElement("#email-cancel");

        dialogs.On("#email-send", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Wait a minute", dialogs.Find("#email-error").TextContent, StringComparison.Ordinal));
    }
}
