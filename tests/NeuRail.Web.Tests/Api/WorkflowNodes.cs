using System.Text.Json.Nodes;
using NeuRail.Core.Model;

namespace NeuRail.Web.Tests.Api;

/// <summary>Widgets for the workflows API tests send.</summary>
internal static class WorkflowNodes
{
    /// <summary>A widget at the origin of the canvas.</summary>
    public static WidgetNode Node(string id, string type, JsonObject? properties = null, int version = 1) =>
        new() { Id = id, Type = type, Version = version, Position = new Position(0, 0), Properties = properties };
}
