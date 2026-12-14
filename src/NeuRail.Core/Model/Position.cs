namespace NeuRail.Core.Model;

/// <summary>A point on the canvas, in canvas units.</summary>
/// <param name="X">The horizontal coordinate.</param>
/// <param name="Y">The vertical coordinate.</param>
public readonly record struct Position(double X, double Y);
