using System.Text.Json;
using System.Text.Json.Serialization;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Source-generated JSON metadata for NeuRail's documents, so serialization needs no runtime reflection and stays
/// safe to trim in the WebAssembly client.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    MaxDepth = ProjectReadOptions.MaxDepth)]
[JsonSerializable(typeof(ProjectDocument))]
[JsonSerializable(typeof(WorkflowDocument))]
[JsonSerializable(typeof(AgentDefinition))]
[JsonSerializable(typeof(IReadOnlyList<AgentDefinition>))]
[JsonSerializable(typeof(WidgetDescriptor))]
[JsonSerializable(typeof(IReadOnlyList<WidgetDescriptor>))]
public sealed partial class NeuRailJsonContext : JsonSerializerContext;
