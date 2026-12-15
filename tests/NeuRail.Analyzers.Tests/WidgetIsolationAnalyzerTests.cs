using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NeuRail.Core.Widgets;

namespace NeuRail.Analyzers.Tests;

/// <summary>
/// The widget analyzer (R1.57, DEC-052): a widget assembly that reaches I/O directly fails to build, with a message
/// that says what to use instead. Each test compiles a snippet against the real Core and runs the analyzer on it.
/// </summary>
public sealed class WidgetIsolationAnalyzerTests
{
    // A minimal widget: BODY is its run, MEMBERS more members of the widget, EXTRA more types in the assembly.
    private const string Widget = """
        using System;
        using System.IO;
        using System.Threading;
        using System.Threading.Tasks;
        using NeuRail.Core.Widgets;

        [Widget("test.sample", "Sample", "Testing")]
        public sealed class SampleWidget : WidgetBase
        {
            /*MEMBERS*/

            protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
            {
                await Task.Yield();
                /*BODY*/
            }
        }

        /*EXTRA*/
        """;

    [Fact]
    public async Task Analyze_WidgetReadsAFile_FailsWithNR1002()
    {
        var diagnostic = Assert.Single(await AnalyzeAsync(WidgetRunning("""_ = File.ReadAllText("secrets.txt");""")));

        Assert.Equal("NR1002", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "'File.ReadAllText' reads or writes files directly; a widget uses the project's files and document stores through IWidgetContext",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("""using var client = new System.Net.Http.HttpClient();""", "NR1001", "new HttpClient")]
    [InlineData("""_ = System.Net.Dns.GetHostAddresses("example.com");""", "NR1001", "Dns.GetHostAddresses")]
    [InlineData("""using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);""", "NR1001", "new Socket")]
    [InlineData("""_ = Directory.GetFiles("/");""", "NR1002", "Directory.GetFiles")]
    [InlineData("""_ = new FileInfo("a.txt").Length;""", "NR1002", "new FileInfo")]
    [InlineData("""using var stream = new FileStream("a.txt", FileMode.Open);""", "NR1002", "new FileStream")]
    [InlineData("""System.Diagnostics.Process.Start("cmd");""", "NR1003", "Process.Start")]
    [InlineData("""_ = new System.Diagnostics.ProcessStartInfo("cmd");""", "NR1003", "new ProcessStartInfo")]
    [InlineData("""_ = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new System.Reflection.AssemblyName("x"), System.Reflection.Emit.AssemblyBuilderAccess.Run);""", "NR1004", "AssemblyBuilder.DefineDynamicAssembly")]
    [InlineData("""_ = Environment.GetEnvironmentVariable("API_KEY");""", "NR1005", "Environment.GetEnvironmentVariable")]
    [InlineData("""_ = Environment.CurrentDirectory;""", "NR1005", "Environment.CurrentDirectory")]
    [InlineData("""using var socket = new System.Net.WebSockets.ClientWebSocket();""", "NR1001", "new ClientWebSocket")]
    [InlineData("""using var smtp = new System.Net.Mail.SmtpClient("mail.example.com");""", "NR1001", "new SmtpClient")]
    [InlineData("""using var ping = new System.Net.NetworkInformation.Ping();""", "NR1001", "new Ping")]
    [InlineData("""System.IO.Compression.ZipFile.ExtractToDirectory("a.zip", "out");""", "NR1002", "ZipFile.ExtractToDirectory")]
    [InlineData("""using var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("map", 1024);""", "NR1002", "MemoryMappedFile.CreateNew")]
    [InlineData("""using var reader = new StreamReader("secrets.txt");""", "NR1002", "new StreamReader")]
    [InlineData("""using var writer = new StreamWriter("out.txt", append: true);""", "NR1002", "new StreamWriter")]
    [InlineData("""_ = System.Reflection.Assembly.LoadFrom("plugin.dll");""", "NR1004", "Assembly.LoadFrom")]
    [InlineData("""_ = System.Reflection.Assembly.Load(new byte[1]);""", "NR1004", "Assembly.Load")]
    [InlineData("""_ = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath("/tmp/x.dll");""", "NR1004", "AssemblyLoadContext.LoadFromAssemblyPath")]
    [InlineData("""_ = AppDomain.CurrentDomain.GetAssemblies();""", "NR1004", "AppDomain.CurrentDomain")]
    [InlineData("""_ = System.Runtime.InteropServices.NativeLibrary.Load("libc");""", "NR1004", "NativeLibrary.Load")]
    [InlineData("""using var listener = new System.Net.HttpListener();""", "NR1001", "new HttpListener")]
    [InlineData("""using var pipe = new System.IO.Pipes.NamedPipeClientStream("server", "pipe");""", "NR1001", "new NamedPipeClientStream")]
    [InlineData("""_ = System.Xml.Linq.XDocument.Load("secrets.xml");""", "NR1002", "XDocument.Load")]
    [InlineData("""_ = System.Xml.Linq.XElement.Load("https://example.com/a.xml");""", "NR1002", "XElement.Load")]
    [InlineData("""new System.Xml.XmlDocument().Load("secrets.xml");""", "NR1002", "XmlDocument.Load")]
    [InlineData("""new System.Xml.XmlDocument().Save("out.xml");""", "NR1002", "XmlDocument.Save")]
    [InlineData("""using var xml = System.Xml.XmlReader.Create("secrets.xml");""", "NR1002", "XmlReader.Create")]
    [InlineData("""using var xml = new System.Xml.XmlTextReader("secrets.xml");""", "NR1002", "new XmlTextReader")]
    public async Task Analyze_WidgetReachesIO_FailsWithTheRule(string statement, string id, string what)
    {
        var diagnostics = await AnalyzeAsync(WidgetRunning(statement));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == id && diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture).StartsWith($"'{what}'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Analyze_HelperClassInAWidgetAssembly_IsCheckedToo()
    {
        var source = Source("_ = Helper.Read();", extra: """public static class Helper { public static string Read() => File.ReadAllText("a.txt"); }""");

        var diagnostic = Assert.Single(await AnalyzeAsync(source));

        Assert.Equal("NR1002", diagnostic.Id);
    }

    [Fact]
    public async Task Analyze_InstanceMemberOfABannedType_IsReported()
    {
        var source = Source(string.Empty, extra: """public static class Helper { public static Task<string> Get(System.Net.Http.HttpClient client) => client.GetStringAsync("https://example.com"); }""");

        var diagnostic = Assert.Single(await AnalyzeAsync(source));

        Assert.Equal("NR1001", diagnostic.Id);
    }

    [Fact]
    public async Task Analyze_MethodGroupOfABannedType_IsReported()
    {
        var diagnostic = Assert.Single(await AnalyzeAsync(WidgetRunning("""Func<string, string> read = File.ReadAllText; _ = read;""")));

        Assert.Equal("NR1002", diagnostic.Id);
    }

    [Fact]
    public async Task Analyze_AllowedOrLookAlikeNames_ReportNothing()
    {
        var source = Source(
            """
            _ = Environment.NewLine;
            _ = Path.Combine("a", "b");
            using var reader = new StringReader("text");
            _ = File.Name;
            _ = Directory;
            """,
            members: """
            public Upload File { get; } = new();

            public string Directory { get; } = "docs";
            """,
            extra: """public sealed class Upload { public string Name { get; } = "a.txt"; }""");

        Assert.Empty(await AnalyzeAsync(source));
    }

    [Fact]
    public async Task Analyze_NativeImport_FailsWithNR1004()
    {
        var source = Source(
            string.Empty,
            members: """
            [System.Runtime.InteropServices.DllImport("libc")]
            private static extern int getpid();
            """);

        var diagnostic = Assert.Single(await AnalyzeAsync(source));

        Assert.Equal("NR1004", diagnostic.Id);
        Assert.Contains("DllImport getpid", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Analyze_NativeImportOnALocalFunction_FailsWithNR1004()
    {
        var source = Source(
            """
            _ = getpid();

            [System.Runtime.InteropServices.DllImport("libc")]
            static extern int getpid();
            """);

        var diagnostic = Assert.Single(await AnalyzeAsync(source));

        Assert.Equal("NR1004", diagnostic.Id);
        Assert.Contains("DllImport getpid", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Analyze_XmlOverStreamsAndText_ReportsNothing()
    {
        var source = Source(
            """
            using var memory = new MemoryStream();
            _ = System.Xml.Linq.XDocument.Parse("<a/>");
            _ = System.Xml.Linq.XElement.Load(memory);
            using var reader = System.Xml.XmlReader.Create(memory);
            var document = new System.Xml.XmlDocument();
            document.LoadXml("<a/>");
            """);

        Assert.Empty(await AnalyzeAsync(source));
    }

    [Fact]
    public async Task Analyze_StreamsOverStreamsAndOwnAssemblyInfo_ReportNothing()
    {
        var source = Source(
            """
            using var memory = new MemoryStream();
            using var writer = new StreamWriter(memory);
            using var reader = new StreamReader(memory);
            _ = typeof(string).Assembly.GetName().Name;
            """);

        Assert.Empty(await AnalyzeAsync(source));
    }

    [Fact]
    public async Task Analyze_AssemblyWithoutWidgets_ReportsNothing()
    {
        const string source = """
            using System.IO;

            public static class Tooling
            {
                public static string Read() => File.ReadAllText("a.txt");
            }
            """;

        Assert.Empty(await AnalyzeAsync(source));
    }

    [Fact]
    public async Task Analyze_NestedWidget_MakesItAWidgetAssembly()
    {
        const string source = """
            using System.IO;
            using System.Threading;
            using System.Threading.Tasks;
            using NeuRail.Core.Widgets;

            public static class Outer
            {
                [Widget("test.nested", "Nested", "Testing")]
                public sealed class NestedWidget : WidgetBase
                {
                    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
                        Task.FromResult(File.Exists("a.txt"));
                }
            }
            """;

        Assert.Equal("NR1002", Assert.Single(await AnalyzeAsync(source)).Id);
    }

    [Fact]
    public void SupportedDiagnostics_AreErrorsWithAHelpLink()
    {
        var rules = new WidgetIsolationAnalyzer().SupportedDiagnostics;

        Assert.Equal(["NR1001", "NR1002", "NR1003", "NR1004", "NR1005"], rules.Select(rule => rule.Id));
        Assert.All(rules, rule =>
        {
            Assert.Equal(DiagnosticSeverity.Error, rule.DefaultSeverity);
            Assert.True(rule.IsEnabledByDefault);
            Assert.StartsWith("https://github.com/mksonline/NeuRail/", rule.HelpLinkUri, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void BuiltInWidgets_BuildWithTheAnalyzer()
    {
        // NeuRail.Widgets references the analyzer, so it would not have built if a built-in widget broke a rule;
        // this pins that the reference is there.
        var project = File.ReadAllText(Path.Join(RepositoryRoot(), "src", "NeuRail.Widgets", "NeuRail.Widgets.csproj"));

        Assert.Contains("NeuRail.Analyzers.csproj\" OutputItemType=\"Analyzer\"", project, StringComparison.Ordinal);
    }

    private static string WidgetRunning(string statement) => Source(statement);

    private static string Source(string body, string extra = "", string members = "") =>
        Widget.Replace("/*BODY*/", body, StringComparison.Ordinal)
            .Replace("/*MEMBERS*/", members, StringComparison.Ordinal)
            .Replace("/*EXTRA*/", extra, StringComparison.Ordinal);

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest), cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create(
            "SampleWidgets",
            [tree],
            References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "The snippet doesn't compile: " + string.Join("; ", errors));

        return await compilation
            .WithAnalyzers([new WidgetIsolationAnalyzer()], new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, concurrentAnalysis: true, logAnalyzerExecutionTime: false))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }

    private static IEnumerable<MetadataReference> References()
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        return platform
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll")
            .Append(typeof(WidgetBase).Assembly.Location)
            .Select(path => MetadataReference.CreateFromFile(path));
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Join(directory.FullName, "NeuRail.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("NeuRail.slnx wasn't found above the test folder.");
    }
}
