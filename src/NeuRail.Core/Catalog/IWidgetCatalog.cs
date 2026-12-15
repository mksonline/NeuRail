using System.Diagnostics.CodeAnalysis;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Catalog;

/// <summary>The widget types an installation offers, by type id.</summary>
public interface IWidgetCatalog
{
    /// <summary>The descriptors of every widget type, for the widget panel.</summary>
    IReadOnlyList<WidgetDescriptor> Descriptors { get; }

    /// <summary>The data types and converters the descriptors use.</summary>
    DataTypeRegistry DataTypes { get; }

    /// <summary>Finds a widget type's descriptor.</summary>
    /// <param name="typeId">The type id, for example <c>flowchemy.llm-chat</c>.</param>
    /// <param name="descriptor">The descriptor, when found.</param>
    /// <returns><see langword="true"/> when the catalog has the type.</returns>
    bool TryGetDescriptor(string typeId, [NotNullWhen(true)] out WidgetDescriptor? descriptor);

    /// <summary>Creates a widget with its default property values.</summary>
    /// <param name="typeId">The type id.</param>
    /// <returns>The new widget.</returns>
    /// <exception cref="KeyNotFoundException">The catalog has no widget type with that id.</exception>
    WidgetBase Create(string typeId);
}
