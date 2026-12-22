using System.Text.RegularExpressions;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Architecture;

/// <summary>
/// The link check over the docs (R4.21): every relative Markdown link opens a file, the decision index and the files in
/// <c>docs/decisions</c> list the same decisions, every <c>DEC-nnn</c> named in the docs or the code exists, and every
/// <c>docs/ARCHITECTURE.md</c> §n the code cites is a section of the map.
/// </summary>
public sealed partial class DocsLinkTests
{
    private static readonly string[] SkippedFolders = ["bin", "obj", "TestResults", "worktrees", "node_modules"];

    [Fact]
    public void MarkdownLinks_OpenAFile()
    {
        var broken = MarkdownFiles()
            .SelectMany(file => MarkdownLink().Matches(File.ReadAllText(file)).Select(match => (file, link: match.Groups["target"].Value)))
            .Where(pair => !IsExternal(pair.link))
            .Where(pair => !Exists(Path.Join(Path.GetDirectoryName(pair.file), pair.link.Split('#')[0])))
            .Select(pair => $"{Relative(pair.file)} → {pair.link}");

        Assert.Empty(broken);
    }

    [Fact]
    public void DecisionIndex_ListsEveryDecisionFileOnceInOrder()
    {
        var rows = IndexRows();
        var files = Directory.GetFiles(Path.Join(RepositoryFiles.Root, "docs", "decisions"), "DEC-*.md")
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(files, rows.Select(row => row.Id));
        Assert.All(rows, row => Assert.Equal($"decisions/{row.Id}.md", row.Link));
        Assert.Equal(Enumerable.Range(1, rows.Count).Select(number => $"DEC-{number:000}"), rows.Select(row => row.Id));
    }

    [Fact]
    public void DecisionFiles_StartWithTheirIdAndStatus()
    {
        var wrong = IndexRows()
            .Select(row => (row, text: File.ReadAllText(Path.Join(RepositoryFiles.Root, "docs", "decisions", row.Id + ".md"))))
            .Where(pair => !pair.text.StartsWith($"# {pair.row.Id} · ", StringComparison.Ordinal)
                || StatusLine().Match(pair.text) is not { Success: true } status
                || !IsTheIndexStatus(status.Groups["status"].Value, pair.row.Status)
                || !pair.text.Contains("## Decision", StringComparison.Ordinal))
            .Select(pair => pair.row.Id);

        Assert.Empty(wrong);
    }

    [Fact]
    public void DecisionIds_NamedInDocsAndCode_Exist()
    {
        var known = IndexRows().Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var unknown = MarkdownFiles().Concat(CodeFiles())
            .SelectMany(file => DecisionId().Matches(File.ReadAllText(file)).Select(match => (file, id: match.Value)))
            .Where(pair => !known.Contains(pair.id))
            .Select(pair => $"{Relative(pair.file)}: {pair.id}")
            .Distinct(StringComparer.Ordinal);

        Assert.Empty(unknown);
    }

    [Fact]
    public void ArchitectureSections_CitedInCode_Exist()
    {
        var sections = SectionHeading().Matches(File.ReadAllText(Path.Join(RepositoryFiles.Root, "docs", "ARCHITECTURE.md")))
            .Select(match => match.Groups["number"].Value)
            .ToHashSet(StringComparer.Ordinal);
        var missing = CodeFiles()
            .SelectMany(file => ArchitectureCitation().Matches(File.ReadAllText(file)).Select(match => (file, section: match.Groups["number"].Value)))
            .Where(pair => !sections.Contains(pair.section))
            .Select(pair => $"{Relative(pair.file)}: §{pair.section}");

        Assert.NotEmpty(sections);
        Assert.Empty(missing);
    }

    [Fact]
    public void Map_LinksEachDetailFileAndEachProjectHasANote()
    {
        var map = File.ReadAllText(Path.Join(RepositoryFiles.Root, "docs", "ARCHITECTURE.md"));
        var details = Directory.GetFiles(Path.Join(RepositoryFiles.Root, "docs", "architecture"), "*.md").Select(Path.GetFileName);
        var projects = Directory.GetDirectories(Path.Join(RepositoryFiles.Root, "src"), "NeuRail.*");

        Assert.All(details, file => Assert.Contains($"(architecture/{file})", map, StringComparison.Ordinal));
        Assert.All(projects, project => Assert.True(File.Exists(Path.Join(project, "README.md")), $"{Path.GetFileName(project)} has no README.md"));
    }

    private static List<(string Id, string Link, string Status)> IndexRows() =>
        [.. IndexRow().Matches(File.ReadAllText(Path.Join(RepositoryFiles.Root, "docs", "DECISIONS.md")))
            .Select(match => (match.Groups["id"].Value, match.Groups["link"].Value, match.Groups["status"].Value.Trim()))];

    // The docs people and Claude read: the root's Markdown, docs/, the project notes and Claude's rules, skills and agents.
    private static IEnumerable<string> MarkdownFiles() =>
        Directory.GetFiles(RepositoryFiles.Root, "*.md")
            .Concat(Walk(Path.Join(RepositoryFiles.Root, "docs"), "*.md"))
            .Concat(Directory.GetDirectories(Path.Join(RepositoryFiles.Root, "src")).Select(project => Path.Join(project, "README.md")).Where(File.Exists))
            .Concat(new[] { "rules", "skills", "agents" }.SelectMany(folder => Walk(Path.Join(RepositoryFiles.Root, ".claude", folder), "*.md")));

    private static IEnumerable<string> CodeFiles() =>
        new[] { "src", "tests", "scripts" }.SelectMany(folder => Walk(Path.Join(RepositoryFiles.Root, folder), "*.cs"))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static IEnumerable<string> Walk(string folder, string pattern)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.GetFiles(folder, pattern)
            .Concat(Directory.GetDirectories(folder)
                .Where(child => !SkippedFolders.Contains(Path.GetFileName(child), StringComparer.Ordinal))
                .SelectMany(child => Walk(child, pattern)));
    }

    // The index shows the status up to its first note: "Accepted" for "Accepted (It 1 · M3)", or the whole line.
    private static bool IsTheIndexStatus(string full, string shown) =>
        full == shown || (full.StartsWith(shown, StringComparison.Ordinal) && full[shown.Length..] is [' ' or ';' or '.', ..]);

    private static bool IsExternal(string link) => link.StartsWith('#') || UriScheme().IsMatch(link);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static string Relative(string file) => Path.GetRelativePath(RepositoryFiles.Root, file).Replace('\\', '/');

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex("^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex UriScheme();

    [GeneratedRegex(@"\bDEC-\d{3}\b")]
    private static partial Regex DecisionId();

    [GeneratedRegex(@"^\| \[(?<id>DEC-\d{3})\]\((?<link>[^)]+)\) \| [^|]+ \| (?<status>[^|]+) \|", RegexOptions.Multiline)]
    private static partial Regex IndexRow();

    [GeneratedRegex(@"^- \*\*Status:\*\* (?<status>.+?)\r?$", RegexOptions.Multiline)]
    private static partial Regex StatusLine();

    [GeneratedRegex(@"^## (?<number>\d+)\. ", RegexOptions.Multiline)]
    private static partial Regex SectionHeading();

    [GeneratedRegex(@"ARCHITECTURE\.md(?:</c>|`)? §(?<number>\d+)")]
    private static partial Regex ArchitectureCitation();
}
