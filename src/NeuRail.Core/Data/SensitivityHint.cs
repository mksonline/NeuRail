namespace NeuRail.Core.Data;

/// <summary>A column that looks sensitive, and why (DEC-108); see <see cref="SensitivityHints.Suggest"/>.</summary>
/// <param name="Column">The column's name.</param>
/// <param name="Reason">What suggested it.</param>
public sealed record SensitivityHint(string Column, SensitivityHintReason Reason);

/// <summary>Why a column looks sensitive.</summary>
public enum SensitivityHintReason
{
    /// <summary>Its name, such as <c>email</c> or <c>cust_ssn</c>.</summary>
    Name,

    /// <summary>Its values: most look like emails, phone or card numbers, or government ids.</summary>
    Values,
}
