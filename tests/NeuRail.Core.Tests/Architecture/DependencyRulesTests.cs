using System.Reflection;
using System.Xml.Linq;

namespace NeuRail.Core.Tests.Architecture;

/// <summary>
/// The dependency rules of <c>docs/ARCHITECTURE.md</c> §2, checked on the compiled assemblies (DEC-018). Each
/// milestone that adds a project adds its row here.
/// </summary>
public sealed class DependencyRulesTests
{
    private static readonly Dictionary<string, Func<string, bool>> AllowedReferences = new(StringComparer.Ordinal)
    {
        // Core stays WASM-safe: the BCL, Microsoft.Extensions abstractions and YamlDotNet (the ontology serializer reads its
        // parser events only, DEC-069); no ASP.NET Core, EF Core, UI or provider SDKs.
        ["NeuRail.Core"] = name => IsBaseClassLibrary(name) || IsExtensionsAbstraction(name) || name == "YamlDotNet",

        // The engine builds on Core alone: no widgets, ASP.NET Core, EF Core, UI or provider SDKs.
        ["NeuRail.Engine"] = name => IsBaseClassLibrary(name) || name == "NeuRail.Core" || IsExtensionsAbstraction(name),

        // Built-in widgets build on Core alone: never the engine, infrastructure, ASP.NET Core, EF Core or UI.
        ["NeuRail.Widgets"] = name => IsBaseClassLibrary(name) || name == "NeuRail.Core" || IsExtensionsAbstraction(name),

        // Infrastructure: Core, EF Core with SQLite, SQL Server's client (Data Table, DEC-071) and T-SQL parser (QueryGuard, DEC-075), Identity stores, Data Protection
        // and provider SDKs; never the web host or UI.
        ["NeuRail.Infrastructure"] = name =>
            IsBaseClassLibrary(name)
            || name == "NeuRail.Core"
            || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal)
            || name == "SQLitePCLRaw.core" // sqlite3_limit and sqlite3_interrupt for Data Table (DEC-071); already shipped with EF Core SQLite
            || name is "Microsoft.Data.SqlClient" or "Microsoft.Data.SqlClient.Extensions.Abstractions" // the latter holds SqlAuthenticationMethod (DEC-071)
            || name == "Microsoft.SqlServer.TransactSql.ScriptDom" // QueryGuard's SQL Server dialect (DEC-075, C1: server only)
            || name.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal)
            || name is "OllamaSharp" or "OpenAI" or "System.ClientModel"
            || name is "UglyToad.PdfPig" || name.StartsWith("UglyToad.PdfPig.", StringComparison.Ordinal)
            || name == "SkiaSharp" // Doodle Video's frames and letters (DEC-099, owner-approved in M13.4)
            || name.StartsWith("DocumentFormat.OpenXml", StringComparison.Ordinal) || name == "System.IO.Packaging"
            || name == "Microsoft.Win32.Primitives",

        // The WebAssembly client runs in the browser: Core, Blazor and MudBlazor only; never the server, EF Core, Identity,
        // Data Protection or provider SDKs, so nothing secret or server-only can reach the browser.
        ["NeuRail.Web.Client"] = name =>
            IsBaseClassLibrary(name)
            || name == "NeuRail.Core"
            || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.Components", StringComparison.Ordinal)
            || name is "Microsoft.AspNetCore.Authorization" or "Microsoft.JSInterop" or "MudBlazor",

        // The test kit builds on Core (and Engine, once it needs it) and may use Microsoft.Extensions implementations.
        ["NeuRail.TestKit"] = name =>
            IsBaseClassLibrary(name) || name == "NeuRail.Core" || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal),
    };

    public static TheoryData<string> Projects => new(AllowedReferences.Keys);

    // Web is the composition root, so it may reference every project and has no row, but its public classes follow
    // the sealed rule like everyone else's.
    public static TheoryData<string> SealedRuleProjects => new([.. AllowedReferences.Keys, "NeuRail.Web"]);

    [Theory]
    [MemberData(nameof(Projects))]
    public void Project_References_OnlyWhatTheRulesAllow(string project)
    {
        var references = Assembly.Load(project).GetReferencedAssemblies().Select(reference => reference.Name!).ToList();

        Assert.NotEmpty(references);
        Assert.DoesNotContain(references, name => !AllowedReferences[project](name));
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void ProjectFile_References_OnlyWhatTheRulesAllow(string project)
    {
        // The compiler drops references a project doesn't use yet, so the project file is checked as well: a reference
        // that is allowed by neither rule would otherwise pass until its first use.
        // A reference that only loads an analyzer into the compiler (OutputItemType="Analyzer",
        // ReferenceOutputAssembly="false") isn't a dependency of the built assembly; only the widget analyzer may be one.
        var all = XDocument.Load(ProjectFile(project)).Descendants("ProjectReference").ToList();
        var analyzers = all.Where(IsAnalyzerOnly).Select(ReferencedProject).ToList();
        var references = all.Where(reference => !IsAnalyzerOnly(reference)).Select(ReferencedProject).ToList();

        Assert.DoesNotContain(references, name => !AllowedReferences[project](name));
        Assert.All(analyzers, name => Assert.Equal("NeuRail.Analyzers", name));
    }

    private static string ReferencedProject(XElement reference) =>
        Path.GetFileNameWithoutExtension(((string?)reference.Attribute("Include") ?? string.Empty).Replace('\\', '/'));

    private static bool IsAnalyzerOnly(XElement reference) =>
        string.Equals((string?)reference.Attribute("OutputItemType"), "Analyzer", StringComparison.Ordinal)
        && string.Equals((string?)reference.Attribute("ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("NeuRail.Core", "Microsoft.AspNetCore.Http")]
    [InlineData("NeuRail.Core", "Microsoft.EntityFrameworkCore")]
    [InlineData("NeuRail.Core", "MudBlazor")]
    [InlineData("NeuRail.Core", "OllamaSharp")]
    [InlineData("NeuRail.Core", "Microsoft.Extensions.AI.OpenAI")]
    [InlineData("NeuRail.Core", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("NeuRail.Engine", "NeuRail.Widgets")]
    [InlineData("NeuRail.Engine", "Microsoft.AspNetCore.Http")]
    [InlineData("NeuRail.Engine", "Microsoft.EntityFrameworkCore")]
    [InlineData("NeuRail.Engine", "MudBlazor")]
    [InlineData("NeuRail.Engine", "OllamaSharp")]
    [InlineData("NeuRail.Widgets", "NeuRail.Engine")]
    [InlineData("NeuRail.Widgets", "NeuRail.Infrastructure")]
    [InlineData("NeuRail.Widgets", "Microsoft.AspNetCore.Http")]
    [InlineData("NeuRail.Widgets", "Microsoft.EntityFrameworkCore")]
    [InlineData("NeuRail.Infrastructure", "NeuRail.Web")]
    [InlineData("NeuRail.Infrastructure", "NeuRail.Web.Client")]
    [InlineData("NeuRail.Infrastructure", "NeuRail.Engine")]
    [InlineData("NeuRail.Infrastructure", "Microsoft.AspNetCore.Http")]
    [InlineData("NeuRail.Infrastructure", "MudBlazor")]
    [InlineData("NeuRail.Web.Client", "NeuRail.Web")]
    [InlineData("NeuRail.Web.Client", "NeuRail.Engine")]
    [InlineData("NeuRail.Web.Client", "NeuRail.Widgets")]
    [InlineData("NeuRail.Web.Client", "NeuRail.Infrastructure")]
    [InlineData("NeuRail.Web.Client", "Microsoft.AspNetCore.Http")]
    [InlineData("NeuRail.Web.Client", "Microsoft.AspNetCore.Identity.EntityFrameworkCore")]
    [InlineData("NeuRail.Web.Client", "Microsoft.AspNetCore.DataProtection")]
    [InlineData("NeuRail.Web.Client", "Microsoft.EntityFrameworkCore")]
    [InlineData("NeuRail.Web.Client", "OllamaSharp")]
    [InlineData("NeuRail.Web.Client", "OpenAI")]
    public void Rule_HigherLayerServerUiAndProviderAssemblies_AreRefused(string project, string assembly)
    {
        Assert.False(AllowedReferences[project](assembly));
    }

    [Theory]
    [MemberData(nameof(SealedRuleProjects))]
    public void PublicClasses_AreSealedAbstractOrStatic(string project)
    {
        // EF Core migrations are generated public and unsealed by dotnet-ef, and Razor generates components without a
        // code-behind file and _Imports as public unsealed partial classes, so they are exempt. Code-behind classes
        // are written "public sealed partial" by convention (docs/CONVENTIONS.md), which this test can't tell apart.
        var open = Assembly.Load(project).GetExportedTypes()
            .Where(type => type.IsClass && !type.IsSealed && !type.IsAbstract)
            .Where(type => type.Namespace?.EndsWith(".Migrations", StringComparison.Ordinal) != true)
            .Where(type => type.Name != "_Imports")
            .Where(type => !type.GetInterfaces().Any(contract => contract.FullName == "Microsoft.AspNetCore.Components.IComponent"))
            .Select(type => type.FullName);

        Assert.Empty(open);
    }

    private static string ProjectFile(string project)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Join(directory.FullName, "NeuRail.slnx")))
            {
                return new[] { "src", "tests" }
                    .Select(folder => Path.Join(directory.FullName, folder, project, project + ".csproj"))
                    .Single(File.Exists);
            }
        }

        throw new InvalidOperationException("NeuRail.slnx wasn't found above the test output folder.");
    }

    private static bool IsBaseClassLibrary(string name) =>
        name is "netstandard" or "mscorlib" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal);

    private static bool IsExtensionsAbstraction(string name) =>
        name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) && name.EndsWith(".Abstractions", StringComparison.Ordinal);
}
