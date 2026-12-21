using NeuRail.Core.Model;

namespace NeuRail.Core.Tests.Model;

public sealed class PortAddressTests
{
    [Theory]
    [InlineData("llm.prompt", "llm", "prompt")]
    [InlineData("llm-2.systemPrompt", "llm-2", "systemPrompt")]
    public void TryParse_ValidText_ReturnsAddress(string text, string widgetId, string portId)
    {
        Assert.True(PortAddress.TryParse(text, out var address));

        Assert.Equal(new PortAddress(widgetId, portId), address);
        Assert.Equal(text, address.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("llm")]
    [InlineData(".prompt")]
    [InlineData("llm.")]
    [InlineData("llm.prompt.extra")]
    [InlineData("LLM.prompt")]
    [InlineData("llm.Prompt")]
    [InlineData("llm.prompt\n")]
    public void TryParse_InvalidText_ReturnsFalse(string? text)
    {
        Assert.False(PortAddress.TryParse(text, out var address));

        Assert.Equal(default, address);
    }
}
