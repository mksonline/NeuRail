using System.Text;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>What kind of shape an element became, for its build entry.</summary>
internal enum ShapeKind
{
    /// <summary>A text shape (bullets).</summary>
    Text,

    /// <summary>A chart or table frame.</summary>
    Graphic,

    /// <summary>A picture.</summary>
    Picture,
}

/// <summary>
/// One click per beat (spec "Speaker notes"): each beat's element appears on its click, in beat order. <c>pointN</c>
/// appears as its own paragraph of the bullet list; <c>chart1&gt;Q3</c> and later beats on an element already shown add
/// no click (build-by-category is on the cut list, §12 G12). Elements no beat names are there from the start.
/// </summary>
internal static class DeckAnimations
{
    /// <summary>The slide's <c>p:timing</c>, or empty when no beat names an element on the slide.</summary>
    public static string Timing(IReadOnlyList<string> clicks, IReadOnlyDictionary<string, (int Id, ShapeKind Kind)> shapes)
    {
        var targets = new List<(int Shape, ShapeKind Kind, int? Paragraph)>();
        foreach (var click in clicks)
        {
            var element = click.Split('>')[0];
            (int Shape, ShapeKind Kind, int? Paragraph)? target = null;
            // Points are paragraphs of one bullet shape (keyed point1); anything else is a shape of its own.
            if (element.StartsWith("point", StringComparison.Ordinal) && int.TryParse(element.AsSpan(5), out var number) && number > 0)
            {
                if (shapes.TryGetValue("point1", out var list))
                {
                    target = (list.Id, ShapeKind.Text, number - 1);
                }
            }
            else if (shapes.TryGetValue(element, out var shape))
            {
                target = (shape.Id, shape.Kind, null);
            }

            if (target is { } found && !targets.Any(known => known.Shape == found.Shape && (known.Paragraph is null || known.Paragraph == found.Paragraph)))
            {
                targets.Add(found);
            }
        }

        if (targets.Count == 0)
        {
            return string.Empty;
        }

        var id = 3;
        var sequence = new StringBuilder();
        foreach (var (shape, _, paragraph) in targets)
        {
            var target = paragraph is { } p ? $"<p:spTgt spid=\"{shape}\"><p:txEl><p:pRg st=\"{p}\" end=\"{p}\"/></p:txEl></p:spTgt>" : $"<p:spTgt spid=\"{shape}\"/>";
            sequence.Append($"""<p:par><p:cTn id="{id++}" fill="hold"><p:stCondLst><p:cond delay="indefinite"/></p:stCondLst><p:childTnLst><p:par><p:cTn id="{id++}" fill="hold"><p:stCondLst><p:cond delay="0"/></p:stCondLst><p:childTnLst><p:par><p:cTn id="{id++}" presetID="1" presetClass="entr" presetSubtype="0" fill="hold" grpId="0" nodeType="clickEffect"><p:stCondLst><p:cond delay="0"/></p:stCondLst><p:childTnLst><p:set><p:cBhvr><p:cTn id="{id++}" dur="1" fill="hold"><p:stCondLst><p:cond delay="0"/></p:stCondLst></p:cTn><p:tgtEl>{target}</p:tgtEl><p:attrNameLst><p:attrName>style.visibility</p:attrName></p:attrNameLst></p:cBhvr><p:to><p:strVal val="visible"/></p:to></p:set></p:childTnLst></p:cTn></p:par></p:childTnLst></p:cTn></p:par></p:childTnLst></p:cTn></p:par>""");
        }

        var builds = new StringBuilder();
        foreach (var group in targets.GroupBy(target => target.Shape))
        {
            var (shape, kind, _) = group.First();
            builds.Append(kind switch
            {
                ShapeKind.Graphic => $"<p:bldGraphic spid=\"{shape}\" grpId=\"0\"><p:bldAsOne/></p:bldGraphic>",
                ShapeKind.Text when group.Any(target => target.Paragraph is not null) => $"<p:bldP spid=\"{shape}\" grpId=\"0\" build=\"p\"/>",
                ShapeKind.Text => $"<p:bldP spid=\"{shape}\" grpId=\"0\" animBg=\"1\"/>",
                _ => string.Empty,
            });
        }

        var buildList = builds.Length > 0 ? $"<p:bldLst>{builds}</p:bldLst>" : string.Empty;
        return $"""<p:timing><p:tnLst><p:par><p:cTn id="1" dur="indefinite" restart="never" nodeType="tmRoot"><p:childTnLst><p:seq concurrent="1" nextAc="seek"><p:cTn id="2" dur="indefinite" nodeType="mainSeq"><p:childTnLst>{sequence}</p:childTnLst></p:cTn><p:prevCondLst><p:cond evt="onPrev" delay="0"><p:tgtEl><p:sldTgt/></p:tgtEl></p:cond></p:prevCondLst><p:nextCondLst><p:cond evt="onNext" delay="0"><p:tgtEl><p:sldTgt/></p:tgtEl></p:cond></p:nextCondLst></p:seq></p:childTnLst></p:cTn></p:par></p:tnLst>{buildList}</p:timing>""";
    }
}
