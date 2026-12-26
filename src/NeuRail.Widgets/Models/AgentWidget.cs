using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Models;

/// <summary>
/// The Agent card (R10.7, DEC-172): it names an agent of the project and gives it as its output to what works with
/// it. It calls no model and no tool. The editor's agent picker makes and changes the project's agents.
/// </summary>
[Widget(TypeId, "Agent", WidgetCategories.Think, Version = 2, Icon = "SupportAgent", Keywords = "ai, llm, model, assistant, role, persona, worker, tools",
    Description = "An agent of the project: its assistant, role, instructions and tools. Pick one or make one, and link it to what it works for.")]
public sealed class AgentWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.agent";

    /// <summary>The agent of the project.</summary>
    [Property("Agent", Required = true, Description = "An agent of the project. Every workflow of the project can pick it.")]
    public AgentRef Agent { get; set; }

    /// <summary>The agent, for what works with it.</summary>
    [Output("Agent", Description = "The agent, with its assistant's name and never a secret.")]
    public Output<AgentDefinition> Out { get; } = new();

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Set(Out, AgentModels.Find(context, Agent));
        return Task.CompletedTask;
    }
}
