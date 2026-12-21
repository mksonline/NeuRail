using System.Text.Json.Serialization;

namespace NeuRail.Core.Data;

/// <summary>
/// How sensitive content is (R1.55, R2.25, DEC-048): one label for document stores, table columns and, later, ontology
/// details. Confidential content goes only to local models and hosts, and is masked wherever it is shown. JSON says
/// <c>public</c>, <c>internal</c> or <c>confidential</c>; the database stores the member name.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Sensitivity>))]
public enum Sensitivity
{
    /// <summary>Content anyone may see.</summary>
    [JsonStringEnumMemberName("public")]
    Public,

    /// <summary>Content for the workspace; the default.</summary>
    [JsonStringEnumMemberName("internal")]
    Internal,

    /// <summary>Content that must stay on this machine or network: it goes only to local models and hosts, and is masked where it is shown.</summary>
    [JsonStringEnumMemberName("confidential")]
    Confidential,
}
