using Microsoft.AspNetCore.Components.Forms;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>Gives pages and the API client a fixed antiforgery token, or none.</summary>
/// <param name="token">The token value, or <see langword="null"/> for a page without one.</param>
public sealed class FakeAntiforgery(string? token) : AntiforgeryStateProvider
{
    /// <summary>The form field name Blazor uses for the token.</summary>
    public const string FormFieldName = "__RequestVerificationToken";

    /// <inheritdoc />
    public override AntiforgeryRequestToken? GetAntiforgeryToken() => token is null ? null : new AntiforgeryRequestToken(token, FormFieldName);
}
