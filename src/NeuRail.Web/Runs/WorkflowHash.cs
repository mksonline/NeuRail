using System.Security.Cryptography;
using System.Text;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;

namespace NeuRail.Web.Runs;

/// <summary>
/// The hash that names one version of a workflow (R4.9, Q8): the SHA-256 of its canonical JSON, in lowercase hex. A
/// saved workflow and a run of the same document have the same hash, so a run can be matched to what was saved.
/// </summary>
internal static class WorkflowHash
{
    /// <summary>The hash of a workflow.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <returns>64 hex characters.</returns>
    public static string Of(WorkflowDocument workflow) => Of(WorkflowSerializer.Write(workflow));

    /// <summary>The hash of a workflow's canonical JSON.</summary>
    /// <param name="canonicalJson">The text <see cref="WorkflowSerializer.Write"/> gives.</param>
    /// <returns>64 hex characters.</returns>
    public static string Of(string canonicalJson) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson)));
}
