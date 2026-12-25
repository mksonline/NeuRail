using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components;
using NeuRail.Core.Runs;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The question of a widget that asks before it acts (R7.7, DEC-141), on its card and in the Run panel: what it would
/// call, exactly what it would send and whether that may use the network, with <i>Refuse</i> and <i>Allow once</i>.
/// Rendered from the event alone, whatever the widget. The answer covers this one question. The buttons wait a moment,
/// so a second click meant for the last question can't answer this one, and the focus goes to the question, never to a
/// button.
/// </summary>
public sealed partial class ApprovalPrompt : IDisposable
{
    /// <summary>How long the buttons wait after the question shows.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(600);

    private const int MaxLabelLength = 40;

    private readonly CancellationTokenSource _closed = new();
    private ElementReference _box;
    private bool _settled;
    private bool _sending;

    /// <summary>The question.</summary>
    [Parameter, EditorRequired]
    public ApprovalRequested Request { get; set; } = default!;

    /// <summary>The label of the widget that asks.</summary>
    [Parameter, EditorRequired]
    public string WidgetLabel { get; set; } = string.Empty;

    /// <summary>Whether the question takes the keyboard's focus when it shows. Only one of the places that show it does.</summary>
    [Parameter]
    public bool TakesFocus { get; set; }

    /// <summary>The editor's shared state, which takes the answer.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    private string Prefix => (TakesFocus ? "approval-panel-" : "approval-card-") + Request.Id;

    // The label can come from an imported file, so it can't pass for a part of the question.
    private string Label => Visible(WidgetLabel.Length <= MaxLabelLength ? WidgetLabel : WidgetLabel[..MaxLabelLength] + "…");

    private string Count => Request.Inputs.Count == 1 ? "1 input" : string.Create(CultureInfo.InvariantCulture, $"{Request.Inputs.Count} inputs");

    private bool CanAnswer => _settled && !_sending && Session.AnswerApproval is not null;

    private string Effects => (Request.OnlyReads ? "An administrator marked it as only reading." : "It may change something outside this run.")
        + (Request.MayUseNetwork ? " It may use the network." : " It can't use the network.");

    /// <summary>
    /// A text with every character that would not show, or would change the order the rest is read in, written out as
    /// its code: what a person allows must be what they see.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text to show; line breaks and tabs stay as they are.</returns>
    public static string Visible(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder? shown = null;
        for (var index = 0; index < text.Length;)
        {
            var whole = Rune.TryGetRuneAt(text, index, out var rune);
            var length = whole ? rune.Utf16SequenceLength : 1;
            if (!whole || Hidden(rune))
            {
                shown ??= new StringBuilder(text, 0, index, text.Length + 16);
                shown.Append(CultureInfo.InvariantCulture, $"⟨U+{(whole ? rune.Value : text[index]):X4}⟩");
            }
            else
            {
                shown?.Append(text, index, length);
            }

            index += length;
        }

        return shown?.ToString() ?? text;
    }

    // Also the few letters and marks that draw nothing (Hangul fillers, variation selectors, the Braille blank).
    private static bool Hidden(Rune rune) => rune.Value is not ('\n' or '\t' or ' ')
        && (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.SpaceSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate
            || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF));

    private static string SizeOf(string value)
    {
        var lines = value.Count(character => character == '\n') + 1;
        var size = value.Length switch
        {
            0 => "empty",
            1 => "1 character",
            var length => string.Create(CultureInfo.InvariantCulture, $"{length:N0} characters"),
        };
        return lines == 1 ? size : string.Create(CultureInfo.InvariantCulture, $"{size}, {lines:N0} lines");
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        if (TakesFocus)
        {
            try
            {
                await _box.FocusAsync();
            }
            catch (InvalidOperationException)
            {
                // Not attached to a browser (prerendering or tests): nothing to focus.
            }
        }

        try
        {
            await Task.Delay(Settle, _closed.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _settled = true;
        StateHasChanged();
    }

    // One answer per question; the buttons come back only when it wasn't taken.
    private async Task AnswerAsync(bool allow)
    {
        if (!CanAnswer)
        {
            return;
        }

        _sending = true;
        var taken = false;
        try
        {
            taken = await Session.AnswerApproval!(Request, allow);
        }
        finally
        {
            _sending = taken;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
    }
}
