// Writes docs/help/storyboard-template.docx: the blank storyboard template of docs/help/storyboard-assistant-instructions.md
// as a Word document, one paragraph per line, with the BCL only (no package).
// Usage: dotnet run scripts/make-storyboard-template.cs [output.docx]
using System.IO.Compression;
using System.Security;
using System.Text;

var root = Directory.GetCurrentDirectory();
var instructions = await File.ReadAllTextAsync(Path.Join(root, "docs", "help", "storyboard-assistant-instructions.md"));
var start = instructions.IndexOf("## Blank template", StringComparison.Ordinal);
var open = instructions.IndexOf("```", start, StringComparison.Ordinal) + 3;
var close = instructions.IndexOf("```", open, StringComparison.Ordinal);
var lines = instructions[open..close].Trim('\r', '\n').Split('\n').Select(line => line.TrimEnd('\r')).ToList();
var output = args.Length > 0 ? args[0] : Path.Join(root, "docs", "help", "storyboard-template.docx");

var body = new StringBuilder();
body.Append(Paragraph("NeuRail presentation storyboard", "Title"));
body.Append(Paragraph("Fill in the lines a slide uses and delete the rest. Paste pictures with their short name as the caption.", null));
foreach (var line in lines)
{
    body.Append(Paragraph(line, line.StartsWith("SLIDE", StringComparison.Ordinal) || line is "PRESENTATION" or "SOURCES" or "IMAGES" or "OPEN ITEMS" ? "Heading2" : null));
}

await using (var file = File.Create(output))
using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
{
    Entry(zip, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>""");
    Entry(zip, "_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
    Entry(zip, "word/_rels/document.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
    Entry(zip, "word/styles.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:rPr><w:sz w:val="22"/></w:rPr></w:style><w:style w:type="paragraph" w:styleId="Title"><w:name w:val="Title"/><w:basedOn w:val="Normal"/><w:rPr><w:sz w:val="40"/></w:rPr></w:style><w:style w:type="paragraph" w:styleId="Heading2"><w:name w:val="heading 2"/><w:basedOn w:val="Normal"/><w:pPr><w:spacing w:before="240"/></w:pPr><w:rPr><w:b/><w:sz w:val="26"/></w:rPr></w:style></w:styles>""");
    Entry(zip, "word/document.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr/></w:body></w:document>""");
}

Console.WriteLine($"Wrote {output} ({lines.Count} template lines).");

static string Paragraph(string text, string? style) =>
    $"<w:p>{(style is null ? string.Empty : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>")}<w:r><w:t xml:space=\"preserve\">{SecurityElement.Escape(text)}</w:t></w:r></w:p>";

static void Entry(ZipArchive zip, string path, string xml)
{
    using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
    writer.Write(xml);
}
