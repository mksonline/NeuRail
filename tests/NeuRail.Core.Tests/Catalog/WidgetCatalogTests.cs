using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Widgets;
using NeuRail.TestKit.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Core.Tests.Catalog;

public sealed class WidgetCatalogTests
{
    // The sample widgets of this assembly plus the shared ones in the TestKit.
    private static readonly string[] SampleTypeIds =
    [
        "test.agent-user", "test.async-disposable", "test.corrected", "test.disposable", "test.everything", "test.failing", "test.findable", "test.hostile", "test.limits", "test.query-holder", "test.reference-fields", "test.refusing", "test.shouting",
        "test.text-source", "test.timing-out", "test.tool-list", "test.tool-user", "test.validating", "test.waiting",
    ];

    [Fact]
    public void Constructor_WidgetTypes_DescribesEachInOrder()
    {
        var catalog = new WidgetCatalog([typeof(TextSourceWidget), typeof(EverythingWidget)]);

        string[] typeIds = ["test.text-source", "test.everything"];
        Assert.Equal(typeIds, catalog.Descriptors.Select(descriptor => descriptor.TypeId));
        Assert.Same(DataTypeRegistry.Default, catalog.DataTypes);
    }

    [Fact]
    public void Constructor_DuplicateTypeId_ThrowsNamingBothClasses()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => new WidgetCatalog([typeof(TextSourceWidget), typeof(DuplicateTextSourceWidget<int>)]));

        Assert.Contains("\"test.text-source\"", exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(TextSourceWidget), exception.Message, StringComparison.Ordinal);
        Assert.Contains("DuplicateTextSourceWidget", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(WidgetBase))]
    public void Constructor_NotAConcreteWidgetClass_Throws(Type type)
    {
        Assert.Throws<ArgumentException>(() => new WidgetCatalog([type]));
    }

    [Fact]
    public void TryGetDescriptor_KnownAndUnknownTypes_ReportWhetherFound()
    {
        var catalog = new WidgetCatalog([typeof(TextSourceWidget)]);

        Assert.True(catalog.TryGetDescriptor("test.text-source", out var descriptor));
        Assert.Equal("Text Source", descriptor.Name);
        Assert.False(catalog.TryGetDescriptor("test.missing", out _));
    }

    [Fact]
    public void Create_KnownType_ReturnsANewWidgetWithDefaults()
    {
        var catalog = new WidgetCatalog([typeof(TextSourceWidget)]);

        var first = Assert.IsType<TextSourceWidget>(catalog.Create("test.text-source"));
        var second = catalog.Create("test.text-source");

        Assert.Equal("World", first.Value);
        Assert.NotSame(first, second);
    }

    [Fact]
    public void Create_UnknownType_Throws()
    {
        var catalog = new WidgetCatalog([typeof(TextSourceWidget)]);

        Assert.Throws<KeyNotFoundException>(() => catalog.Create("test.missing"));
    }

    [Fact]
    public void FromAssemblies_TestAssemblies_FindsOnlyTheUsableSampleWidgets()
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(TextSourceWidget).Assembly, typeof(FailingWidget).Assembly]);

        Assert.Equal(SampleTypeIds, catalog.Descriptors.Select(descriptor => descriptor.TypeId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AddNeuRailWidgets_SameAssemblyTwice_RegistersEachWidgetOnce()
    {
        var services = new ServiceCollection()
            .AddNeuRailWidgets(typeof(TextSourceWidget).Assembly)
            .AddNeuRailWidgets(typeof(FailingWidget).Assembly)
            .AddNeuRailWidgets(typeof(TextSourceWidget).Assembly);
        using var provider = services.BuildServiceProvider();

        var catalog = provider.GetRequiredService<IWidgetCatalog>();

        Assert.Equal(SampleTypeIds.Length, catalog.Descriptors.Count);
        Assert.Same(DataTypeRegistry.Default, provider.GetRequiredService<DataTypeRegistry>());
    }

    [Fact]
    public void Arguments_Null_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new WidgetCatalog(null!));
        Assert.Throws<ArgumentNullException>(() => WidgetCatalog.FromAssemblies(null!));
        Assert.Throws<ArgumentNullException>(() => WidgetServiceCollectionExtensions.AddNeuRailWidgets(null!, typeof(TextSourceWidget).Assembly));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddNeuRailWidgets(null!));
    }

    // Generic, so assembly scans skip it: it reuses TextSourceWidget's type id on purpose.
    [Widget("test.text-source", "Copy of Text Source", "Testing")]
    private sealed class DuplicateTextSourceWidget<TUnused> : WidgetBase
    {
        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
