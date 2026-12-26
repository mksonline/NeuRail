using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Engine;

/// <summary>
/// The services one step's widget sees (DEC-091, DEC-092): the run's, with chat and embedding providers whose clients
/// add each call's usage to the step's <see cref="UsageCounter"/>, and document stores and the table source that record
/// what the step read and wrote in its <see cref="StepReads"/>. Every model call and store read goes through these
/// services (widgets can't do their own I/O, NR1001–NR1005), so tokens and reads are counted for every widget without
/// widget code. A widget gets only the types the host registered as widget services (<see cref="WidgetServiceType"/>,
/// DEC-106): everything else resolves to <see langword="null"/>, this provider and the host's included. The host's
/// artifact workspace, fingerprints and source tags are never handed to a widget, even when listed: it gets its own scoped store
/// from <c>IWidgetContext.Artifacts</c>.
/// </summary>
internal sealed class StepServices(RunServices inner, UsageCounter usage, StepReads reads, ISourceFingerprints? fingerprints, ISourceTags? tags, string workspaceId) : IServiceProvider
{
    private SourceChecker? _checker;

    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(IArtifactWorkspace) || serviceType == typeof(ISourceFingerprints) || serviceType == typeof(ISourceTags))
        {
            return null;
        }

        var service = inner.Widget(serviceType);
        return service switch
        {
            IChatClientProvider chat when serviceType == typeof(IChatClientProvider) => new CountingChatClientProvider(chat, usage),
            IEmbeddingProvider embedding when serviceType == typeof(IEmbeddingProvider) => new CountingEmbeddingProvider(embedding, usage),
            IDocumentStores stores when serviceType == typeof(IDocumentStores) => new RecordingDocumentStores(stores, reads, Checker(stores)),
            IDataTableSource tables when serviceType == typeof(IDataTableSource) => inner.Host(typeof(IDocumentStores)) is IDocumentStores stores
                ? new RecordingDataTableSource(new SharedDataTableSource(tables, inner.SharedReads), stores, reads, Checker(stores))
                : Unverifiable(new SharedDataTableSource(tables, inner.SharedReads)),
            _ => service,
        };
    }

    private SourceChecker Checker(IDocumentStores stores) => _checker ??= new SourceChecker(stores, fingerprints, tags, workspaceId);

    // Without document stores a CSV read can't be fingerprinted either.
    private IDataTableSource Unverifiable(IDataTableSource tables)
    {
        reads.Unverifiable();
        return tables;
    }

    private sealed class CountingChatClientProvider(IChatClientProvider inner, UsageCounter usage) : IChatClientProvider
    {
        public async Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) =>
            new CountingChatClient(await inner.GetAsync(credential, cancellationToken).ConfigureAwait(false), usage);
    }

    private sealed class CountingEmbeddingProvider(IEmbeddingProvider inner, UsageCounter usage) : IEmbeddingProvider
    {
        public async Task<IEmbeddingGenerator<string, Embedding<float>>> GetAsync(CredentialRef credential, CancellationToken cancellationToken) =>
            new CountingEmbeddingGenerator(await inner.GetAsync(credential, cancellationToken).ConfigureAwait(false), usage);
    }

    private sealed class CountingChatClient(IChatClient inner, UsageCounter usage) : DelegatingChatClient(inner)
    {
        // Only the client's description goes through (DEC-106): asking for the provider's own client type would hand a
        // widget the raw client behind the counting, and with it calls the contract doesn't offer.
        public override object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(ChatClientMetadata) ? base.GetService(serviceType, serviceKey) : null;

        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
                usage.Add(response.Usage);
                return response;
            }
            catch (WidgetException exception) when (exception.Data[nameof(UsageDetails)] is UsageDetails spent)
            {
                // A reply that was refused after it came back, such as one cut off, was still paid for (DEC-137).
                usage.Add(spent);
                throw;
            }
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                foreach (var content in update.Contents.OfType<UsageContent>())
                {
                    usage.Add(content.Details);
                }

                yield return update;
            }
        }
    }

    private sealed class CountingEmbeddingGenerator(IEmbeddingGenerator<string, Embedding<float>> inner, UsageCounter usage)
        : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
    {
        // Only the generator's description goes through, as for the chat client.
        public override object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata) ? base.GetService(serviceType, serviceKey) : null;

        public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            var embeddings = await base.GenerateAsync(values, options, cancellationToken).ConfigureAwait(false);
            usage.Add(embeddings.Usage);
            return embeddings;
        }
    }
}

/// <summary>Adds up the usage a step's model calls report; safe for calls made in parallel.</summary>
internal sealed class UsageCounter
{
    private readonly Lock _lock = new();
    private long? _input;
    private long? _output;

    /// <summary>Adds one call's usage; a call that reports none adds nothing.</summary>
    public void Add(UsageDetails? details)
    {
        if (details is null)
        {
            return;
        }

        lock (_lock)
        {
            if (details.InputTokenCount is { } input)
            {
                _input = (_input ?? 0) + input;
            }

            if (details.OutputTokenCount is { } output)
            {
                _output = (_output ?? 0) + output;
            }
        }
    }

    /// <summary>The step's usage, or <see langword="null"/> when no call reported any.</summary>
    public ModelUsage? Total
    {
        get
        {
            lock (_lock)
            {
                return _input is null && _output is null ? null : new ModelUsage(_input, _output);
            }
        }
    }
}
