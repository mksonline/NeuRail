using System.Reflection;
using System.Xml.Linq;

namespace Flowchemy.Core.Tests.Architecture;

/// <summary>
/// The dependency rules of <c>docs/ARCHITECTURE.md</c> §2, checked on the compiled assemblies (DEC-018). Each
/// milestone that adds a project adds its row here.
/// </summary>
public sealed class DependencyRulesTests
{
    private static readonly Dictionary<string, Func<string, bool>> AllowedReferences = new(StringComparer.Ordinal)
    {
        // Core stays WASM-safe: the BCL and Microsoft.Extensions abstractions only; no ASP.NET Core, EF Core, UI or provider SDKs.
        ["Flowchemy.Core"] = name => IsBaseClassLibrary(name) || IsExtensionsAbstraction(name),

        // The engine builds on Core alone: no widgets, ASP.NET Core, EF Core, UI or provider SDKs.
        ["Flowchemy.Engine"] = name => IsBaseClassLibrary(name) || name == "Flowchemy.Core" || IsExtensionsAbstraction(name),

        // Built-in widgets build on Core alone: never the engine, infrastructure, ASP.NET Core, EF Core or UI.
        ["Flowchemy.Widgets"] = name => IsBaseClassLibrary(name) || name == "Flowchemy.Core" || IsExtensionsAbstraction(name),

        // Infrastructure: Core, EF Core with SQLite, Identity stores, Data Protection and provider SDKs; never the web host or UI.
        ["Flowchemy.Infrastructure"] = name =>
            IsBaseClassLibrary(name)
            || name == "Flowchemy.Core"
            || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal)
            || name is "OllamaSharp" or "OpenAI" or "System.ClientModel"
            || name is "UglyToad.PdfPig" || name.StartsWith("UglyToad.PdfPig.", StringComparison.Ordinal)
            || name.StartsWith("DocumentFormat.OpenXml", StringComparison.Ordinal) || name == "System.IO.Packaging"
            || name == "Microsoft.Win32.Primitives",

        // The WebAssembly client runs in the browser: Core, Blazor and MudBlazor only; never the server, EF Core, Identity,
        // Data Protection or provider SDKs, so nothing secret or server-only can reach the browser.
        ["Flowchemy.Web.Client"] = name =>
            IsBaseClassLibrary(name)
            || name == "Flowchemy.Core"
            || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.Components", StringComparison.Ordinal)
            || name is "Microsoft.AspNetCore.Authorization" or "Microsoft.JSInterop" or "MudBlazor",

        // The test kit builds on Core (and Engine, once it needs it) and may use Microsoft.Extensions implementations.
        ["Flowchemy.TestKit"] = name =>
            IsBaseClassLibrary(name) || name == "Flowchemy.Core" || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal),
    };

    public static TheoryData<string> Projects => new(AllowedReferences.Keys);

    // Web is the composition root, so it may reference every project and has no row, but its public classes follow
    // the sealed rule like everyone else's.
    public static TheoryData<string> SealedRuleProjects => new([.. AllowedReferences.Keys, "Flowchemy.Web"]);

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
        var references = XDocument.Load(ProjectFile(project)).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(((string?)reference.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
            .ToList();

        Assert.DoesNotContain(references, name => !AllowedReferences[project](name));
    }

    [Theory]
    [InlineData("Flowchemy.Core", "Microsoft.AspNetCore.Http")]
    [InlineData("Flowchemy.Core", "Microsoft.EntityFrameworkCore")]
    [InlineData("Flowchemy.Core", "MudBlazor")]
    [InlineData("Flowchemy.Core", "OllamaSharp")]
    [InlineData("Flowchemy.Core", "Microsoft.Extensions.AI.OpenAI")]
    [InlineData("Flowchemy.Core", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("Flowchemy.Engine", "Flowchemy.Widgets")]
    [InlineData("Flowchemy.Engine", "Microsoft.AspNetCore.Http")]
    [InlineData("Flowchemy.Engine", "Microsoft.EntityFrameworkCore")]
    [InlineData("Flowchemy.Engine", "MudBlazor")]
    [InlineData("Flowchemy.Engine", "OllamaSharp")]
    [InlineData("Flowchemy.Widgets", "Flowchemy.Engine")]
    [InlineData("Flowchemy.Widgets", "Flowchemy.Infrastructure")]
    [InlineData("Flowchemy.Widgets", "Microsoft.AspNetCore.Http")]
    [InlineData("Flowchemy.Widgets", "Microsoft.EntityFrameworkCore")]
    [InlineData("Flowchemy.Infrastructure", "Flowchemy.Web")]
    [InlineData("Flowchemy.Infrastructure", "Flowchemy.Web.Client")]
    [InlineData("Flowchemy.Infrastructure", "Flowchemy.Engine")]
    [InlineData("Flowchemy.Infrastructure", "Microsoft.AspNetCore.Http")]
    [InlineData("Flowchemy.Infrastructure", "MudBlazor")]
    [InlineData("Flowchemy.Web.Client", "Flowchemy.Web")]
    [InlineData("Flowchemy.Web.Client", "Flowchemy.Engine")]
    [InlineData("Flowchemy.Web.Client", "Flowchemy.Widgets")]
    [InlineData("Flowchemy.Web.Client", "Flowchemy.Infrastructure")]
    [InlineData("Flowchemy.Web.Client", "Microsoft.AspNetCore.Http")]
    [InlineData("Flowchemy.Web.Client", "Microsoft.AspNetCore.Identity.EntityFrameworkCore")]
    [InlineData("Flowchemy.Web.Client", "Microsoft.AspNetCore.DataProtection")]
    [InlineData("Flowchemy.Web.Client", "Microsoft.EntityFrameworkCore")]
    [InlineData("Flowchemy.Web.Client", "OllamaSharp")]
    [InlineData("Flowchemy.Web.Client", "OpenAI")]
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
            if (File.Exists(Path.Join(directory.FullName, "Flowchemy.slnx")))
            {
                return new[] { "src", "tests" }
                    .Select(folder => Path.Join(directory.FullName, folder, project, project + ".csproj"))
                    .Single(File.Exists);
            }
        }

        throw new InvalidOperationException("Flowchemy.slnx wasn't found above the test output folder.");
    }

    private static bool IsBaseClassLibrary(string name) =>
        name is "netstandard" or "mscorlib" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal);

    private static bool IsExtensionsAbstraction(string name) =>
        name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) && name.EndsWith(".Abstractions", StringComparison.Ordinal);
}
