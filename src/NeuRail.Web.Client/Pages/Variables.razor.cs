using NeuRail.Core.References;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The workspace's variables (R1.38, owner decision Q18), laid out like the Projects page: tiles or a list, six to a
/// page, search over name and value (Ctrl+F), Add New, edit and delete. A static variable shows its value and the type
/// inferred from it; a runtime variable has no value until a run sets it. Each tile shows the reference to write in a
/// widget's text, <c>$var:Name</c>. The tiles or list choice is the same preference as the Projects page's (DEC-028).
/// </summary>
public sealed partial class Variables
{
    /// <summary>Variables per page, as on the Projects page.</summary>
    public const int PageSize = Projects.PageSize;

    private const string Subtitle = "Values used in any widget's text as $var:Name: static ones you type here, runtime ones a run sets.";

    /// <summary>The tile colour of a variable: teal (<c>accent-1</c>) for static, orange (<c>accent-2</c>) for runtime.</summary>
    /// <param name="variable">The variable.</param>
    /// <returns>The accent number.</returns>
    public static int AccentOf(VariableDto variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return variable.Kind == VariableKind.Runtime ? 2 : 1;
    }

    /// <summary>The reference to write in a widget's text, such as <c>$var:Audience</c>.</summary>
    /// <param name="variable">The variable.</param>
    /// <returns>The reference.</returns>
    public static string Reference(VariableDto variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return ReferenceSyntax.Variable.Reference(variable.Name);
    }

    private static string KindLabel(VariableDto variable) => variable.Kind == VariableKind.Runtime ? "Runtime" : "Static";

    private static string TypeLabel(VariableDto variable) => variable.Type is { } type ? VariableTypes.Label(type) : "Set by a run";

    private static string ValueText(VariableDto variable) => variable.Value switch
    {
        null => "No value until a run sets it",
        "" => "(empty)",
        var value => value,
    };

    private async Task AddAsync()
    {
        if (await VariableDialog.ShowAsync(Dialogs, "New variable", "Create") is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    private async Task EditAsync(VariableDto variable)
    {
        if (await VariableDialog.ShowAsync(Dialogs, "Edit variable", "Save", variable) is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    // The confirmation names the projects whose saved workflows still refer to the variable (section K).
    private async Task DeleteAsync(VariableDto variable)
    {
        UsageDto? usage = null;
        await RunAsync(async () => usage = await Api.GetVariableUsageAsync(variable.Id, PageToken));
        if (usage is null || !await ReferenceDelete.ConfirmAsync(Dialogs, ReferenceSyntax.Variable, variable.Name, usage.Projects))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.DeleteVariableAsync(variable.Id, PageToken);
            await ReloadAsync();
        });
    }

    /// <inheritdoc />
    protected override Task<VariablePageDto> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        Api.GetVariablesAsync(search, page, PageSize, cancellationToken);
}
