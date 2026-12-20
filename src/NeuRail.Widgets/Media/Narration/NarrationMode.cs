namespace NeuRail.Widgets.Media.Narration;

/// <summary>How closely the narration follows its input (spec "Audio Narration widget": mode).</summary>
public enum NarrationMode
{
    /// <summary>Reads the text almost word for word; from a deck, the speaker notes exactly.</summary>
    AsWritten,

    /// <summary>Turns the text into natural speech; from a deck, adds an introduction and links between slides.</summary>
    Narrated,

    /// <summary>A shorter spoken overview, sized to the target length.</summary>
    Summary,
}
