using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <content>The steps Undo and Redo walk: each keeps the text, its format and the picture as they were.</content>
public sealed partial class OntologyEditorModel
{
    /// <summary>How many steps can be taken back.</summary>
    public const int MaxSteps = 50;

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private bool _typing;

    /// <summary>The picture: where things are and their colours. It is no part of the ontology, so it never makes it unsaved.</summary>
    public OntologyLayout Layout { get; private set; } = OntologyLayout.Empty;

    /// <summary>Whether there is a step to take back.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>What Undo takes back, such as "Undo reset" or "Undo: Rename CustMstr to Customer".</summary>
    public string UndoLabel => $"Undo{(CanUndo ? _undo[^1].What : string.Empty)}";

    /// <summary>Whether there is a step to do again.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>What Redo does again.</summary>
    public string RedoLabel => $"Redo{(CanRedo ? _redo[^1].What : string.Empty)}";

    /// <summary>The step Undo would take back, to tell whether it is still the same one; <see langword="null"/> when there is none.</summary>
    public object? LastStep => CanUndo ? _undo[^1] : null;

    /// <summary>Changes the picture only, as a step.</summary>
    /// <param name="layout">The new picture.</param>
    /// <param name="what">What it does, such as "Move Employee".</param>
    public void Place(OntologyLayout layout, string what)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Remember($": {what}");
        Layout = layout;
    }

    /// <summary>Ends a run of typing, so what is typed next is a step of its own; the text field calls it when it loses the focus.</summary>
    public void EndTyping() => _typing = false;

    /// <summary>Takes back the last step.</summary>
    public void Undo() => Walk(_undo, _redo);

    /// <summary>Does the last step that was taken back again.</summary>
    public void Redo() => Walk(_redo, _undo);

    /// <summary>Takes the places the graph gave to things nobody has placed. This is no step.</summary>
    /// <param name="layout">The picture with a place for every thing.</param>
    public void Settle(OntologyLayout layout) => Layout = layout;

    // The one thing whose name changed, if that is what the edit did to the things.
    private static (string From, string To)? Renamed(OntologyDocument before, OntologyDocument after)
    {
        if (before.Classes.Count != after.Classes.Count)
        {
            return null;
        }

        var changed = before.Classes.Keys.Zip(after.Classes.Keys).Where(pair => pair.First != pair.Second).Take(2).ToList();
        return changed is [var (from, to)] && !after.Classes.ContainsKey(from) && !before.Classes.ContainsKey(to) ? (from, to) : null;
    }

    private void Remember(string what)
    {
        _typing = false;
        _redo.Clear();
        _undo.Add(new Step(what, Text, Format, Layout, LastReset));
        if (_undo.Count > MaxSteps)
        {
            _undo.RemoveAt(0);
        }
    }

    private void Forget()
    {
        _typing = false;
        _undo.Clear();
        _redo.Clear();
    }

    private void Walk(List<Step> from, List<Step> to)
    {
        _typing = false;
        if (from.Count == 0)
        {
            return;
        }

        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(new Step(step.What, Text, Format, Layout, LastReset));
        (Layout, LastReset) = (step.Layout, step.Reset);
        if (step.Text != Text || step.Format != Format)
        {
            Set(step.Text, step.Format);
        }
    }

    // What a step does, and how things were on the other side of it.
    private sealed record Step(string What, string Text, OntologyFormat Format, OntologyLayout Layout, string? Reset);
}
