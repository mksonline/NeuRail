namespace NeuRail.TestKit;

/// <summary>
/// Sample workflow files shared by tests. They are embedded in this assembly from the <c>Fixtures</c> folder, so
/// tests read them the same way on every operating system.
/// </summary>
public static class Fixtures
{
    /// <summary>The Hello World workflow from the demo script, in canonical export form.</summary>
    public const string HelloWorld = "hello-world";

    /// <summary>The document summary workflow from demo step 11, in canonical export form.</summary>
    public const string DocumentSummary = "document-summary";

    /// <summary>The Markdown file that <see cref="DocumentSummary"/> loads; also the file to upload in demo step 11.</summary>
    public const string SampleDocument = "sample.md";

    /// <summary>Demo step 11 (M11.1): Start, If / Else, For Each with its frame, and two Ends; it needs no model.</summary>
    public const string FlowShapes = "flow-shapes";

    /// <summary>The ontology fixtures (M11.2b), by file name: every one must round-trip YAML → JSON → YAML exactly.</summary>
    public static IReadOnlyList<string> Ontologies { get; } =
        ["sales.ontology.yaml", "invoices.ontology.yaml", "kitchen-sink.ontology.yaml", "minimal.ontology.json", "hr.ontology.yaml"];

    /// <summary>
    /// The Iteration 3 file widgets at version 1, which saved to stores (M13.4): reading it with the widget migrations
    /// upgrades them to version 2 with Save to Store widgets (DEC-099).
    /// </summary>
    public const string StoreOutputsV1 = "Migrations.store-outputs-v1";

    /// <summary>The three sample projects as they were before Iteration 9, with the widgets that merged or went since.</summary>
    public static IReadOnlyList<string> BeforeIteration9 { get; } = ["Migrations.hello-world-v1", "Migrations.document-summary-v1", "Migrations.flow-shapes-v1"];

    /// <summary>
    /// The two samples as they were before Iteration 10, when LLM Chat held its own connection and model: reading them
    /// with the widget migrations gives them an agent of the project (DEC-172).
    /// </summary>
    public static IReadOnlyList<string> BeforeIteration10 { get; } = ["Migrations.hello-world-v2", "Migrations.document-summary-v2"];

    /// <summary>
    /// The two samples as they were before the Hub (M37), when LLM Chat named an agent of the project: reading them with
    /// the widget migrations gives a Hub with an Agent card linked to it (DEC-173).
    /// </summary>
    public static IReadOnlyList<string> BeforeTheHub { get; } = ["Migrations.hello-world-v3", "Migrations.document-summary-v3"];

    /// <summary>
    /// One of each widget that held its own model settings or named an assistant before Iteration 10 (M36): LLM Chat
    /// three ways, Chat, Extract, an Agent in a Lead Agent's frame, Repeat Until's judge, Presentation and Audio.
    /// </summary>
    public const string AgentsV1 = "Migrations.agents-v1";

    private const string Extension = ".flowchemy.json";

    /// <summary>Reads a fixture such as <see cref="HelloWorld"/>.</summary>
    /// <param name="name">The fixture name, without the <c>.flowchemy.json</c> extension.</param>
    /// <returns>The fixture's text.</returns>
    public static string Read(string name) => ReadResource($".Fixtures.{name}{Extension}");

    /// <summary>Reads the broken fixture that produces an issue code, for example <c>FCH2002</c>.</summary>
    /// <param name="code">The issue code the fixture demonstrates.</param>
    /// <returns>The fixture's text.</returns>
    public static string ReadBroken(string code) => ReadResource($".Fixtures.Broken.{code}{Extension}");

    /// <summary>Reads another fixture file, such as <see cref="SampleDocument"/>.</summary>
    /// <param name="fileName">The file name in the <c>Fixtures</c> folder.</param>
    /// <returns>The file's text.</returns>
    public static string ReadFile(string fileName) => ReadResource($".Fixtures.{fileName}");

    /// <summary>Reads an ontology fixture.</summary>
    /// <param name="fileName">Its file name, one of <see cref="Ontologies"/>.</param>
    /// <returns>Its text.</returns>
    public static string ReadOntology(string fileName) => ReadResource($".Fixtures.Ontology.{fileName}");

    private static string ReadResource(string suffix)
    {
        var assembly = typeof(Fixtures).Assembly;
        var resourceName = assembly.GetManifestResourceNames().SingleOrDefault(name => name.EndsWith(suffix, StringComparison.Ordinal))
            ?? throw new ArgumentException($"No embedded fixture ends with \"{suffix}\".", nameof(suffix));
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
