using NeuRail.Core.Data;

namespace NeuRail.Core.Tests.Data;

public sealed class DataTypeRegistryTests
{
    [Fact]
    public void Default_HasTheBuiltInTypesAndConverters()
    {
        var registry = DataTypeRegistry.Default;

        Assert.Same(BuiltInDataTypes.Text, registry.Find(typeof(string)));
        Assert.Same(BuiltInDataTypes.Documents, registry.Find(typeof(IReadOnlyList<Document>)));
        Assert.Null(registry.Find(typeof(int)));
        Assert.Same(BuiltInDataTypes.Text, registry.FindById("text"));
        Assert.Null(registry.FindById("image"));
        Assert.Same(BuiltInDataTypes.Chart, registry.Find(typeof(Chart)));
        Assert.Same(BuiltInDataTypes.Table, registry.FindById("table"));
        Assert.Same(BuiltInDataTypes.Knowledge, registry.Find(typeof(Knowledge)));
        Assert.Same(BuiltInDataTypes.Answer, registry.FindById("answer"));
        Assert.Equal([BuiltInDataTypes.DocumentsToText, BuiltInDataTypes.AnswerToText, BuiltInDataTypes.TableToText, BuiltInDataTypes.ChartToText, BuiltInDataTypes.OntologyToText, BuiltInDataTypes.DeckToText, BuiltInDataTypes.FileToText], registry.Converters);
        Assert.Same(BuiltInDataTypes.File, registry.Find(typeof(FileLink)));
        Assert.True(registry.CanLink("file", "text"));
        Assert.Same(BuiltInDataTypes.Deck, registry.Find(typeof(DeckPackage)));
        Assert.Same(BuiltInDataTypes.Ontology, registry.FindById("ontology"));
        Assert.Same(BuiltInDataTypes.AnswerToText, registry.FindConverter("answer", "text"));
    }

    [Fact]
    public void CanLink_SameTypeOrConverter_IsTrue()
    {
        var registry = DataTypeRegistry.Default;

        Assert.True(registry.CanLink("text", "text"));
        Assert.True(registry.CanLink("documents", "text"));
        Assert.False(registry.CanLink("text", "documents"));
    }

    [Fact]
    public void CanLink_DifferentTypesWithoutConverter_IsFalse()
    {
        var registry = new DataTypeRegistry([BuiltInDataTypes.Text, BuiltInDataTypes.Documents], []);

        Assert.False(registry.CanLink("documents", "text"));
    }

    [Fact]
    public void FindConverter_RegisteredPair_ReturnsItsConverter()
    {
        var registry = DataTypeRegistry.Default;

        Assert.Same(BuiltInDataTypes.DocumentsToText, registry.FindConverter("documents", "text"));
        Assert.Null(registry.FindConverter("text", "documents"));
        Assert.Null(registry.FindConverter("text", "text"));
    }

    [Fact]
    public void DocumentsToText_Documents_JoinsTheirContentsWithABlankLine()
    {
        IReadOnlyList<Document> documents = [new("a.md", "# A"), new("b.txt", "B\nb")];

        var text = BuiltInDataTypes.DocumentsToText.Convert(documents);

        Assert.Equal("# A\n\nB\nb", text);
        Assert.Equal(string.Empty, BuiltInDataTypes.DocumentsToText.Convert(Array.Empty<Document>()));
        Assert.Throws<ArgumentNullException>(() => BuiltInDataTypes.DocumentsToText.Convert(null!));
    }

    [Fact]
    public void Constructor_DuplicateId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DataTypeRegistry([BuiltInDataTypes.Text, new DataType("text", typeof(int), "Number")], []));
    }

    [Fact]
    public void Constructor_DuplicateClrType_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DataTypeRegistry([BuiltInDataTypes.Text, new DataType("words", typeof(string), "Words")], []));
    }

    [Fact]
    public void Constructor_ConverterWithUnknownType_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DataTypeRegistry([BuiltInDataTypes.Text], [BuiltInDataTypes.DocumentsToText]));
        Assert.Throws<ArgumentException>(() => new DataTypeRegistry([BuiltInDataTypes.Documents], [BuiltInDataTypes.DocumentsToText]));
    }

    [Fact]
    public void Constructor_TwoConvertersForOnePair_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() => new DataTypeRegistry(
            [BuiltInDataTypes.Text, BuiltInDataTypes.Documents], [BuiltInDataTypes.DocumentsToText, new FirstDocumentToText()]));

        Assert.Equal("converters", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new DataTypeRegistry(null!, []));
        Assert.Throws<ArgumentNullException>(() => new DataTypeRegistry([], null!));
    }

    private sealed class FirstDocumentToText : IDataConverter
    {
        public string FromDataType => "documents";

        public string ToDataType => "text";

        public object Convert(object value) => ((IReadOnlyList<Document>)value)[0].Content;
    }
}
