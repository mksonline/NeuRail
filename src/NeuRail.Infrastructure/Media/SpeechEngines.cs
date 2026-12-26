using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Readiness;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Finds the speech engine for a voice source (M13.2 plan §12 D2): Local is the system's own voices on Windows
/// when the detector finds them (M13.4d), else Flite when it finds that; a
/// credential of this workspace must be OpenAI-compatible, and counts as local when its base URL is on this computer or
/// the private network (the same rule as for chat credentials).
/// </summary>
/// <param name="programs">Starts Flite.</param>
/// <param name="connections">Opens a connection by name.</param>
/// <param name="httpClients">Creates the guarded HTTP clients.</param>
public sealed class SpeechEngines(MediaPrograms programs, ModelConnections connections, IHttpClientFactory httpClients) : ISpeechEngines
{
    /// <inheritdoc />
    public async Task<ISpeechEngine?> GetAsync(SpeechSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.IsLocalEngine)
        {
            if (SystemSpeechEngine.IsSupported && await programs.FindAsync(EnvironmentDetector.SystemVoice, cancellationToken).ConfigureAwait(false) is not null)
            {
                return new SystemSpeechEngine(programs);
            }

            return await programs.FindAsync(EnvironmentDetector.Flite, cancellationToken).ConfigureAwait(false) is null ? null : new FliteSpeechEngine(programs);
        }

        var name = source.Credential.Name ?? string.Empty;
        var connection = await connections.OpenAsync(name, "Create it under Credentials, or choose Local as the Voice source.", cancellationToken).ConfigureAwait(false);
        if (connection.Kind.Id != OpenAICompatibleCredentialKind.KindId)
        {
            throw new WidgetException($"The credential \"{name}\" isn't an OpenAI-compatible one, so it has no speech voice.", "Choose an OpenAI-compatible credential, or Local.");
        }

        return new OpenAiCompatibleSpeechEngine(httpClients, connection.Values, name, connection.IsLocal);
    }
}
