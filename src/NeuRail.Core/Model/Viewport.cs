namespace NeuRail.Core.Model;

/// <summary>The visible part of the canvas when a workflow was saved.</summary>
/// <param name="X">The horizontal pan offset.</param>
/// <param name="Y">The vertical pan offset.</param>
/// <param name="Zoom">The zoom factor, where 1 is 100%.</param>
public sealed record Viewport(double X, double Y, double Zoom);
