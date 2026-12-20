using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>Records the plan and the template; places every element at the same box; writes a few bytes.</summary>
internal sealed class FakeDeckWriter : IDeckWriter
{
    public DeckPlan? Plan { get; private set; }

    public string? Template { get; private set; }

    public bool Closest { get; set; }

    public async Task<DeckWriteResult> WriteAsync(DeckPlan plan, Stream? template, Stream output, CancellationToken cancellationToken)
    {
        Plan = plan;
        if (template is not null)
        {
            using var reader = new StreamReader(template);
            Template = await reader.ReadToEndAsync(cancellationToken);
        }

        output.Write([1, 2, 3, 4]);
        var slides = plan.Slides.Select(slide => new DeckSlideResult(
            slide.Number,
            Closest ? "Other" : slide.Layout,
            slide.Elements.Select(element => element.Id).Append("title").ToDictionary(id => id, _ => new DeckBounds(0.1, 0.2, 0.5, 0.6)))
        { Closest = Closest }).ToList();
        return new DeckWriteResult(new DeckTheme("#1F6FEB", "Segoe UI"), slides);
    }
}
