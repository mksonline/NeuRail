using NeuRail.Core.References;
using NeuRail.Core.Services;

namespace NeuRail.Engine;

/// <summary>
/// The services a run's widgets see: the host's, plus the run's own <see cref="IRunInputs"/> from
/// <see cref="RunOptions.Inputs"/> (DEC-074).
/// </summary>
/// <param name="inner">The host's services.</param>
/// <param name="inputs">The run inputs.</param>
internal sealed class RunServices(IServiceProvider inner, IReadOnlyDictionary<string, string> inputs) : IServiceProvider, IRunInputs
{
    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Values { get; } = Copy(inputs);

    /// <inheritdoc />
    public object? GetService(Type serviceType) => serviceType == typeof(IRunInputs) ? this : inner.GetService(serviceType);

    // Names compare ignoring case, like variables; of two that differ only in case, the last wins.
    private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string> inputs)
    {
        var values = new Dictionary<string, string>(ReferenceNames.Comparer);
        foreach (var (name, value) in inputs)
        {
            values[name] = value;
        }

        return values;
    }
}
