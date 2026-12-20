using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>
/// Widget classes that break the rules are refused with a message that names the class and the rule. The broken
/// classes below are abstract or generic, so assembly scans (which skip both) never pick them up.
/// </summary>
public sealed class WidgetMetadataTests
{
    private const string LongTypeId =
        "test.a123456789b123456789c123456789d123456789e123456789f123456789g123456789h123456789i123456789j123456789";

    [Theory]
    [InlineData(typeof(NotAWidget), "doesn't derive from WidgetBase")]
    [InlineData(typeof(NoAttributeWidget), "has no [Widget] attribute")]
    [InlineData(typeof(BadTypeIdWidget), "has the type id \"Bad Id\"")]
    [InlineData(typeof(NullTypeIdWidget), "has the type id \"\"")]
    [InlineData(typeof(LongTypeIdWidget), "has the type id \"test.a123456789b")]
    [InlineData(typeof(WriteOnlyPropertyWidget), "needs a public getter and setter")]
    [InlineData(typeof(ZeroVersionWidget), "has a version below 1")]
    [InlineData(typeof(NoParameterlessConstructorWidget), "needs a public parameterless constructor")]
    [InlineData(typeof(UndeclaredPortWidget), "port Text has no [Input] or [Output] attribute")]
    [InlineData(typeof(DoubleDeclarationWidget), "has more than one of [Input], [Output] and [Property]")]
    [InlineData(typeof(InputDeclaredAsOutputWidget), "must be declared as Input<T>")]
    [InlineData(typeof(OutputDeclaredAsTextWidget), "must be declared as Output<T>")]
    [InlineData(typeof(UnsupportedPropertyWidget), "has the unsupported type DateTime")]
    [InlineData(typeof(ReadOnlyPropertyWidget), "needs a public getter and setter")]
    [InlineData(typeof(DuplicatePortWidget), "has two ports with the id \"url\"")]
    [InlineData(typeof(DuplicatePropertyWidget), "has two properties with the id \"id\"")]
    [InlineData(typeof(NumberExpressionWidget), "uses the expression editor, which needs a string property")]
    [InlineData(typeof(ToggleStoreWidget), "uses the store editor, which needs a string property")]
    [InlineData(typeof(NumberSentToServerWidget), "is marked SendsToServer, which needs a string property")]
    [InlineData(typeof(NumberRoleWidget), "uses the role editor, which needs a string property")]
    [InlineData(typeof(TextRoleDialsWidget), "uses the role-dials editor, which needs a key/value property")]
    [InlineData(typeof(TextVersionsWidget), "uses the versions editor, which needs a key/value property")]
    [InlineData(typeof(TextOverridesWidget), "needs both the overrides editor and the type IReadOnlyList<Override>")]
    [InlineData(typeof(OverridesAsToolWidget), "needs both the overrides editor and the type IReadOnlyList<Override>")]
    [InlineData(typeof(HostWithoutSendingWidget), "names a TargetHostProperty, which needs SendsToServer")]
    [InlineData(typeof(HostOfMissingPropertyWidget), "names the TargetHostProperty Address, which isn't another string property")]
    [InlineData(typeof(HostOfItselfWidget), "names the TargetHostProperty Token, which isn't another string property")]
    public void Describe_InvalidWidgetClass_ThrowsWithTheRule(Type widgetType, string rule)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => WidgetDescriptor.Create(widgetType));

        Assert.Contains(rule, exception.Message, StringComparison.Ordinal);
        Assert.Contains(widgetType.Name, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_AssistantAndTargetHost_InfersTheEditorAndNamesTheHostById()
    {
        var descriptor = WidgetDescriptor.Create(typeof(AssistantAndHostWidget<int>));

        var assistant = descriptor.Properties.Single(property => property.Id == "assistant");
        var token = descriptor.Properties.Single(property => property.Id == "token");
        Assert.Equal(Editors.Assistant, assistant.Editor);
        Assert.Equal(("apiUrl", true), (token.TargetHostProperty, token.SendsToServer));
        Assert.Null(assistant.TargetHostProperty);
    }

    [Fact]
    public void Constructor_PortLeftNull_ThrowsWithTheRule()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new NullPortWidget<int>());

        Assert.Contains("port Text is null", exception.Message, StringComparison.Ordinal);
    }

    [Widget("test.not-a-widget", "Not a widget", "Testing")]
    private sealed class NotAWidget;

    private abstract class NoAttributeWidget : WidgetBase;

    [Widget("Bad Id", "Bad id", "Testing")]
    private abstract class BadTypeIdWidget : WidgetBase;

    [Widget(null!, "Null id", "Testing")]
    private abstract class NullTypeIdWidget : WidgetBase;

    [Widget(LongTypeId, "Long id", "Testing")]
    private abstract class LongTypeIdWidget : WidgetBase;

    [Widget("test.write-only-property", "Write-only property", "Testing")]
    private abstract class WriteOnlyPropertyWidget : WidgetBase
    {
        [Property("Secret")]
        public string Secret
        {
            set => _ = value;
        }
    }

    [Widget("test.zero-version", "Zero version", "Testing", Version = 0)]
    private abstract class ZeroVersionWidget : WidgetBase;

    [Widget("test.no-default-constructor", "No default constructor", "Testing")]
    private abstract class NoParameterlessConstructorWidget : WidgetBase
    {
        protected NoParameterlessConstructorWidget(string name) => Name = name;

        public string Name { get; }
    }

    [Widget("test.undeclared-port", "Undeclared port", "Testing")]
    private abstract class UndeclaredPortWidget : WidgetBase
    {
        public Output<string> Text { get; } = new();
    }

    [Widget("test.double-declaration", "Double declaration", "Testing")]
    private abstract class DoubleDeclarationWidget : WidgetBase
    {
        [Input("Text")]
        [Property("Text")]
        public Input<string> Text { get; } = new();
    }

    [Widget("test.input-as-output", "Input as output", "Testing")]
    private abstract class InputDeclaredAsOutputWidget : WidgetBase
    {
        [Input("Text")]
        public Output<string> Text { get; } = new();
    }

    [Widget("test.output-as-text", "Output as text", "Testing")]
    private abstract class OutputDeclaredAsTextWidget : WidgetBase
    {
        [Output("Text")]
        public string Text { get; set; } = string.Empty;
    }

    [Widget("test.unsupported-property", "Unsupported property", "Testing")]
    private abstract class UnsupportedPropertyWidget : WidgetBase
    {
        [Property("When")]
        public DateTime When { get; set; }
    }

    [Widget("test.number-expression", "Number expression", "Testing")]
    private abstract class NumberExpressionWidget : WidgetBase
    {
        [Property("Total", Editor = Editors.Expression)]
        public int Total { get; set; }
    }

    [Widget("test.toggle-store", "Toggle store", "Testing")]
    private abstract class ToggleStoreWidget : WidgetBase
    {
        [Property("Store", Editor = Editors.Store)]
        public bool Store { get; set; }
    }

    [Widget("test.number-sent", "Number sent", "Testing")]
    private abstract class NumberSentToServerWidget : WidgetBase
    {
        [Property("Port", SendsToServer = true)]
        public int Port { get; set; }
    }

    [Widget("test.number-role", "Number role", "Testing")]
    private abstract class NumberRoleWidget : WidgetBase
    {
        [Property("Role", Editor = Editors.Role)]
        public int Role { get; set; }
    }

    [Widget("test.text-role-dials", "Text role dials", "Testing")]
    private abstract class TextRoleDialsWidget : WidgetBase
    {
        [Property("Dials", Editor = Editors.RoleDials)]
        public string Dials { get; set; } = string.Empty;
    }

    [Widget("test.text-versions", "Text versions", "Testing")]
    private abstract class TextVersionsWidget : WidgetBase
    {
        [Property("Versions", Editor = Editors.Versions)]
        public string Versions { get; set; } = string.Empty;
    }

    [Widget("test.text-overrides", "Text overrides", "Testing")]
    private abstract class TextOverridesWidget : WidgetBase
    {
        [Property("Corrections", Editor = Editors.Overrides)]
        public string Corrections { get; set; } = string.Empty;
    }

    [Widget("test.overrides-as-tool", "Overrides as tool", "Testing")]
    private abstract class OverridesAsToolWidget : WidgetBase
    {
        [Property("Corrections", Editor = Editors.Tool)]
        public IReadOnlyList<NeuRail.Core.Artifacts.Override> Corrections { get; set; } = [];
    }

    [Widget("test.host-without-sending", "Host without sending", "Testing")]
    private abstract class HostWithoutSendingWidget : WidgetBase
    {
        [Property("Url")]
        public string Url { get; set; } = string.Empty;

        [Property("Token", TargetHostProperty = nameof(Url))]
        public string Token { get; set; } = string.Empty;
    }

    [Widget("test.host-of-missing", "Host of missing", "Testing")]
    private abstract class HostOfMissingPropertyWidget : WidgetBase
    {
        [Property("Token", SendsToServer = true, TargetHostProperty = "Address")]
        public string Token { get; set; } = string.Empty;
    }

    [Widget("test.host-of-itself", "Host of itself", "Testing")]
    private abstract class HostOfItselfWidget : WidgetBase
    {
        [Property("Token", SendsToServer = true, TargetHostProperty = nameof(Token))]
        public string Token { get; set; } = string.Empty;
    }

    [Widget("test.assistant-and-host", "Assistant and host", "Testing")]
    private sealed class AssistantAndHostWidget<T> : WidgetBase
    {
        [Property("Assistant")]
        public AssistantRef Assistant { get; set; }

        [Property("API URL")]
        public string ApiUrl { get; set; } = string.Empty;

        [Property("Token", SendsToServer = true, TargetHostProperty = nameof(ApiUrl))]
        public string Token { get; set; } = string.Empty;

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Widget("test.read-only-property", "Read-only property", "Testing")]
    private abstract class ReadOnlyPropertyWidget : WidgetBase
    {
        [Property("Fixed")]
        public string Fixed { get; } = "fixed";
    }

    [Widget("test.duplicate-port", "Duplicate port", "Testing")]
    private abstract class DuplicatePortWidget : WidgetBase
    {
        [Input("Address")]
        public Input<string> URL { get; } = new();

        [Output("Address")]
        public Output<string> Url { get; } = new();
    }

    [Widget("test.duplicate-property", "Duplicate property", "Testing")]
    private abstract class DuplicatePropertyWidget : WidgetBase
    {
        [Property("Identifier")]
        public string ID { get; set; } = string.Empty;

        [Property("Identifier")]
        public string Id { get; set; } = string.Empty;
    }

    [Widget("test.null-port", "Null port", "Testing")]
    private sealed class NullPortWidget<TUnused> : WidgetBase
    {
        [Output("Text")]
        public Output<string>? Text { get; }

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
