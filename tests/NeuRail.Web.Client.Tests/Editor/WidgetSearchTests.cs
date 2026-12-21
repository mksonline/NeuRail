using NeuRail.Core.Descriptors;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The widget search of the panel and the link-drop picker (R4.19): every word must match; name, then keyword, then category, then description.</summary>
public sealed class WidgetSearchTests
{
    private static readonly WidgetDescriptor[] Widgets =
    [
        Widget("Calculate", "Numbers", "Matches tables and adds columns from formulas, like a spreadsheet.", "formula", "join"),
        Widget("Spreadsheet Writer", "Outputs", "Makes an Excel workbook or a CSV file of tables.", "excel", "xlsx", "csv"),
        Widget("Data Table", "Data", "Reads rows from a database or a CSV file.", "sql", "database", "sql server"),
        Widget("Chat", "Models", "Answers questions from the knowledge linked to it.", "ai", "llm"),
        Widget("LLM Chat", "Models", "Sends a prompt to a chat model and returns the reply.", "ai", "llm"),
        Widget("Text Output", "Outputs", "Shows the text again as a result. It said so.", "result"),
        Widget("Models Guide", "Docs", null),
    ];

    private static WidgetDescriptor Widget(string name, string category, string? description, params string[] keywords) => new()
    {
        TypeId = "test." + name.Replace(' ', '-').ToUpperInvariant(),
        Name = name,
        Category = category,
        Description = description,
        Keywords = keywords,
        Version = 1,
        Inputs = [],
        Outputs = [],
        Properties = [],
    };

    private static string[] Find(string? query) => [.. WidgetSearch.Find(Widgets, query).Select(widget => widget.Name)];

    [Fact]
    public void Find_Spreadsheet_PutsTheNameMatchBeforeTheDescriptionMatch()
    {
        Assert.Equal(["Spreadsheet Writer", "Calculate"], Find("spreadsheet"));
    }

    [Fact]
    public void Find_Sql_FindsDataTableByItsKeyword()
    {
        Assert.Equal(["Data Table"], Find("sql"));
        Assert.Equal(["Data Table"], Find("server"));
    }

    [Fact]
    public void Find_Ai_FindsTheModelWidgetsAndNotWordsThatOnlyHoldIt()
    {
        // "again" and "said" hold "ai" but don't start with it.
        Assert.Equal(["Chat", "LLM Chat"], Find("ai"));
    }

    [Fact]
    public void Find_Ranks_NameThenKeywordThenCategoryThenDescription()
    {
        // "models": a name (Models Guide), then a category (Chat, LLM Chat by name).
        Assert.Equal(["Models Guide", "Chat", "LLM Chat"], Find("models"));

        // "csv": a keyword (Spreadsheet Writer) before a description (Data Table).
        Assert.Equal(["Spreadsheet Writer", "Data Table"], Find("csv"));

        // "result": a keyword of Text Output, which the description would also match.
        Assert.Equal(["Text Output"], Find("result"));
    }

    [Fact]
    public void Find_PartOfAName_MatchesAfterAWordStart()
    {
        // "put" is inside Output; "out" starts it.
        Assert.Equal(["Text Output"], Find("put"));
        Assert.Equal(0, WidgetSearch.Rank(Widgets[5], ["out"]));
        Assert.Equal(1, WidgetSearch.Rank(Widgets[5], ["put"]));
    }

    [Fact]
    public void Find_SeveralWords_EachMustMatch()
    {
        Assert.Equal(["LLM Chat"], Find("chat prompt"));
        Assert.Equal(["LLM Chat", "Chat"], Find("  LLM,  chat "));
        Assert.Empty(Find("chat spreadsheet"));
    }

    [Fact]
    public void Find_NoQuery_KeepsEveryWidgetByName()
    {
        Assert.Equal(Widgets.Select(widget => widget.Name).Order(StringComparer.CurrentCultureIgnoreCase), Find(null));
        Assert.Equal(7, Find("   ").Length);
    }

    [Fact]
    public void Find_IgnoresCase()
    {
        Assert.Equal(["Data Table"], Find("SQL"));
    }

    [Fact]
    public void FindAndRank_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => WidgetSearch.Find(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => WidgetSearch.Rank(null!, []));
        Assert.Throws<ArgumentNullException>(() => WidgetSearch.Rank(Widgets[0], null!));
    }
}
