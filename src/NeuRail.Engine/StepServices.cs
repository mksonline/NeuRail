using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Engine;

/// <summary>
/// The services one step's widget sees (DEC-091): the run's, with chat and embedding providers whose clients add each
/// call's usage to the step's <see cref="UsageCounter"/>. Every model call goes through these providers (widgets can't do
/// their own I/O, NR1001–NR1005), so tokens are counted for every widget without widget code.
/// </summary>
internal sealed class StepServices(IServiceProvider inner, UsageCounter usage) : IServiceProvider
{
    public object? GetService(Type serviceType)
    {
        var service = inner.GetService(serviceType);
        return service switch
        {
            IChatClientProvider chat when serviceType == typeof(IChatClientProvider) => new CountingChatClientProvider(chat, usage),
            IEmbeddingProvider embedding when serviceType == typeof(IEmbeddingProvider) => new CountingEmbeddingProvider(embedding, usage),
            _ => service,
        };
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
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            usage.Add(response.Usage);
            return response;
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
