using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Names an agent of the project (DEC-172), as a model widget does, and says what the run gave it of that agent.</summary>
[Widget("test.agented", "Agented", "Testing")]
public sealed class AgentedWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Agent")]
    public AgentRef Agent { get; set; }

    [Property("Wait")]
    public bool Wait { get; set; }

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (Wait)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        var agents = context.Services.GetRequiredService<IProjectAgents>();
        var agent = agents.Find(Agent);
        context.Set(Text, agent is null
            ? $"nobody of {agents.All.Count}"
            : $"{agent.Name} on {agent.Assistant} with {agent.Tools?.Count ?? 0} tools, of {agents.All.Count}");
    }
}
