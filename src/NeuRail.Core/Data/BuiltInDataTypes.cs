namespace NeuRail.Core.Data;

/// <summary>The data types and converters every NeuRail installation has.</summary>
public static class BuiltInDataTypes
{
    /// <summary><c>text</c>: a <see cref="string"/>.</summary>
    public static DataType Text { get; } = new("text", typeof(string), "Text");

    /// <summary><c>documents</c>: a list of <see cref="Document"/>s.</summary>
    public static DataType Documents { get; } = new("documents", typeof(IReadOnlyList<Document>), "Documents");

    /// <summary><c>knowledge</c>: a <see cref="Data.Knowledge"/>, what to search in a store's index.</summary>
    public static DataType Knowledge { get; } = new("knowledge", typeof(Knowledge), "Knowledge");

    /// <summary><c>answer</c>: an <see cref="Data.Answer"/>, text with its citations.</summary>
    public static DataType Answer { get; } = new("answer", typeof(Answer), "Answer");

    /// <summary><c>table</c>: a <see cref="Data.Table"/>, rows with a typed schema.</summary>
    public static DataType Table { get; } = new("table", typeof(Table), "Table");

    /// <summary><c>chart</c>: a <see cref="Data.Chart"/>, a chart's spec and its SVG drawing.</summary>
    public static DataType Chart { get; } = new("chart", typeof(Chart), "Chart");

    /// <summary><c>ontology</c>: an <see cref="Ontology.OntologyDocument"/>, what a workspace's data means and how it connects (C6).</summary>
    public static DataType Ontology { get; } = new("ontology", typeof(Ontology.OntologyDocument), "Ontology");

    /// <summary><c>table-source</c>: a <see cref="Data.TableSource"/>, what a Data Table reads, without the rows (C3).</summary>
    public static DataType TableSource { get; } = new("table-source", typeof(TableSource), "Table source");

    /// <summary>
    /// <c>agent</c>: an <see cref="Model.AgentDefinition"/>, a worker of the project as the Agent card gives it (R10.7,
    /// DEC-172). It names an assistant and holds no secret.
    /// </summary>
    public static DataType Agent { get; } = new("agent", typeof(Model.AgentDefinition), "Agent");

    /// <summary>
    /// <c>hub</c>: a <see cref="HubValue"/>, what is linked to a Hub (R10.9, DEC-173). It names the agent, the tables and
    /// the knowledge, and holds no secret and no row of a source.
    /// </summary>
    public static DataType Hub { get; } = new("hub", typeof(HubValue), "Hub");

    /// <summary><c>deck</c>: a <see cref="DeckPackage"/>, a saved .pptx with its package folder and manifest (DEC-086, DEC-096).</summary>
    public static DataType Deck { get; } = new("deck", typeof(DeckPackage), "Deck");

    /// <summary><c>file</c>: a <see cref="FileLink"/>, a file a widget made and kept in the workspace (DEC-099).</summary>
    public static DataType File { get; } = new("file", typeof(FileLink), "File");

    /// <summary>
    /// Converts <c>ontology</c> to <c>text</c>: each thing with its words, details and source, then the confirmed links
    /// only (a compact description for a model or a preview).
    /// </summary>
    public static IDataConverter OntologyToText { get; } = new OntologyToTextConverter();

    /// <summary>Converts <c>chart</c> to <c>text</c>: the kind and title, then the chart's data as a Markdown table.</summary>
    public static IDataConverter ChartToText { get; } = new ChartToTextConverter();

    /// <summary>Converts <c>table</c> to <c>text</c>: the name, row count and schema, then the rows as a Markdown table.</summary>
    public static IDataConverter TableToText { get; } = new TableToTextConverter();

    /// <summary>Converts <c>answer</c> to <c>text</c>: the answer followed by its sources.</summary>
    public static IDataConverter AnswerToText { get; } = new AnswerToTextConverter();

    /// <summary>Converts <c>documents</c> to <c>text</c>: the documents' contents joined by a blank line.</summary>
    public static IDataConverter DocumentsToText { get; } = new DocumentsToTextConverter();

    /// <summary>Converts <c>deck</c> to <c>text</c>: the deck's title and path, then each slide's title and spoken notes.</summary>
    public static IDataConverter DeckToText { get; } = new DeckToTextConverter();

    /// <summary>Converts <c>file</c> to <c>text</c>: the file's name and size.</summary>
    public static IDataConverter FileToText { get; } = new FileToTextConverter();
}
