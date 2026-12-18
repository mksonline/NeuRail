using NeuRail.Core.Validation;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>
/// Reads YAML into a <see cref="Node"/> tree through YamlDotNet's parser event stream only (never its reflection
/// serializer, so the browser build stays trim-safe). Anchors, aliases, tags and merge keys are refused (FCH7003): JSON
/// can't hold them. Comments are dropped with one warning (FCH7004).
/// </summary>
internal sealed class YamlTreeReader
{
    private readonly List<ValidationIssue> _issues;
    private List<ParsingEvent> _events = [];
    private int _at;

    private YamlTreeReader(List<ValidationIssue> issues) => _issues = issues;

    /// <summary>Reads a YAML document.</summary>
    /// <param name="text">The YAML.</param>
    /// <param name="issues">Receives the problems found.</param>
    /// <returns>The root, or <see langword="null"/> when the text can't be read.</returns>
    public static Node? Read(string text, List<ValidationIssue> issues)
    {
        var reader = new YamlTreeReader(issues);
        if (!reader.Scan(text))
        {
            return null;
        }

        return reader.Document();
    }

    private bool Scan(string text)
    {
        OntologySpan? comment = null;
        try
        {
            _events = Events(text, skipComments: false, ref comment);
        }
        catch (YamlException)
        {
            // YamlDotNet's parser can stumble over a comment in some places; read again without comments, and report
            // the first error of that read if it fails too.
            try
            {
                OntologySpan? ignored = null;
                _events = Events(text, skipComments: true, ref ignored);
                comment = new OntologySpan(1, 1, 1, 1);
            }
            catch (YamlException exception)
            {
                _issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyUnreadable,
                        $"This isn't valid YAML at line {exception.Start.Line}, column {exception.Start.Column}: {Message(exception)}",
                        "Check the indentation and the punctuation (: , [ ] { }) around that place.")
                    with
                { Line = (int)exception.Start.Line, Column = (int)exception.Start.Column });
                return false;
            }
        }

        if (comment is { } at)
        {
            _issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyCommentNotKept,
                    "Comments aren't kept: saving the ontology drops them.",
                    "Write what the comment says in a description instead.")
                with
            { Line = at.Line, Column = at.Column });
        }

        return true;
    }

    private static string Message(YamlException exception)
    {
        // YamlDotNet's messages start with the position, which the issue already gives.
        var message = exception.InnerException?.Message ?? exception.Message;
        var close = message.IndexOf("): ", StringComparison.Ordinal);
        return message.StartsWith('(') && close > 0 ? message[(close + 3)..] : message;
    }

    private static List<ParsingEvent> Events(string text, bool skipComments, ref OntologySpan? comment)
    {
        var events = new List<ParsingEvent>();
        var parser = new Parser(new Scanner(new StringReader(text), skipComments));
        while (Next(parser, events))
        {
            if (parser.Current is Comment found)
            {
                comment ??= Span(found);
                continue;
            }

            events.Add(parser.Current!);
        }

        return events;
    }

    // YamlDotNet's scanner throws InvalidOperationException on some unfinished text, such as an unclosed [; report it
    // like any other syntax error, after the last part that was read.
    private static bool Next(Parser parser, List<ParsingEvent> events)
    {
        try
        {
            return parser.MoveNext();
        }
        catch (InvalidOperationException exception)
        {
            var at = events.Count > 0 ? events[^1].End : Mark.Empty;
            throw new YamlException(at, at, "The text ends before a list, mapping or quote is closed.", exception);
        }
    }

    private Node? Document()
    {
        // StreamStart, then DocumentStart … DocumentEnd per document, then StreamEnd.
        var documents = _events.Count(each => each is DocumentStart);
        if (documents == 0)
        {
            _issues.Add(ValidationIssue.Error(IssueCodes.OntologyNotAMapping, "The ontology is empty.", "Start with name: and classes:.") with { Line = 1, Column = 1 });
            return null;
        }

        if (documents > 1)
        {
            var second = _events.OfType<DocumentStart>().ElementAt(1);
            _issues.Add(ValidationIssue.Error(IssueCodes.OntologyNotAMapping, "The text holds more than one YAML document (---).", "Keep one ontology per document.")
                with
            { Line = (int)second.Start.Line, Column = (int)second.Start.Column });
            return null;
        }

        _at = _events.FindIndex(each => each is DocumentStart) + 1;
        return NodeAt(0);
    }

    private Node? NodeAt(int depth)
    {
        var current = _events[_at];
        if (depth > OntologyLimits.MaxDepth)
        {
            Refuse(current, IssueCodes.OntologyTooLarge, $"The ontology nests deeper than {OntologyLimits.MaxDepth} levels.", "Flatten the structure.");
            return null;
        }

        if (current is AnchorAlias alias)
        {
            Refuse(alias, IssueCodes.OntologyYamlFeature, $"The alias *{alias.Value} repeats another part of the document, which JSON can't hold.", "Write the part out in full.");
            return null;
        }

        if (current is NodeEvent node && !Plain(node))
        {
            return null;
        }

        _at++;
        switch (current)
        {
            case Scalar scalar:
                return new ScalarNode(scalar.Value, scalar.Style == ScalarStyle.Plain ? ScalarKind.Plain : ScalarKind.Quoted, Span(scalar));
            case SequenceStart start:
                {
                    var items = new List<Node>();
                    while (_events[_at] is not SequenceEnd)
                    {
                        if (NodeAt(depth + 1) is not { } item)
                        {
                            return null;
                        }

                        items.Add(item);
                    }

                    var end = _events[_at++];
                    return new SequenceNode(items, Span(start, end));
                }

            case MappingStart start:
                {
                    var entries = new List<(ScalarNode, Node)>();
                    while (_events[_at] is not MappingEnd)
                    {
                        var keyEvent = _events[_at];
                        if (NodeAt(depth + 1) is not { } key)
                        {
                            return null;
                        }

                        if (key is not ScalarNode name)
                        {
                            Refuse(keyEvent, IssueCodes.OntologyWrongType, "A key must be a plain name, not a list or a mapping.", "Use a name, such as description:.");
                            return null;
                        }

                        if (name.Kind == ScalarKind.Plain && name.Text == "<<")
                        {
                            Refuse(keyEvent, IssueCodes.OntologyYamlFeature, "The merge key << copies another mapping, which JSON can't hold.", "Write the keys out in full.");
                            return null;
                        }

                        if (NodeAt(depth + 1) is not { } value)
                        {
                            return null;
                        }

                        entries.Add((name, value));
                    }

                    var end = _events[_at++];
                    return new MappingNode(entries, Span(start, end));
                }

            default:
                Refuse(current, IssueCodes.OntologyUnreadable, "This part of the YAML can't be read.", "Check the indentation around that place.");
                return null;
        }
    }

    private bool Plain(NodeEvent node)
    {
        if (!node.Anchor.IsEmpty)
        {
            Refuse(node, IssueCodes.OntologyYamlFeature, $"The anchor &{node.Anchor} marks a part to repeat, which JSON can't hold.", "Remove the anchor and write each part out in full.");
            return false;
        }

        if (!node.Tag.IsEmpty)
        {
            Refuse(node, IssueCodes.OntologyYamlFeature, $"The tag {node.Tag} sets a type, which JSON can't hold.", "Remove the tag; NeuRail types each value by its key.");
            return false;
        }

        return true;
    }

    private void Refuse(ParsingEvent at, string code, string message, string recommendation) =>
        _issues.Add(ValidationIssue.Error(code, message, recommendation) with { Line = (int)at.Start.Line, Column = (int)at.Start.Column });

    private static OntologySpan Span(ParsingEvent parsed) => Span(parsed, parsed);

    private static OntologySpan Span(ParsingEvent start, ParsingEvent end) =>
        new((int)start.Start.Line, (int)start.Start.Column, (int)end.End.Line, (int)end.End.Column);
}
