namespace NeuRail.Core.Model;

/// <summary>A width and height on the canvas, in canvas units.</summary>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct CanvasSize(double Width, double Height);
