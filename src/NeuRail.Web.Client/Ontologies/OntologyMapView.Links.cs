using Microsoft.AspNetCore.Components.Web;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <content>Drawing a link: the drag from a card's handle, the sentence builder, checking its match on data and saving it.</content>
public sealed partial class OntologyMapView
{
    // Drawing a link: the line follows the pointer from the handle; release over another card opens the sentence builder.
    private void StartDrag(MapCard card, PointerEventArgs args)
    {
        var x = card.X + MapCard.Width - 20;
        var y = card.Y + MapCard.Height - 20;
        _drag = new DragState(card.Thing, x, y, args.ClientX, args.ClientY, x, y);
    }

    private void Drag(PointerEventArgs args)
    {
        if (_drag is { } drag)
        {
            _drag = drag with { X = drag.StartX + (args.ClientX - drag.ClientX), Y = drag.StartY + (args.ClientY - drag.ClientY) };
        }
    }

    private void CancelDrag() => _drag = null;

    private Task DropAsync(PointerEventArgs args)
    {
        if (_drag is not { } drag)
        {
            return Task.CompletedTask;
        }

        _drag = null;
        var moved = Math.Abs(drag.X - drag.StartX) + Math.Abs(drag.Y - drag.StartY) > 12;
        var target = Cards.FirstOrDefault(card => card.Thing != drag.Thing && card.Contains(drag.X, drag.Y));
        if (moved && target is not null)
        {
            OpenBuilder(drag.Thing, target.Thing, null);
        }

        return Task.CompletedTask;
    }

    private void OpenBuilder(string item, string? owner, string? existing)
    {
        if (Document is null)
        {
            return;
        }

        owner ??= Document.Classes.Keys.FirstOrDefault(name => name != item);
        var builder = new LinkBuilder { Item = item, Owner = owner, Existing = existing };
        if (existing is not null && Document.SlotOf(item, existing) is { } slot)
        {
            builder.Cardinality = slot.Multivalued == true ? LinkCardinality.Many : LinkCardinality.One;
        }
        else if (owner is not null)
        {
            builder.MatchOn = Guess(item, owner);
        }

        _builder = builder;
    }

    private string? Guess(string item, string owner)
    {
        try
        {
            var (document, link) = OntologyMapEdits.AddLink(Document!, item, owner, LinkCardinality.One, null);
            return document.SlotOf(item, link)?.Annotation(OntologyAnnotations.Column) is { } column
                ? MatchChoices(item).FirstOrDefault(detail => string.Equals(Document!.SlotOf(item, detail)?.Annotation(OntologyAnnotations.Column) ?? detail, column, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private IReadOnlyList<string> MatchChoices(string? item) =>
        item is null || Document is null ? [] : [.. Document.SlotNamesOf(item).Where(name => Document.SlotOf(item, name) is { } slot && !Document.IsLink(slot))];

    private void SetBuilderItem(string item)
    {
        _builder!.Item = item;
        _builder.Existing = null;
        _builder.Match = null;
        _builder.MatchOn = _builder.Owner is null ? null : Guess(item, _builder.Owner);
    }

    private void SetBuilderOwner(string owner)
    {
        _builder!.Owner = owner;
        _builder.Existing = null;
        _builder.Match = null;
        _builder.MatchOn = _builder.Item is null ? null : Guess(_builder.Item, owner);
    }

    private void SetBuilderMatch(string? detail)
    {
        _builder!.MatchOn = detail;
        _builder.Match = null;
    }

    private void CloseBuilder() => _builder = null;

    // The document with the builder's link, and the link's name.
    private (OntologyDocument Document, string Link) WithLink(OntologyDocument document, LinkBuilder builder) =>
        builder.Existing is { } existing
            ? (document, existing)
            : OntologyMapEdits.AddLink(document, builder.Item!, builder.Owner!, builder.Cardinality, builder.MatchOn);

    private async Task MeasureAsync()
    {
        if (_builder is not { IsComplete: true } builder || Document is null)
        {
            return;
        }

        builder.Checking = true;
        builder.Note = null;
        try
        {
            var (document, link) = WithLink(Document, builder);
            var report = await Ontologies.CheckOntologySamplesAsync(OntologyId, new OntologySampleDto(OntologySerializer.Write(document, OntologyFormat.Yaml), OntologyFormat.Yaml), CancellationToken.None);
            builder.Match = report.Links.FirstOrDefault(match => match.Thing == builder.Item && match.Link == link) is { Checked: > 0 } found ? found : null;
            builder.Note = builder.Match is null
                ? report.Issues.FirstOrDefault(issue => issue.Path?.StartsWith($"classes.{builder.Item}", StringComparison.Ordinal) == true)?.Message
                    ?? "NeuRail found no values to compare. Pick the detail that holds the match."
                : null;
        }
        catch (Exception exception) when (exception is ApiException or ArgumentException)
        {
            builder.Note = exception is ApiException api ? api.Explanation : exception.Message;
        }
        finally
        {
            builder.Checking = false;
        }
    }

    private async Task SaveLink(bool confirm)
    {
        if (_builder is not { IsComplete: true } builder)
        {
            return;
        }

        var sentence = $"Each {builder.Item} belongs to {(builder.Cardinality == LinkCardinality.Many ? "many" : "one")} {builder.Owner}";
        var match = builder.Match?.Ratio;
        _builder = null;
        await EditAsync(
            document =>
            {
                var (withLink, link) = WithLink(document, builder);
                if (builder.Existing is not null && withLink.Slots.Find(link) is { } slot)
                {
                    withLink = withLink with { Slots = withLink.Slots.SetItem(link, slot with { Multivalued = builder.Cardinality == LinkCardinality.Many }) };
                }

                return confirm ? OntologyMapEdits.ConfirmLink(withLink, link, match) : withLink;
            },
            confirm ? $"Confirm: {sentence}" : sentence);
    }

    private sealed record DragState(string Thing, double StartX, double StartY, double ClientX, double ClientY, double X, double Y);

    private sealed class LinkBuilder
    {
        public string? Item { get; set; }

        public string? Owner { get; set; }

        public LinkCardinality Cardinality { get; set; } = LinkCardinality.One;

        public string? MatchOn { get; set; }

        public string? Existing { get; set; }

        public OntologyLinkMatch? Match { get; set; }

        public bool Checking { get; set; }

        public string? Note { get; set; }

        public bool IsComplete => Item is not null && Owner is not null;
    }
}
