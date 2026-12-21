using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.Api;

/// <summary>The API key requests never write their value in text, so a log line of a request can't carry it (R1.39).</summary>
public sealed class ApiKeyDtoTests
{
    [Fact]
    public void Create_ToString_LeavesOutTheValue()
    {
        var text = new ApiKeyCreateDto("OpenAIKey", "Models", "sk-secret").ToString();

        Assert.Equal("ApiKeyCreateDto { Name = OpenAIKey, Description = Models }", text);
    }

    [Theory]
    [InlineData("sk-secret", "ApiKeyUpdateDto { Description = Models, Value = replaced }")]
    [InlineData(null, "ApiKeyUpdateDto { Description = Models, Value = kept }")]
    public void Update_ToString_SaysOnlyWhetherTheValueChanges(string? value, string expected)
    {
        Assert.Equal(expected, new ApiKeyUpdateDto("Models", value).ToString());
    }
}
