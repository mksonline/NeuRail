using NeuRail.Core.Data;

namespace NeuRail.Core.Tests.Data;

/// <summary>Suggestions for sensitive data from names and values (spec §5.5b).</summary>
public sealed class SensitivityHintsTests
{
    [Theory]
    [InlineData("email")]
    [InlineData("CustomerEmail")]
    [InlineData("cust_ssn")]
    [InlineData("card-no")]
    [InlineData("BirthDate")]
    [InlineData("home address")]
    [InlineData("api_token")]
    [InlineData("creditCard")]
    [InlineData("SIN")]
    public void IsSensitiveName_PersonalOrSecret_True(string name) => Assert.True(SensitivityHints.IsSensitiveName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("amount")]
    [InlineData("scorecard")]
    [InlineData("sinus")]
    [InlineData("pinned")]
    [InlineData("renewal_date")]
    public void IsSensitiveName_Ordinary_False(string? name) => Assert.False(SensitivityHints.IsSensitiveName(name));

    [Theory]
    [InlineData("ana@example.com")]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("123-45-6789")]
    [InlineData("046 454 286")]
    [InlineData("+1 416 555 0100")]
    [InlineData("(416) 555-0100")]
    [InlineData("416-555-0100")]
    public void IsSensitiveValue_LooksPersonal_True(string value) => Assert.True(SensitivityHints.IsSensitiveValue(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ana Silva")]
    [InlineData("4111 1111 1111 1112")]
    [InlineData("2026-03-01")]
    [InlineData("1250.50")]
    [InlineData("12")]
    [InlineData("ana@")]
    [InlineData("Order 416-555-0100 shipped")]
    public void IsSensitiveValue_Ordinary_False(string? value) => Assert.False(SensitivityHints.IsSensitiveValue(value));

    [Fact]
    public void IsSensitiveValue_VeryLong_False() => Assert.False(SensitivityHints.IsSensitiveValue(new string('1', 201)));

    [Theory]
    [InlineData(Sensitivity.Public, Sensitivity.Confidential, Sensitivity.Confidential)]
    [InlineData(Sensitivity.Confidential, Sensitivity.Internal, Sensitivity.Confidential)]
    [InlineData(Sensitivity.Internal, Sensitivity.Public, Sensitivity.Internal)]
    public void Stricter_TakesTheMoreSensitive(Sensitivity first, Sensitivity second, Sensitivity expected) =>
        Assert.Equal(expected, SensitivityHints.Stricter(first, second));

    [Fact]
    public void TableText_ConfidentialColumn_IsMaskedAtTheSource()
    {
        var table = new Table(
            "People",
            [new TableColumn("name", ColumnType.Text), new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }],
            [["Ana", "ana@example.com"], ["Bo", null]]);

        var text = (string)BuiltInDataTypes.TableToText.Convert(table);

        Assert.DoesNotContain("ana@example.com", text, StringComparison.Ordinal);
        Assert.Contains($"| Ana | {SensitivityHints.Mask} |", text, StringComparison.Ordinal);
        Assert.Contains("| Bo |  |", text, StringComparison.Ordinal);
    }
}
