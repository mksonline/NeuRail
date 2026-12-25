using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Api;

/// <summary>What Check found (R1.24, R1.58): the issues a run would raise, a cost estimate and the widgets to upgrade.</summary>
/// <param name="Issues">The issues, each with its widget when it has one.</param>
/// <param name="Estimate">The cost estimate.</param>
/// <param name="Upgrades">The widgets with a newer version.</param>
public sealed record CheckResultDto(IReadOnlyList<ValidationIssue> Issues, CostEstimateDto Estimate, IReadOnlyList<WidgetUpgradeDto> Upgrades);
