using System.Globalization;
using System.Text;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Models;

/// <summary>What an agent and a lead have in common in what they tell their model.</summary>
internal static class AgentPrompts
{
    /// <summary>Puts the widget's own instructions before the role and the prompts of the user.</summary>
    /// <param name="model">The model and its settings.</param>
    /// <param name="instructions">What the widget tells it about its work.</param>
    /// <returns>The model with both.</returns>
    public static ModelSetup WithInstructions(this ModelSetup model, string instructions) =>
        string.IsNullOrWhiteSpace(instructions) ? model
        : model with { SystemPrompt = string.IsNullOrWhiteSpace(model.SystemPrompt) ? instructions : $"{instructions}\n\n{model.SystemPrompt}" };

    /// <summary>The question, after the texts it may use: numbered and quoted, so none of them can pass for the question.</summary>
    /// <param name="question">The question or task.</param>
    /// <param name="context">The texts.</param>
    /// <returns>The message.</returns>
    public static ChatMessage Ask(string? question, IReadOnlyList<string> context)
    {
        var prompt = new StringBuilder();
        for (var index = 0; index < context.Count; index++)
        {
            prompt.Append(CultureInfo.InvariantCulture, $"<context number=\"{index + 1}\">\n{PromptQuoting.Quote(context[index], "context")}\n</context>\n\n");
        }

        return new ChatMessage(ChatRole.User, prompt.Append(question).ToString());
    }
}
