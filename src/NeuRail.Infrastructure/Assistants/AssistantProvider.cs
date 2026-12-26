using System.Text.Json;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Assistants;

/// <summary>Reads assistants of the request's workspace for widgets (R1.36, DEC-030).</summary>
public sealed class AssistantProvider(NeuRailDbContext db) : IAssistantProvider
{
    /// <inheritdoc/>
    public async Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken)
    {
        var name = assistant.Name ?? string.Empty;
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no assistant named \"{name}\".", "Create it under Assistants, or pick another one in the widget.");
        return Settings(row);
    }

    /// <summary>The settings of an assistant row.</summary>
    /// <param name="row">The assistant.</param>
    /// <returns>Its settings.</returns>
    public static AssistantSettings Settings(Assistant row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new AssistantSettings
        {
            // The assistant is the connection now (DEC-171): a chat client is found by its name.
            Credential = new CredentialRef(row.Name),
            Model = row.Model,
            Role = row.Role,
            RoleDials = ReadDials(row.RoleDials),
            SystemPrompt = row.SystemPrompt,
            Temperature = row.Temperature,
            MaxOutputTokens = row.MaxOutputTokens,
        };
    }

    /// <summary>Reads stored dial levels; unreadable JSON reads as none.</summary>
    /// <param name="json">The stored levels.</param>
    /// <returns>The levels by dial id.</returns>
    public static IReadOnlyDictionary<string, string> ReadDials(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }
}
