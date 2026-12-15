using NeuRail.Core.Roles;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Sends a prompt to a chat model and returns the reply. It talks through an <see cref="Assistant"/> (R1.36) or through a
/// credential and a model of its own; a <see cref="Role"/> (R1.52) overrides the assistant's role.
/// </summary>
[Widget("flowchemy.llm-chat", "LLM Chat", "Models", Icon = "SmartToy",
    Description = "Sends a prompt to a chat model, directly or through an assistant, and returns the reply.")]
public sealed class LlmChatWidget : WidgetBase
{
    /// <summary>The prompt.</summary>
    [Input("Prompt")]
    public Input<string> Prompt { get; } = new();

    /// <summary>The model's reply.</summary>
    [Output("Response")]
    public Output<string> Response { get; } = new();

    /// <summary>A saved assistant of the workspace, as the alternative to <see cref="Credential"/> and <see cref="Model"/>.</summary>
    [Property("Assistant", Description = "A saved model setup. Choose an assistant, or a connection and a model.")]
    public AssistantRef Assistant { get; set; }

    /// <summary>The credential to talk through when no assistant is chosen.</summary>
    [Property("Connection")]
    public CredentialRef Credential { get; set; }

    /// <summary>The model when no assistant is chosen.</summary>
    [Property("Model", Placeholder = "e.g. llama3.2")]
    public string Model { get; set; } = string.Empty;

    /// <summary>A role that overrides the assistant's, such as <c>critic</c>.</summary>
    [Property("Role", Editor = Editors.Role, Description = "Who does the work. With an assistant, this overrides its role.")]
    public string? Role { get; set; }

    /// <summary>The role's dial levels, from 1 to 5, by dial id.</summary>
    [Property("Role dials", Editor = Editors.RoleDials, Group = PropertyGroup.Advanced)]
    public Dictionary<string, string> RoleDials { get; set; } = [];

    /// <summary>A system prompt of its own, added after the role's and the assistant's.</summary>
    [Property("System prompt", Editor = Editors.MultilineText, Group = PropertyGroup.Advanced)]
    public string? SystemPrompt { get; set; }

    /// <summary>The temperature when no assistant is chosen.</summary>
    [Property("Temperature", Min = 0, Max = 2, Group = PropertyGroup.Advanced)]
    public double Temperature { get; set; } = 0.7;

    /// <summary>The most tokens a reply may have when no assistant is chosen.</summary>
    [Property("Max output tokens", Min = 1, Group = PropertyGroup.Advanced)]
    public int? MaxOutputTokens { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        var direct = !Credential.IsEmpty || !string.IsNullOrWhiteSpace(Model);
        if (!Assistant.IsEmpty && direct)
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    "Choose an assistant, or a connection and a model, not both.",
                    "Clear the assistant, or clear the connection and the model.")
                .AtPath("assistant");
        }
        else if (Assistant.IsEmpty)
        {
            foreach (var (missing, path) in new[] { (Credential.IsEmpty, "credential"), (string.IsNullOrWhiteSpace(Model), "model") })
            {
                if (missing)
                {
                    yield return ValidationIssue.Error(
                            IssueCodes.RequiredPropertyMissing,
                            path == "credential" ? "Choose an assistant, or a connection." : "\"Model\" is required without an assistant.",
                            "Pick an assistant, or set the connection and the model.")
                        .AtPath(path);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(Role) && RoleCatalog.Find(Role) is null)
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{Role}\" isn't a role.",
                    "Pick one of: " + string.Join(", ", RoleCatalog.Starter.Select(role => role.Id)) + ".")
                .AtPath("role");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var settings = Assistant.IsEmpty
            ? new AssistantSettings { Credential = Credential, Model = Model, Temperature = Temperature, MaxOutputTokens = MaxOutputTokens }
            : await context.Services.GetRequiredService<IAssistantProvider>().GetAsync(Assistant, cancellationToken);
        var (roleId, dials) = string.IsNullOrWhiteSpace(Role) ? (settings.Role, settings.RoleDials) : (Role, RoleDials);
        var ownPrompt = string.Join("\n\n", new[] { settings.SystemPrompt, SystemPrompt }.Where(text => !string.IsNullOrWhiteSpace(text)));
        var systemPrompt = RoleCatalog.SystemPrompt(RoleCatalog.Find(roleId), dials, ownPrompt);

        var chat = await context.Services.GetRequiredService<IChatClientProvider>().GetAsync(settings.Credential, cancellationToken);
        List<ChatMessage> messages = [];
        if (systemPrompt is not null)
        {
            messages.Add(new ChatMessage(ChatRole.System, systemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, context.Get(Prompt)));
        var options = new ChatOptions { ModelId = settings.Model, Temperature = (float?)settings.Temperature, MaxOutputTokens = settings.MaxOutputTokens };
        var reply = await chat.GetResponseAsync(messages, options, cancellationToken);
        context.Set(Response, reply.Text);
    }
}
