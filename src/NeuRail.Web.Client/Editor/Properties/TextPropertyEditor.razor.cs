using NeuRail.Core.Widgets;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// A text property, on one line or several (R1.18), with the reference picker for <c>$var:</c> names, and for
/// <c>$api:</c> names in fields that send their value to a server (R1.50); a long text opens a larger editor (R1.27).
/// </summary>
public sealed partial class TextPropertyEditor
{
    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    private bool Multiline => Property.Editor is Editors.MultilineText or Editors.Query;

    private IReadOnlyList<ReferenceGroup> Groups => ReferenceGroup.ForText(Session.Names, Property.SendsToServer);

    private void InsertAsync(string reference) => SetText(ReferenceGroup.Append(Text, reference));

    private async Task ExpandAsync()
    {
        if (await TextEditDialog.ShowAsync(Dialogs, $"{Node.DisplayName}: {Property.Label}", Text) is { } text)
        {
            SetText(text);
        }
    }
}
