using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Catalog;

/// <summary>
/// The widget types found in a set of classes or assemblies. Every class is checked and described when the catalog
/// is built, so a broken widget or a duplicate type id fails at startup rather than during a run.
/// </summary>
public sealed class WidgetCatalog : IWidgetCatalog
{
    private readonly Dictionary<string, Type> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WidgetDescriptor> _descriptors = new(StringComparer.Ordinal);

    /// <summary>Builds a catalog from widget classes.</summary>
    /// <param name="widgetTypes">Concrete classes deriving from <see cref="WidgetBase"/>.</param>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">A type isn't a concrete widget class.</exception>
    /// <exception cref="InvalidOperationException">A class breaks a widget rule, or two classes share a type id.</exception>
    public WidgetCatalog(IEnumerable<Type> widgetTypes, DataTypeRegistry? dataTypes = null)
    {
        ArgumentNullException.ThrowIfNull(widgetTypes);
        DataTypes = dataTypes ?? DataTypeRegistry.Default;
        var descriptors = new List<WidgetDescriptor>();
        foreach (var type in widgetTypes)
        {
            if (!IsWidgetClass(type))
            {
                throw new ArgumentException($"{type.FullName} isn't a concrete class deriving from {nameof(WidgetBase)}.", nameof(widgetTypes));
            }

            var descriptor = WidgetDescriptor.Create(type, DataTypes);
            if (_types.TryGetValue(descriptor.TypeId, out var existing))
            {
                throw new InvalidOperationException(
                    $"The widget type id \"{descriptor.TypeId}\" is declared by both {existing.FullName} and {type.FullName}.");
            }

            _types.Add(descriptor.TypeId, type);
            _descriptors.Add(descriptor.TypeId, descriptor);
            descriptors.Add(descriptor);
        }

        Descriptors = descriptors;
    }

    /// <inheritdoc />
    public IReadOnlyList<WidgetDescriptor> Descriptors { get; }

    /// <inheritdoc />
    public DataTypeRegistry DataTypes { get; }

    /// <summary>Builds a catalog from every concrete <see cref="WidgetAttribute"/> class in some assemblies.</summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <returns>The catalog, with widget types ordered by class name.</returns>
    /// <exception cref="InvalidOperationException">A class breaks a widget rule, or two classes share a type id.</exception>
    public static WidgetCatalog FromAssemblies(IEnumerable<Assembly> assemblies, DataTypeRegistry? dataTypes = null)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var widgetTypes = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => IsWidgetClass(type) && type.IsDefined(typeof(WidgetAttribute), inherit: false))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);
        return new WidgetCatalog(widgetTypes, dataTypes);
    }

    /// <inheritdoc />
    public bool TryGetDescriptor(string typeId, [NotNullWhen(true)] out WidgetDescriptor? descriptor) =>
        _descriptors.TryGetValue(typeId, out descriptor);

    /// <inheritdoc />
    public WidgetBase Create(string typeId) => _types.TryGetValue(typeId, out var type)
        ? WidgetMetadata.For(type).CreateInstance()
        : throw new KeyNotFoundException($"No widget has the type id \"{typeId}\".");

    private static bool IsWidgetClass(Type type) =>
        type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters && type.IsSubclassOf(typeof(WidgetBase));
}
