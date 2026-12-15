using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Searches document stores' search indexes, so widgets such as Chat find passages without reading files or calling
/// models themselves. The search is scoped to the run's workspace.
/// </summary>
public interface IKnowledgeSearch
{
    /// <summary>Finds the passages closest to a question.</summary>
    /// <param name="sources">What to search; each store's own embedding model embeds the question.</param>
    /// <param name="question">The question.</param>
    /// <param name="count">The most passages to return, over all sources.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The passages, closest first.</returns>
    /// <exception cref="WidgetException">A store doesn't exist, has no search index yet, or its model can't be reached.</exception>
    Task<IReadOnlyList<KnowledgePassage>> SearchAsync(
        IReadOnlyList<Knowledge> sources, string question, int count, CancellationToken cancellationToken);
}

/// <summary>A passage found by <see cref="IKnowledgeSearch"/>.</summary>
/// <param name="Store">The store's name.</param>
/// <param name="Path">The file inside the store.</param>
/// <param name="Location">Where in the file, such as <c>Page 3</c>; <see langword="null"/> when unknown.</param>
/// <param name="Text">The passage.</param>
/// <param name="Score">How close it is to the question, from -1 to 1 (cosine similarity).</param>
public sealed record KnowledgePassage(string Store, string Path, string? Location, string Text, double Score);
