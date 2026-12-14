using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace NeuRail.Analyzers;

/// <summary>
/// Fails the build of a widget assembly that reaches I/O directly (R1.57, DEC-052). An assembly is a widget assembly
/// when it defines a class that derives from <c>NeuRail.Core.Widgets.WidgetBase</c>; in it, every use of the network,
/// file system, process, reflection emit and environment APIs is an error, wherever it is, because a helper class runs
/// with the widget's rights. Widgets use the brokered services of <c>IWidgetContext</c> instead. The check works on
/// symbols, not text, so a property named <c>File</c> is fine.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WidgetIsolationAnalyzer : DiagnosticAnalyzer
{
    private const string Category = "NeuRail.Widgets";
    private const string HelpLink = "https://github.com/mksonline/NeuRail/blob/main/docs/WIDGET_GUIDE.md#what-a-widget-may-not-do";
    private const string WidgetBaseName = "NeuRail.Core.Widgets.WidgetBase";

    /// <summary>NR1001: a widget calls the network directly.</summary>
    public static readonly DiagnosticDescriptor Network = Rule(
        "NR1001",
        "Widgets don't call the network directly",
        "'{0}' calls the network directly; a widget sends HTTP requests through IWidgetContext, which applies the outbound rules");

    /// <summary>NR1002: a widget reads or writes files directly.</summary>
    public static readonly DiagnosticDescriptor FileSystem = Rule(
        "NR1002",
        "Widgets don't read or write files directly",
        "'{0}' reads or writes files directly; a widget uses the project's files and document stores through IWidgetContext");

    /// <summary>NR1003: a widget starts or inspects processes.</summary>
    public static readonly DiagnosticDescriptor Processes = Rule(
        "NR1003",
        "Widgets don't start processes",
        "'{0}' starts or inspects processes; a widget runs a tool from the Tools page through IWidgetContext");

    /// <summary>NR1004: a widget emits code at run time.</summary>
    public static readonly DiagnosticDescriptor ReflectionEmit = Rule(
        "NR1004",
        "Widgets don't emit code",
        "'{0}' emits code at run time, which would get around these checks; a widget's behaviour is the code it was built with");

    /// <summary>NR1005: a widget reads or changes the process environment.</summary>
    public static readonly DiagnosticDescriptor EnvironmentAccess = Rule(
        "NR1005",
        "Widgets don't read the environment",
        "'{0}' reads or changes the server's environment, which can hold secrets; a widget gets settings from its properties, $var: and $api: references");

    // Banned types by metadata name. Namespaces are banned whole below.
    private static readonly (string Type, DiagnosticDescriptor Rule)[] BannedTypes =
    [
        ("System.Net.Http.HttpClient", Network),
        ("System.Net.Http.HttpMessageInvoker", Network),
        ("System.Net.Http.HttpClientHandler", Network),
        ("System.Net.Http.SocketsHttpHandler", Network),
        ("System.Net.WebClient", Network),
        ("System.Net.WebRequest", Network),
        ("System.Net.HttpWebRequest", Network),
        ("System.Net.Dns", Network),
        ("System.IO.File", FileSystem),
        ("System.IO.FileInfo", FileSystem),
        ("System.IO.Directory", FileSystem),
        ("System.IO.DirectoryInfo", FileSystem),
        ("System.IO.FileSystemInfo", FileSystem),
        ("System.IO.FileStream", FileSystem),
        ("System.IO.DriveInfo", FileSystem),
        ("System.IO.FileSystemWatcher", FileSystem),
        ("System.Diagnostics.Process", Processes),
        ("System.Diagnostics.ProcessStartInfo", Processes),
        ("System.Environment", EnvironmentAccess),
    ];

    private static readonly (string Namespace, DiagnosticDescriptor Rule)[] BannedNamespaces =
    [
        ("System.Net.Sockets", Network),
        ("System.Reflection.Emit", ReflectionEmit),
    ];

    // Members of banned types that are harmless.
    private static readonly HashSet<string> AllowedMembers = ["System.Environment.NewLine"];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Network, FileSystem, Processes, ReflectionEmit, EnvironmentAccess];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext start)
    {
        var widgetBase = start.Compilation.GetTypeByMetadataName(WidgetBaseName);
        if (widgetBase is null || !DefinesWidget(start.Compilation.Assembly.GlobalNamespace, widgetBase))
        {
            return;
        }

        var banned = new Dictionary<ITypeSymbol, DiagnosticDescriptor>(SymbolEqualityComparer.Default);
        foreach (var (name, rule) in BannedTypes)
        {
            if (start.Compilation.GetTypeByMetadataName(name) is { } type)
            {
                banned[type] = rule;
            }
        }

        start.RegisterOperationAction(
            operation => Check(operation, banned),
            OperationKind.Invocation,
            OperationKind.ObjectCreation,
            OperationKind.PropertyReference,
            OperationKind.FieldReference,
            OperationKind.EventReference,
            OperationKind.MethodReference);
    }

    private static void Check(OperationAnalysisContext context, Dictionary<ITypeSymbol, DiagnosticDescriptor> banned)
    {
        ISymbol? member = context.Operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IObjectCreationOperation creation => creation.Constructor,
            IMemberReferenceOperation reference => reference.Member,
            _ => null,
        };
        if (member?.ContainingType is not { } type)
        {
            return;
        }

        if (RuleFor(type.OriginalDefinition, banned) is not { } rule
            || AllowedMembers.Contains(type.ToDisplayString() + "." + member.Name))
        {
            return;
        }

        var display = context.Operation is IObjectCreationOperation ? "new " + type.Name : type.Name + "." + member.Name;
        context.ReportDiagnostic(Diagnostic.Create(rule, context.Operation.Syntax.GetLocation(), display));
    }

    private static DiagnosticDescriptor? RuleFor(ITypeSymbol type, Dictionary<ITypeSymbol, DiagnosticDescriptor> banned)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (banned.TryGetValue(current, out var rule))
            {
                return rule;
            }
        }

        var space = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        foreach (var (name, rule) in BannedNamespaces)
        {
            if (space == name || space.StartsWith(name + ".", System.StringComparison.Ordinal))
            {
                return rule;
            }
        }

        return null;
    }

    private static bool DefinesWidget(INamespaceSymbol space, INamedTypeSymbol widgetBase)
    {
        foreach (var member in space.GetMembers())
        {
            if (member is INamespaceSymbol inner ? DefinesWidget(inner, widgetBase) : member is INamedTypeSymbol type && IsWidget(type, widgetBase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWidget(INamedTypeSymbol type, INamedTypeSymbol widgetBase)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, widgetBase))
            {
                return true;
            }
        }

        foreach (var nested in type.GetTypeMembers())
        {
            if (IsWidget(nested, widgetBase))
            {
                return true;
            }
        }

        return false;
    }

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLink);
}
