using System.Text.Json.Nodes;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// <i>Continue with my edits</i> (DEC-091): the whole new properties of the widget a run is paused before. The server
/// checks them as a save does; the run goes on with them, or stays paused if they are refused.
/// </summary>
/// <param name="Properties">The widget's properties, as the workflow JSON holds them.</param>
public sealed record ContinueEditsDto(JsonObject Properties);
