using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Validation;

/// <summary>
/// The rules a widget declares (R7.15, DEC-148) and the fixes they offer (R7.16): from the attributes into the descriptor,
/// over the wire, and through the same check the browser and the server run.
/// </summary>
public sealed class WidgetRulesTests
{
    private static readonly WidgetDescriptor Descriptor = WidgetDescriptor.Create(typeof(RuledWidget<int>));

    [Fact]
    public void Descriptor_CarriesTheRulesAndSurvivesTheWire()
    {
        var read = JsonSerializer.Deserialize<WidgetDescriptor>(JsonSerializer.Serialize(Descriptor, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;

        foreach (var descriptor in new[] { Descriptor, read })
        {
            Assert.Equal(5, Of(descriptor, "title").MaxLength);
            Assert.Equal([".mp3", ".wav"], Of(descriptor, "music").Extensions!);
            Assert.Equal(("mode", "words", "Say it in words."), (Assert.Single(Of(descriptor, "words").RequiredWhen!.Properties), Of(descriptor, "words").RequiredWhen!.Value, Of(descriptor, "words").RequiredWhen!.Message));
            Assert.Equal(["saved"], Of(descriptor, "server").RequiredUnless!.Properties);
            Assert.Null(Of(descriptor, "server").RequiredUnless!.Value);
            var choice = Assert.Single(descriptor.OneOf);
            Assert.Equal(["saved", "server", "port"], [choice.Property, .. choice.Others]);
        }
    }

    [Fact]
    public void Rules_WithoutWords_MakeThemFromTheLabels()
    {
        Assert.Equal("\"Loudness\" is required when \"With sound\" is on.", Of(Descriptor, "loudness").RequiredWhen!.Message);
        Assert.Equal("Set \"Server\", or \"Saved server\".", Of(Descriptor, "server").RequiredUnless!.Message);
        Assert.Equal("Set \"Saved server\", or \"Server\" and \"Port\", not both.", Descriptor.OneOf[0].Message);
    }

    [Theory]
    [InlineData("""{ "saved": "A" }""", "")]
    [InlineData("""{ "server": "a" }""", "")]
    [InlineData("""{ "server": "a", "port": 1 }""", "")]
    [InlineData("{}", "FCH3004 server Set \"Server\", or \"Saved server\".")]
    [InlineData("""{ "saved": " " }""", "FCH3004 server Set \"Server\", or \"Saved server\".")]
    [InlineData("""{ "saved": "A", "title": "12345" }""", "")]
    [InlineData("""{ "saved": "A", "title": "123456" }""", "FCH3003 title Keep the title to 5 characters.")]
    [InlineData("""{ "saved": "A", "music": " a.MP3 " }""", "")]
    [InlineData("""{ "saved": "A", "music": "a.ogg" }""", "FCH3003 music \"a.ogg\" isn't a .mp3, .wav file.")]
    [InlineData("""{ "saved": "A", "music": "folder" }""", "FCH3003 music \"folder\" isn't a .mp3, .wav file.")]
    [InlineData("""{ "saved": "A", "mode": "words" }""", "FCH3004 words Say it in words.")]
    [InlineData("""{ "saved": "A", "mode": "Words" }""", "FCH3004 words Say it in words.")]
    [InlineData("""{ "saved": "A", "mode": "words", "words": "short" }""", "")]
    [InlineData("""{ "saved": "A", "withSound": true }""", "FCH3004 loudness \"Loudness\" is required when \"With sound\" is on.")]
    [InlineData("""{ "saved": "A", "withSound": true, "loudness": 3 }""", "")]
    public void Check_SaysTheSameForTheDescriptorAndForTheWidget(string json, string expected)
    {
        var properties = JsonNode.Parse(json)!.AsObject();
        var widget = new RuledWidget<int>();
        Assert.Empty(WidgetPropertyBinder.Bind(widget, properties));

        Assert.Equal(expected, string.Join('|', Browser(properties).Select(Line)));
        Assert.Equal(expected, string.Join('|', WidgetValidator.Validate(widget).Select(Line)));
    }

    [Fact]
    public void Check_BothWaysUsed_EachSideOffersToClearItself()
    {
        var issues = Browser(JsonNode.Parse("""{ "saved": "A", "port": 80 }""")!.AsObject()).ToList();

        Assert.Equal(["saved", "port"], issues.Select(issue => issue.Path));
        Assert.Equal([new IssueFix("Clear the saved server", "", "saved"), new IssueFix("Clear the port", "", "port")], issues.Select(issue => issue.Fix));
        Assert.All(issues, issue => Assert.True(issue.Fix!.Clears));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(70000, 65535)]
    public void Range_OffersTheNearestAllowedNumber(double port, double nearest)
    {
        var issue = Assert.Single(PropertyRules.Check(Of(Descriptor, "port"), JsonValue.Create(port)));

        Assert.Equal(new IssueFix($"Set the port to {nearest}", "", "port", nearest), issue.Fix);
    }

    [Theory]
    [InlineData("1e999")]
    [InlineData("-1e999")]
    public void Range_ANumberTooLargeToHold_IsReportedNotThrown(string number)
    {
        var widget = new RuledWidget<int>();
        var issues = WidgetPropertyBinder.Bind(widget, JsonNode.Parse($$"""{ "saved": "A", "pace": {{number}} }""")!.AsObject());

        Assert.Contains([.. issues, .. WidgetValidator.Validate(widget)], issue => issue.Path == "pace" && issue.Code == IssueCodes.InvalidPropertyValue);
    }

    [Fact]
    public void Fix_IsPlacedOnTheIssuesWidgetAndHoldsNoText()
    {
        var issue = ValidationIssue.Error("FCH3003", "No.") with { Fix = new IssueFix("Clear it", "", "url") };

        Assert.Equal("w1", issue.On("w1", "url").Fix!.WidgetId);
        Assert.Null(issue.On(null).Fix);
        var json = JsonSerializer.Serialize(issue.On("w1", "url"), JsonSerializerOptions.Web);
        Assert.Equal(issue.On("w1", "url"), JsonSerializer.Deserialize<ValidationIssue>(json, JsonSerializerOptions.Web));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IssueFix>("""{ "label": "x", "widgetId": "w1", "property": "url", "value": "a secret" }""", JsonSerializerOptions.Web));
    }

    [Theory]
    [InlineData(typeof(LongNumberWidget), "has a MaxLength, which needs a string property")]
    [InlineData(typeof(BareExtensionWidget), "has Extensions, which needs a string property and endings")]
    [InlineData(typeof(WhenMissingWidget<int>), "has a [RequiredWhen] that names Gone, which isn't another property")]
    [InlineData(typeof(WhenWrongValueWidget<int>), "has a [RequiredWhen] whose value Mode can't have")]
    [InlineData(typeof(UnlessItselfWidget<int>), "has a [RequiredUnless] that names Text, which isn't another property")]
    [InlineData(typeof(OneOfMissingWidget<int>), "has a [OneOf] that names Gone, which isn't a property")]
    [InlineData(typeof(OneOfAloneWidget<int>), "has a [OneOf] that names no other property")]
    public void Describe_ARuleThatCantHold_ThrowsWithTheRule(Type widgetType, string rule) =>
        Assert.Contains(rule, Assert.Throws<InvalidOperationException>(() => WidgetDescriptor.Create(widgetType)).Message, StringComparison.Ordinal);

    private static PropertyDescriptor Of(WidgetDescriptor descriptor, string id) => descriptor.Properties.Single(property => property.Id == id);

    // As the editor runs them: from the descriptor and the stored values.
    private static IEnumerable<ValidationIssue> Browser(JsonObject properties)
    {
        JsonNode? valueOf(string id) => properties.TryGetPropertyValue(id, out var value) ? value : Of(Descriptor, id).Default;
        return Descriptor.Properties.SelectMany(property => PropertyRules.Check(property, valueOf(property.Id))).Concat(WidgetRules.Check(Descriptor.Properties, Descriptor.OneOf, valueOf));
    }

    private static string Line(ValidationIssue issue) => $"{issue.Code} {issue.Path} {issue.Message}";

    /// <summary>How the test widget is told what to do.</summary>
    public enum Mode
    {
        /// <summary>By itself.</summary>
        Auto,

        /// <summary>In words.</summary>
        Words,
    }

    [Widget("test.ruled", "Ruled", "Testing")]
    [OneOf(nameof(Saved), nameof(Server), nameof(Port))]
    private sealed class RuledWidget<T> : WidgetBase
    {
        [Property("Saved server")]
        public string? Saved { get; set; }

        [Property("Server")]
        [RequiredUnless(nameof(Saved))]
        public string? Server { get; set; }

        [Property("Port", Min = 1, Max = 65535)]
        public int? Port { get; set; }

        [Property("Pace", Min = 0.5, Max = 60)]
        public double? Pace { get; set; }

        [Property("Title", MaxLength = 5)]
        public string? Title { get; set; }

        [Property("Music", Extensions = [".mp3", ".wav"])]
        public string? Music { get; set; }

        [Property("Mode")]
        public Mode Mode { get; set; }

        [Property("Words")]
        [RequiredWhen(nameof(Mode), WidgetRulesTests.Mode.Words, Message = "Say it in words.")]
        public string? Words { get; set; }

        [Property("With sound")]
        public bool WithSound { get; set; }

        [Property("Loudness")]
        [RequiredWhen(nameof(WithSound), true)]
        public int? Loudness { get; set; }

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    // Generic, so the assembly scans of the catalog tests don't pick them up.
    private abstract class IdleWidget : WidgetBase
    {
        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Widget("test.long-number", "Long number", "Testing")]
    private abstract class LongNumberWidget : WidgetBase
    {
        [Property("Count", MaxLength = 3)]
        public int Count { get; set; }
    }

    [Widget("test.bare-extension", "Bare extension", "Testing")]
    private abstract class BareExtensionWidget : WidgetBase
    {
        [Property("File", Extensions = ["mp3"])]
        public string? File { get; set; }
    }

    [Widget("test.when-missing", "When missing", "Testing")]
    private sealed class WhenMissingWidget<T> : IdleWidget
    {
        [Property("Text")]
        [RequiredWhen("Gone", true)]
        public string? Text { get; set; }
    }

    [Widget("test.when-wrong", "When wrong", "Testing")]
    private sealed class WhenWrongValueWidget<T> : IdleWidget
    {
        [Property("Mode")]
        public Mode Mode { get; set; }

        [Property("Text")]
        [RequiredWhen(nameof(Mode), true)]
        public string? Text { get; set; }
    }

    [Widget("test.unless-itself", "Unless itself", "Testing")]
    private sealed class UnlessItselfWidget<T> : IdleWidget
    {
        [Property("Text")]
        [RequiredUnless(nameof(Text))]
        public string? Text { get; set; }
    }

    [Widget("test.one-of-missing", "One of missing", "Testing")]
    [OneOf(nameof(Text), "Gone")]
    private sealed class OneOfMissingWidget<T> : IdleWidget
    {
        [Property("Text")]
        public string? Text { get; set; }
    }

    [Widget("test.one-of-alone", "One of alone", "Testing")]
    [OneOf(nameof(Text))]
    private sealed class OneOfAloneWidget<T> : IdleWidget
    {
        [Property("Text")]
        public string? Text { get; set; }
    }
}
