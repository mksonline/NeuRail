using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>
/// The built-in "Clean corporate" template (plan §4), written by NeuRail's own code (no third-party asset): a 16:9 master
/// with a title and a body placeholder, one layout per storyboard LAYOUT name (<see cref="DeckLayouts.All"/>), a theme with
/// a blue accent and Segoe UI, and a notes master.
/// </summary>
internal static class BuiltInTemplate
{
    public const string Accent = "#1F6FEB";
    public const string Font = "Segoe UI";
    public const long Width = 12192000;
    public const long Height = 6858000;

    private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>Writes an empty presentation (no slides) with the template's master, layouts, theme and notes master.</summary>
    public static void Write(Stream output)
    {
        using var document = PresentationDocument.Create(output, PresentationDocumentType.Presentation);
        var presentation = document.AddPresentationPart();
        var master = presentation.AddNewPart<SlideMasterPart>("rId1");
        var theme = master.AddNewPart<ThemePart>("rId1");
        Feed(theme, Theme("Clean corporate"));
        presentation.AddPart(theme, "rId2");
        var layoutIds = new StringBuilder();
        for (var i = 0; i < DeckLayouts.All.Count; i++)
        {
            var layout = master.AddNewPart<SlideLayoutPart>($"rId{i + 2}");
            Feed(layout, Layout(DeckLayouts.All[i]));
            layout.AddPart(master, "rId1");
            layoutIds.Append($"<p:sldLayoutId id=\"{2147483649L + i}\" r:id=\"rId{i + 2}\"/>");
        }

        Feed(master, Master(layoutIds.ToString()));
        var notesMaster = presentation.AddNewPart<NotesMasterPart>("rId3");
        var notesTheme = notesMaster.AddNewPart<ThemePart>("rId1");
        Feed(notesTheme, Theme("Notes"));
        Feed(notesMaster, NotesMaster());
        Feed(presentation, $"""
            <p:presentation xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" saveSubsetFonts="1">
              <p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst>
              <p:notesMasterIdLst><p:notesMasterId r:id="rId3"/></p:notesMasterIdLst>
              <p:sldSz cx="{Width}" cy="{Height}"/>
              <p:notesSz cx="6858000" cy="9144000"/>
            </p:presentation>
            """);
    }

    /// <summary>Adds the built-in notes master to a template that has none, so slides can carry speaker notes.</summary>
    public static NotesMasterPart AddNotesMaster(PresentationPart presentationPart, DocumentFormat.OpenXml.Presentation.Presentation presentation)
    {
        var notesMaster = presentationPart.AddNewPart<NotesMasterPart>();
        var notesTheme = notesMaster.AddNewPart<ThemePart>("rId1");
        Feed(notesTheme, Theme("Notes"));
        Feed(notesMaster, NotesMaster());
        var list = new DocumentFormat.OpenXml.Presentation.NotesMasterIdList(new DocumentFormat.OpenXml.Presentation.NotesMasterId { Id = presentationPart.GetIdOfPart(notesMaster) });
        presentation.NotesMasterIdList = list;

        return notesMaster;
    }

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        part.FeedData(stream);
    }

    private static string Theme(string name) => $"""
        <a:theme xmlns:a="{A}" name="{name}">
          <a:themeElements>
            <a:clrScheme name="NeuRail">
              <a:dk1><a:srgbClr val="1F2328"/></a:dk1><a:lt1><a:srgbClr val="FFFFFF"/></a:lt1>
              <a:dk2><a:srgbClr val="24292F"/></a:dk2><a:lt2><a:srgbClr val="F6F8FA"/></a:lt2>
              <a:accent1><a:srgbClr val="{Accent[1..]}"/></a:accent1><a:accent2><a:srgbClr val="8C959F"/></a:accent2>
              <a:accent3><a:srgbClr val="2DA44E"/></a:accent3><a:accent4><a:srgbClr val="BF8700"/></a:accent4>
              <a:accent5><a:srgbClr val="CF222E"/></a:accent5><a:accent6><a:srgbClr val="8250DF"/></a:accent6>
              <a:hlink><a:srgbClr val="0969DA"/></a:hlink><a:folHlink><a:srgbClr val="8250DF"/></a:folHlink>
            </a:clrScheme>
            <a:fontScheme name="NeuRail">
              <a:majorFont><a:latin typeface="{Font} Semibold"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont>
              <a:minorFont><a:latin typeface="{Font}"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont>
            </a:fontScheme>
            <a:fmtScheme name="NeuRail">
              <a:fillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:fillStyleLst>
              <a:lnStyleLst><a:ln w="6350"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="12700"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="19050"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln></a:lnStyleLst>
              <a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>
              <a:bgFillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:bgFillStyleLst>
            </a:fmtScheme>
          </a:themeElements>
        </a:theme>
        """;

    private static string Master(string layoutIds) => $"""
        <p:sldMaster xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}">
          <p:cSld>
            <p:bg><p:bgRef idx="1001"><a:schemeClr val="bg1"/></p:bgRef></p:bg>
            <p:spTree>
              <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
              <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
              {Placeholder(2, "Title Placeholder 1", "title", null, DeckGeometry.TitleBox)}
              {Placeholder(3, "Text Placeholder 2", "body", 1, DeckGeometry.BodyBox)}
              <p:cxnSp><p:nvCxnSpPr><p:cNvPr id="4" name="Accent line"/><p:cNvCxnSpPr/><p:nvPr userDrawn="1"/></p:nvCxnSpPr><p:spPr><a:xfrm><a:off x="{DeckGeometry.Margin}" y="{DeckGeometry.TitleBox.Bottom + 45720}"/><a:ext cx="1097280" cy="0"/></a:xfrm><a:prstGeom prst="line"><a:avLst/></a:prstGeom><a:ln w="38100"><a:solidFill><a:schemeClr val="accent1"/></a:solidFill></a:ln></p:spPr></p:cxnSp>
            </p:spTree>
          </p:cSld>
          <p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>
          <p:sldLayoutIdLst>{layoutIds}</p:sldLayoutIdLst>
          <p:txStyles>
            <p:titleStyle><a:lvl1pPr algn="l"><a:defRPr sz="3200" b="0"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mj-lt"/></a:defRPr></a:lvl1pPr></p:titleStyle>
            <p:bodyStyle>
              <a:lvl1pPr marL="285750" indent="-285750"><a:spcBef><a:spcPts val="1200"/></a:spcBef><a:buFont typeface="Arial"/><a:buChar char="•"/><a:defRPr sz="2000"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/></a:defRPr></a:lvl1pPr>
              <a:lvl2pPr marL="685800" indent="-228600"><a:spcBef><a:spcPts val="600"/></a:spcBef><a:buFont typeface="Arial"/><a:buChar char="–"/><a:defRPr sz="1800"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/></a:defRPr></a:lvl2pPr>
            </p:bodyStyle>
            <p:otherStyle><a:lvl1pPr><a:defRPr sz="1800"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/></a:defRPr></a:lvl1pPr></p:otherStyle>
          </p:txStyles>
        </p:sldMaster>
        """;

    private static string Layout(string name)
    {
        var centred = name is DeckLayouts.Title or DeckLayouts.Section or DeckLayouts.Closing;
        var shapes = centred
            ? Placeholder(2, "Title 1", "ctrTitle", null, DeckGeometry.CentreTitle) + Placeholder(3, "Subtitle 2", "subTitle", 1, DeckGeometry.CentreSubtitle)
            : Placeholder(2, "Title 1", "title", null, DeckGeometry.TitleBox) + (name is DeckLayouts.Bullets or DeckLayouts.Agenda ? Placeholder(3, "Content 2", "body", 1, DeckGeometry.BodyBox) : string.Empty);
        var type = name switch
        {
            DeckLayouts.Title or DeckLayouts.Closing => "title",
            DeckLayouts.Section => "secHead",
            DeckLayouts.Bullets or DeckLayouts.Agenda => "obj",
            _ => "titleOnly",
        };
        return $"""
            <p:sldLayout xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" type="{type}" preserve="1">
              <p:cSld name="{System.Security.SecurityElement.Escape(name)}">
                <p:spTree>
                  <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                  <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
                  {shapes}
                </p:spTree>
              </p:cSld>
              <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>
            </p:sldLayout>
            """;
    }

    private static string NotesMaster() => $"""
        <p:notesMaster xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}">
          <p:cSld>
            <p:spTree>
              <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
              <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
              <p:sp><p:nvSpPr><p:cNvPr id="2" name="Slide Image Placeholder 1"/><p:cNvSpPr><a:spLocks noGrp="1" noRot="1" noChangeAspect="1"/></p:cNvSpPr><p:nvPr><p:ph type="sldImg" idx="2"/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x="381000" y="685800"/><a:ext cx="6096000" cy="3429000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:sp>
              <p:sp><p:nvSpPr><p:cNvPr id="3" name="Notes Placeholder 2"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="body" sz="quarter" idx="3"/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x="685800" y="4343400"/><a:ext cx="5486400" cy="4114800"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:endParaRPr lang="en-US"/></a:p></p:txBody></p:sp>
            </p:spTree>
          </p:cSld>
          <p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>
          <p:notesStyle><a:lvl1pPr><a:defRPr sz="1200"><a:solidFill><a:schemeClr val="tx1"/></a:solidFill><a:latin typeface="+mn-lt"/></a:defRPr></a:lvl1pPr></p:notesStyle>
        </p:notesMaster>
        """;

    private static string Placeholder(int id, string name, string type, int? index, Box box) => $"""
        <p:sp><p:nvSpPr><p:cNvPr id="{id}" name="{name}"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="{type}"{(index is { } idx ? $" idx=\"{idx}\"" : string.Empty)}/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x="{box.X}" y="{box.Y}"/><a:ext cx="{box.W}" cy="{box.H}"/></a:xfrm></p:spPr><p:txBody><a:bodyPr{(type is "title" or "ctrTitle" ? " anchor=\"b\"" : string.Empty)}/><a:lstStyle/><a:p><a:endParaRPr lang="en-US"/></a:p></p:txBody></p:sp>
        """;
}
