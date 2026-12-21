using System.Text;
using System.Text.RegularExpressions;
using NeuRail.Core.References;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Turns the fills of a query template into named parameters (C4, owner decision 1, DEC-075): every <c>{{item}}</c>,
/// <c>{{index}}</c> and <c>$var:Name</c> becomes <c>@p1</c>, <c>@p2</c>, … and its value is bound beside the query, so a
/// value can never change what the query does. A text literal that holds a fill becomes one parameter whose value is
/// the literal's text with the fill in it (<c>'%{{item}}%'</c> binds <c>%Acme%</c>); a fill inside a quoted name is
/// refused, as a value must never name a table or column. Fills in comments stay as written.
/// </summary>
public static partial class QueryTemplate
{
    /// <summary>The loop fills a frame gives its widgets (DEC-074).</summary>
    public static readonly IReadOnlyList<string> LoopFills = ["{{item}}", "{{index}}"];

    /// <summary>Whether the text holds a fill: <c>{{item}}</c>, <c>{{index}}</c> or <c>$var:</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it holds one.</returns>
    public static bool HasFills(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return LoopFills.Any(fill => text.Contains(fill, StringComparison.Ordinal)) || ReferenceSyntax.Variable.HasReferences(text);
    }

    /// <summary>Replaces the fills of a query with named parameters.</summary>
    /// <param name="text">The query as written.</param>
    /// <returns>The query with parameters, what each parameter is filled from, or the problem.</returns>
    public static ParameterizedQuery Parameterize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!HasFills(text))
        {
            return new ParameterizedQuery(text, [], null);
        }

        var used = new HashSet<string>(UsedParameter().Matches(text).Select(match => match.Value), StringComparer.OrdinalIgnoreCase);
        var fills = new List<QueryFill>();
        var result = new StringBuilder(text.Length);
        string Name(string template)
        {
            if (fills.FirstOrDefault(fill => fill.Template == template) is { } same)
            {
                return "@" + same.Name;
            }

            var number = fills.Count + 1;
            while (used.Contains("@p" + number))
            {
                number++;
            }

            var name = "p" + number;
            used.Add("@" + name);
            fills.Add(new QueryFill(name, template));
            return "@" + name;
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '-' && At(text, i + 1, '-'))
            {
                var end = text.IndexOfAny(['\n', '\r'], i);
                end = end < 0 ? text.Length : end;
                result.Append(text, i, end - i);
                i = end;
            }
            else if (c == '/' && At(text, i + 1, '*'))
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close < 0 ? text.Length : close + 2;
                result.Append(text, i, end - i);
                i = end;
            }
            else if (c == '\'' || ((c is 'N' or 'n') && At(text, i + 1, '\'') && (i == 0 || !IsWordPart(text[i - 1]))))
            {
                var open = c == '\'' ? i : i + 1;
                var close = Close(text, open, '\'');
                if (close < 0)
                {
                    result.Append(text, i, text.Length - i);
                    break;
                }

                var content = text[(open + 1)..close].Replace("''", "'", StringComparison.Ordinal);
                if (HasFills(content))
                {
                    result.Append(Name(content));
                }
                else
                {
                    result.Append(text, i, close + 1 - i);
                }

                i = close + 1;
            }
            else if (c is '"' or '`' or '[')
            {
                var close = Close(text, i, c == '[' ? ']' : c);
                var end = close < 0 ? text.Length : close + 1;
                if (HasFills(text[i..end]))
                {
                    return new ParameterizedQuery(text, [], ValidationIssue.Error(
                        IssueCodes.QueryFillAsName,
                        "A fill ({{item}} or $var:) is inside a quoted name, so it would choose a table or column.",
                        "Fills are only ever values: write the table and column names in the query, and compare a column with the fill."));
                }

                result.Append(text, i, end - i);
                i = end;
            }
            else if (LoopFills.FirstOrDefault(fill => string.CompareOrdinal(text, i, fill, 0, fill.Length) == 0) is { } loop)
            {
                result.Append(Name(loop));
                i += loop.Length;
            }
            else if (string.CompareOrdinal(text, i, ReferenceSyntax.Variable.Prefix, 0, ReferenceSyntax.Variable.Prefix.Length) == 0
                && ReferenceSyntax.Variable.Tokenize(text[i..]) is [{ Kind: ReferenceTokenKind.Reference, Start: 0 } token, ..])
            {
                result.Append(Name(text.Substring(i, token.Length)));
                i += token.Length;
            }
            else
            {
                result.Append(c);
                i++;
            }
        }

        return new ParameterizedQuery(result.ToString(), fills, null);
    }

    private static bool At(string text, int index, char c) => index < text.Length && text[index] == c;

    private static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' or '@' or '#';

    // The index of the quote that closes the one at open (a doubled quote is part of the text), or -1.
    private static int Close(string text, int open, char close)
    {
        var i = open + 1;
        while (i < text.Length)
        {
            if (text[i] == close)
            {
                if (close != ']' && At(text, i + 1, close))
                {
                    i += 2;
                    continue;
                }

                return i;
            }

            i++;
        }

        return -1;
    }

    [GeneratedRegex(@"@p\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UsedParameter();
}

/// <summary>A query whose fills were turned into parameters by <see cref="QueryTemplate.Parameterize"/>.</summary>
/// <param name="Text">The query with <c>@p1</c>, <c>@p2</c>, … in place of the fills.</param>
/// <param name="Fills">Each parameter and what fills it, in order.</param>
/// <param name="Problem">Why the template can't be used (FCH7410), or <see langword="null"/>.</param>
public sealed record ParameterizedQuery(string Text, IReadOnlyList<QueryFill> Fills, ValidationIssue? Problem);

/// <summary>A parameter of a <see cref="ParameterizedQuery"/>.</summary>
/// <param name="Name">The parameter's name without <c>@</c>, such as <c>p1</c>.</param>
/// <param name="Template">
/// What fills it: a fill as written (<c>{{item}}</c>, <c>$var:Client</c>), or the text of a literal that holds fills
/// (<c>%{{item}}%</c>). The engine fills it in the way it fills text, and binds the result.
/// </param>
public sealed record QueryFill(string Name, string Template);
