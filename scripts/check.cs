// The full check: build with warnings as errors, run every test with coverage, enforce the coverage gates from
// docs/CONVENTIONS.md, and print a summary of 20 lines or fewer. Exits non-zero when anything fails.
// Usage, from anywhere in the repository: dotnet run scripts/check.cs
// Uses the BCL only (DEC-011). Generated code (files under obj/ and EF Core migrations) and test projects don't count for coverage.
// Each test project writes its TRX and coverage report to its own folder under TestResults/check. When coverlet crashes while
// saving a project's hit counts, that project runs once more; if it crashes again, the summary names the project and the
// gates it couldn't measure say "unverified" instead of "BELOW GATE".
// It also reports the source files over 400 lines (R4.23): a report, not a gate.
using System.Diagnostics;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

const string Solution = "NeuRail.slnx";
const int MaxDetailLines = 6;
const int LargeFileLines = 400;
const int LargestFilesShown = 5;

var root = FindRepositoryRoot(Environment.CurrentDirectory);
if (root is null)
{
    Console.Error.WriteLine($"check: {Solution} not found; run from inside the NeuRail repository.");
    return 2;
}

var summary = new List<string> { "NeuRail check" };
var results = Path.Join(root, "TestResults", "check");
if (Directory.Exists(results))
{
    Directory.Delete(results, recursive: true);
}

var build = await RunAsync(root, "build", Solution, "-v", "q", "-nologo");
if (build.ExitCode != 0)
{
    summary.Add("  Build     FAILED");
    summary.AddRange(DistinctLines(build.Output, " error ").Take(MaxDetailLines).Select(line => "    " + Shorten(line, root)));
    return Finish(summary, passed: false);
}

summary.Add("  Build     ok (warnings are errors)");

// The test projects run side by side, as dotnet test runs a solution: one at a time took about 40 s longer and still crashed.
// Coverlet's tracker sometimes can't replace its hits file while a test process exits (a file lock outside our code), and the
// process dies before saving the rest. The tests have passed by then, but the project's report misses most of its hits, so the
// project runs once more, straight away.
var runs = await Task.WhenAll(ReadTestProjects(Path.Join(root, Solution)).Select(async project =>
{
    var run = await TestAsync(root, project, Path.Join(results, Path.GetFileNameWithoutExtension(project)), rerun: false);
    return run.Crash is null ? run : await TestAsync(root, project, run.Results + ".rerun", rerun: true);
}));

var failed = runs.SelectMany(run => run.Failed).ToList();
var total = runs.Sum(run => run.Total);
var passed = runs.Sum(run => run.Passed);
var exited = runs.Where(run => run.ExitCode != 0 && run.Failed.Count == 0).ToList();
var recovered = runs.Where(run => run.Rerun && run.Crash is null).ToList();
var lost = runs.Where(run => run.Crash is not null).ToList();
var testsPassed = total > 0 && failed.Count == 0 && exited.Count == 0;
summary.Add(total == 0
    ? "  Tests     FAILED: no test results"
    : $"  Tests     {passed} passed, {failed.Count} failed, {total - passed - failed.Count} not run");
summary.AddRange(failed.Take(MaxDetailLines).Select(name => "    failed: " + name));
if (exited.Count > 0)
{
    summary.Add($"    dotnet test exited with code {exited[0].ExitCode}: {Names(exited)}");
}

if (recovered.Count > 0)
{
    summary.Add($"    rerun after coverlet crashed saving hit counts: {Names(recovered)}");
}

if (lost.Count > 0)
{
    summary.Add($"    coverage lost, coverlet crashed saving hit counts twice: {Names(lost)}");
    summary.Add("    cause: " + Clip($"{lost[0].Crash} (a file lock outside our code; run the check again)"));
}

var gates = ReadGates(Path.Join(root, "docs", "CONVENTIONS.md"));
var coverage = ReadCoverage(runs.Select(run => run.Results));
var gatesPassed = gates.Count > 0 && lost.Count == 0;
summary.Add("  Coverage  line / branch   (gate)");
foreach (var gate in gates)
{
    var assemblies = gate.Projects.Count == 0 ? coverage.Assemblies : gate.Projects;
    var measured = coverage.Measure(assemblies);
    if (measured is null)
    {
        summary.Add($"    {gate.Area,-22} n/a");
        continue;
    }

    var (lineRate, branchRate) = measured.Value;
    var ok = lineRate * 100 >= gate.Line && branchRate * 100 >= gate.Branch;
    gatesPassed &= ok;

    // A crashed project's report still lists its lines, only without hits, so lost coverage can only lower a row.
    var verdict = ok ? "ok" : lost.Count > 0 ? "unverified" : "BELOW GATE";
    summary.Add(string.Create(
        CultureInfo.InvariantCulture,
        $"    {gate.Area,-22} {lineRate * 100,5:F1}% / {branchRate * 100,5:F1}%   ({gate.Line}% / {gate.Branch}%)  {verdict}"));
}

if (gates.Count == 0)
{
    summary.Add("    FAILED: no coverage gate table in docs/CONVENTIONS.md");
}

// The size report: code files in src and scripts over LargeFileLines lines, largest first. EF Core migrations and build
// output don't count. The whole list goes to TestResults/check/size-report.txt; a passing run's summary also shows the
// largest few, and a failing one leaves the room to the failures, so the summary stays within 20 lines.
var large = LargeFiles(root);
Directory.CreateDirectory(results);
File.WriteAllLines(Path.Join(results, "size-report.txt"), large.Select(file => $"{file.Lines,6}  {file.Path}"));
summary.Add($"  Size      {large.Count} source files over {LargeFileLines} lines (a report, not a gate; all in TestResults/check/size-report.txt)");
if (testsPassed && gatesPassed)
{
    summary.AddRange(large.Take(LargestFilesShown).Select(file => $"    {file.Lines,5}  {file.Path}"));
}

return Finish(summary, testsPassed && gatesPassed);

static int Finish(List<string> summary, bool passed)
{
    summary.Add(passed ? "Result: PASS" : "Result: FAIL (details in TestResults/check)");
    foreach (var line in summary)
    {
        Console.WriteLine(line);
    }

    return passed ? 0 : 1;
}

static List<(string Path, int Lines)> LargeFiles(string root)
{
    string[] extensions = [".cs", ".razor", ".js"];
    string[] skipped = ["bin", "obj", "Migrations", "node_modules"];
    return [.. new[] { "src", "scripts" }
        .Select(folder => Path.Join(root, folder))
        .Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        .Where(file => extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
        .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => skipped.Contains(part, StringComparer.Ordinal)))
        .Select(file => (Path: Path.GetRelativePath(root, file).Replace('\\', '/'), Lines: File.ReadLines(file).Count()))
        .Where(file => file.Lines > LargeFileLines)
        .OrderByDescending(file => file.Lines)
        .ThenBy(file => file.Path, StringComparer.Ordinal)];
}

static string? FindRepositoryRoot(string start)
{
    for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Join(directory.FullName, Solution)))
        {
            return directory.FullName;
        }
    }

    return null;
}

static async Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, params string[] arguments)
{
    var startInfo = new ProcessStartInfo("dotnet")
    {
        WorkingDirectory = workingDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    startInfo.Environment["DOTNET_NOLOGO"] = "1";
    startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
    using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Couldn't start dotnet.");
    var output = process.StandardOutput.ReadToEndAsync();
    var errors = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    return (process.ExitCode, await output + await errors);
}

static IEnumerable<string> DistinctLines(string output, string marker) =>
    output.Split('\n').Select(line => line.Trim()).Where(line => line.Contains(marker, StringComparison.Ordinal)).Distinct();

static string Shorten(string line, string root)
{
    var text = line.Replace(root + Path.DirectorySeparatorChar, string.Empty, StringComparison.OrdinalIgnoreCase);
    var project = text.IndexOf(" [", StringComparison.Ordinal);
    return Clip(project > 0 ? text[..project] : text);
}

static string Clip(string text) => text.Length > 110 ? text[..110] + "…" : text;

static string Names(IEnumerable<TestRun> runs) => string.Join(", ", runs.Select(run => run.Name));

static XDocument LoadXml(string path)
{
    var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
    using var reader = XmlReader.Create(path, settings);
    return XDocument.Load(reader);
}

// The solution's *.Tests projects, the same rule tests/Directory.Build.props uses.
static List<string> ReadTestProjects(string solution) =>
    [.. LoadXml(solution).Descendants("Project")
        .Select(project => (string?)project.Attribute("Path") ?? string.Empty)
        .Where(path => Path.GetFileNameWithoutExtension(path).EndsWith(".Tests", StringComparison.Ordinal))];

// Runs one test project with coverage into its own results folder and reads its TRX.
static async Task<TestRun> TestAsync(string root, string project, string results, bool rerun)
{
    var test = await RunAsync(root, "test", project, "--no-build", "-v", "q", "-nologo", "--collect:XPlat Code Coverage", "--logger", "trx", "--results-directory", results);
    XNamespace trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    var total = 0;
    var passed = 0;
    var failed = new List<string>();
    string? crash = null;
    var files = Directory.Exists(results) ? Directory.GetFiles(results, "*.trx") : [];
    foreach (var file in files)
    {
        var document = LoadXml(file);
        var counters = document.Descendants(trx + "Counters").FirstOrDefault();
        total += (int?)counters?.Attribute("total") ?? 0;
        passed += (int?)counters?.Attribute("passed") ?? 0;
        failed.AddRange(document.Descendants(trx + "UnitTestResult")
            .Where(result => (string?)result.Attribute("outcome") == "Failed")
            .Select(result => (string?)result.Attribute("testName") ?? "?"));
        crash ??= FindCoverletCrash(document.Descendants(trx + "ResultSummary").FirstOrDefault()?.Value);
    }

    return new TestRun(project, results, rerun, test.ExitCode, total, passed, failed, crash);
}

// The test process's output in the TRX shows the crash as "Unhandled exception. System.IO.IOException: Unable to remove the
// file to be replaced." with a stack trace through Coverlet.Core.Instrumentation.Tracker.<module>_<guid>.UnloadModule.
// Returns that exception without its namespace, or null when there was no such crash.
static string? FindCoverletCrash(string? output)
{
    const string Unhandled = "Unhandled exception.";
    var lines = (output ?? string.Empty).Split('\n').Select(line => line.Trim()).ToList();
    if (!lines.Exists(line => line.Contains("Coverlet.Core.Instrumentation.Tracker.", StringComparison.Ordinal) && line.Contains(".UnloadModule(", StringComparison.Ordinal)))
    {
        return null;
    }

    var exception = lines.Find(line => line.StartsWith(Unhandled, StringComparison.Ordinal))?[Unhandled.Length..].Trim() ?? "unknown error";
    var colon = exception.IndexOf(':', StringComparison.Ordinal);
    var type = colon > 0 ? exception[..colon] : exception;
    return type[(type.LastIndexOf('.') + 1)..] + exception[type.Length..];
}

static List<Gate> ReadGates(string conventionsPath)
{
    var gates = new List<Gate>();
    if (!File.Exists(conventionsPath))
    {
        return gates;
    }

    var lines = File.ReadAllLines(conventionsPath);
    var header = Array.FindIndex(lines, line => line.Replace(" ", string.Empty, StringComparison.Ordinal).StartsWith("|Area|Line|Branch|", StringComparison.Ordinal));
    for (var i = header + 2; header >= 0 && i < lines.Length && lines[i].StartsWith('|'); i++)
    {
        var cells = lines[i].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (cells.Length == 3
            && int.TryParse(cells[1].TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var line)
            && int.TryParse(cells[2].TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var branch))
        {
            // "Core, Engine, Widgets" names projects; "Whole solution" covers every measured assembly.
            var projects = cells[0].StartsWith("Whole", StringComparison.OrdinalIgnoreCase)
                ? []
                : cells[0].Split(',', StringSplitOptions.TrimEntries).Select(name => "NeuRail." + name).ToList();
            gates.Add(new Gate(cells[0], line, branch, projects));
        }
    }

    return gates;
}

static Coverage ReadCoverage(IEnumerable<string> directories)
{
    var coverage = new Coverage();
    var files = directories.Where(Directory.Exists).SelectMany(directory => Directory.GetFiles(directory, "coverage.cobertura.xml", SearchOption.AllDirectories));
    foreach (var file in files)
    {
        // Coverlet writes file names relative to the common root of the files a run instrumented, which differs between
        // test projects (src/ for one, the repository for another), so each name is made absolute before merging.
        var report = LoadXml(file);
        var roots = report.Descendants("source").Select(source => source.Value.Replace('\\', '/')).ToList();
        var root = roots.Count == 1 ? roots[0].TrimEnd('/') + "/" : string.Empty;
        foreach (var package in report.Descendants("package"))
        {
            var assembly = (string?)package.Attribute("name") ?? string.Empty;
            if (!assembly.StartsWith("NeuRail.", StringComparison.Ordinal) || assembly.EndsWith(".Tests", StringComparison.Ordinal) || assembly.EndsWith(".TestKit", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var type in package.Descendants("class"))
            {
                var name = ((string?)type.Attribute("filename") ?? string.Empty).Replace('\\', '/');
                var source = Path.IsPathRooted(name) ? name : root + name;
                if (source.Contains("/obj/", StringComparison.Ordinal) || source.Contains("/Migrations/", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var line in type.Elements("lines").Elements("line"))
                {
                    coverage.Add(assembly, source, line);
                }
            }
        }
    }

    return coverage;
}

/// <summary>
/// One run of a test project: its results folder, whether it reran after a coverlet crash, dotnet test's exit code, test totals,
/// failed tests and the coverlet crash, if any.
/// </summary>
internal sealed record TestRun(string Project, string Results, bool Rerun, int ExitCode, int Total, int Passed, List<string> Failed, string? Crash)
{
    /// <summary>The project's name without the NeuRail prefix, as the summary shows it.</summary>
    public string Name => Path.GetFileNameWithoutExtension(Project).Replace("NeuRail.", string.Empty, StringComparison.Ordinal);
}

/// <summary>One row of the coverage gate table in docs/CONVENTIONS.md.</summary>
internal sealed record Gate(string Area, int Line, int Branch, List<string> Projects);

/// <summary>Line and branch hits merged across every coverage report, by assembly, file and line.</summary>
internal sealed class Coverage
{
    private readonly Dictionary<(string Assembly, string File, int Line), (bool Hit, int Covered, int Total)> _lines = [];

    public List<string> Assemblies => [.. _lines.Keys.Select(key => key.Assembly).Distinct()];

    public void Add(string assembly, string file, XElement line)
    {
        var key = (assembly, file, (int?)line.Attribute("number") ?? 0);
        var hit = ((int?)line.Attribute("hits") ?? 0) > 0;
        var (covered, total) = ParseConditions((string?)line.Attribute("condition-coverage"));
        _lines[key] = _lines.TryGetValue(key, out var seen)
            ? (seen.Hit || hit, Math.Max(seen.Covered, covered), Math.Max(seen.Total, total))
            : (hit, covered, total);
    }

    public (double Line, double Branch)? Measure(List<string> assemblies)
    {
        var lines = _lines.Where(entry => assemblies.Contains(entry.Key.Assembly)).Select(entry => entry.Value).ToList();
        if (lines.Count == 0)
        {
            return null;
        }

        var branches = lines.Sum(line => line.Total);
        var branchRate = branches == 0 ? 1 : (double)lines.Sum(line => line.Covered) / branches;
        return ((double)lines.Count(line => line.Hit) / lines.Count, branchRate);
    }

    // Coverlet writes branch coverage as, for example, "50% (1/2)".
    private static (int Covered, int Total) ParseConditions(string? text)
    {
        var open = text?.IndexOf('(', StringComparison.Ordinal) ?? -1;
        var slash = text?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        var close = text?.IndexOf(')', StringComparison.Ordinal) ?? -1;
        return open >= 0 && slash > open && close > slash
            && int.TryParse(text![(open + 1)..slash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var covered)
            && int.TryParse(text[(slash + 1)..close], NumberStyles.Integer, CultureInfo.InvariantCulture, out var total)
            ? (covered, total)
            : (0, 0);
    }
}
