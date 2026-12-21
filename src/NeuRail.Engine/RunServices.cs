using System.Collections.Concurrent;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// The services of one run. The engine reads the host's services through <see cref="Host"/>. A widget gets only the
/// types the host registered as widget services (<see cref="WidgetServiceType"/>, DEC-106) through <see cref="Widget"/>,
/// plus the run's own <see cref="IRunInputs"/> from <see cref="RunOptions.Inputs"/> (DEC-074). Every other request from
/// a widget gets <see langword="null"/>, the service provider itself included, and is logged once per type and run.
/// </summary>
/// <param name="inner">The host's services.</param>
/// <param name="allowed">The service types widgets may resolve.</param>
/// <param name="inputs">The run inputs.</param>
/// <param name="runId">The run's id, for the log.</param>
/// <param name="logger">The engine's logger.</param>
internal sealed class RunServices(
    IServiceProvider inner,
    IReadOnlySet<Type> allowed,
    IReadOnlyDictionary<string, string> inputs,
    string runId,
    ILogger logger)
{
    private readonly ConcurrentDictionary<Type, bool> _refused = new();

    // An object of its own, so a widget that holds the run inputs holds nothing else of the run.
    private readonly RunInputs _inputs = new(Copy(inputs));

    /// <summary>The run inputs, by name.</summary>
    public IReadOnlyDictionary<string, string> Values => _inputs.Values;

    /// <summary>A host service for the engine's own use; never handed to a widget.</summary>
    /// <param name="serviceType">The service type.</param>
    /// <returns>The service, or <see langword="null"/> when the host has none.</returns>
    public object? Host(Type serviceType) => inner.GetService(serviceType);

    /// <summary>A service for a widget: the run inputs, or a host service whose type is a registered widget service.</summary>
    /// <param name="serviceType">The type the widget asked for.</param>
    /// <returns>The service, or <see langword="null"/> when the type isn't a widget service or the host has none.</returns>
    public object? Widget(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IRunInputs))
        {
            return _inputs;
        }

        if (allowed.Contains(serviceType))
        {
            return inner.GetService(serviceType);
        }

        if (_refused.TryAdd(serviceType, true))
        {
            EngineLog.ServiceRefused(logger, runId, serviceType.FullName ?? serviceType.Name);
        }

        return null;
    }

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

    private sealed class RunInputs(IReadOnlyDictionary<string, string> values) : IRunInputs
    {
        public IReadOnlyDictionary<string, string> Values { get; } = values;
    }
}
