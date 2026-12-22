using System.Text;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>ontology</c> → <c>text</c> converter (C6): a line per thing (its words, details and where it lives,
/// drafts marked), then the confirmed links only, since only confirmed links may join sources (spec §5.2). M11.2d's
/// context pack picks the parts a question touches within a token budget; this writes the whole document compactly.
/// Use it through <see cref="BuiltInDataTypes.OntologyToText"/>.
/// </summary>
internal sealed class OntologyToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Ontology.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var document = (OntologyDocument)value;
        var text = new StringBuilder("Ontology");
        if (document.Name is { Length: > 0 } name)
        {
            text.Append(" · ").Append(name);
        }

        if (document.Description is { Length: > 0 } description)
        {
            text.Append('\n').Append(description);
        }

        text.Append("\n\nThings:");
        foreach (var (thingName, thing) in document.Classes)
        {
            text.Append("\n- ").Append(thingName);
            if (thing.Aliases.Count > 0)
            {
                text.Append(" (also ").Append(string.Join(", ", thing.Aliases)).Append(')');
            }

            if (!thing.IsConfirmed)
            {
                text.Append(" [draft]");
            }

            if (thing.Description is { Length: > 0 } meaning)
            {
                text.Append(": ").Append(meaning);
            }

            var details = document.SlotNamesOf(thingName)
                .Select(slot => (Name: slot, Slot: document.SlotOf(thingName, slot)))
                .Where(each => each.Slot is null || !document.IsLink(each.Slot))
                .Select(each => each.Slot?.Identifier == true ? each.Name + " (identifier)" : each.Name)
                .ToList();
            if (details.Count > 0)
            {
                text.Append(" Details: ").Append(string.Join(", ", details)).Append('.');
            }

            if (document.HomeOf(thingName) is { Column: { } column } home)
            {
                text.Append(" One per distinct value of ").Append(home.Table).Append('.').Append(column).Append(", in ").Append(home.Source).Append('.');
            }
            else if (thing.Annotation(OntologyAnnotations.Source) is { } source)
            {
                text.Append(" In ").Append(source);
                if (thing.Annotation(OntologyAnnotations.Table) is { } table)
                {
                    text.Append(", ").Append(table);
                }

                text.Append('.');
            }
        }

        var links = document.Classes
            .SelectMany(pair => document.SlotNamesOf(pair.Key).Select(slot => (Thing: pair.Key, Name: slot, Slot: document.SlotOf(pair.Key, slot))))
            .Where(each => each.Slot is not null && document.IsLink(each.Slot) && document.IsConfirmed(each.Thing, each.Name))
            .ToList();
        if (links.Count > 0)
        {
            text.Append("\n\nLinks:");
            foreach (var (thing, slotName, slot) in links)
            {
                text.Append("\n- Each ").Append(thing).Append(' ').Append(slotName).Append(" → ")
                    .Append(slot!.Multivalued == true ? "many " : "one ").Append(slot.Range);
                if (slot.Required == true)
                {
                    text.Append(" (required)");
                }
            }
        }

        return text.ToString();
    }
}
