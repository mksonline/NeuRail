using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Fails the expected way with a code of its own, as a package's widget may (R4.15).</summary>
[Widget("test.coded", "Coded", "Testing")]
public sealed class CodedWidget : WidgetBase
{
    [Property("Reason")]
    public string Reason { get; set; } = "The ledger is closed.";

    [Property("Code")]
    public string Code { get; set; } = "ACME042";

    [Property("About")]
    public string? About { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.ReportIssue(ValidationIssue.Warning(Code, "The ledger closes soon."));
        throw new WidgetException(Reason, "Open it first.") { Code = Code, Property = About };
    }
}
