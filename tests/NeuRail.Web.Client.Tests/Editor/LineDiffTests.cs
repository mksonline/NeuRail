using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The line diff behind the Artifacts tab's versions (DEC-093): kept, removed and added lines, in order.</summary>
public sealed class LineDiffTests
{
    [Fact]
    public void Compare_ChangedLine_IsRemovedThenAdded()
    {
        var diff = LineDiff.Compare("a\nb\nc", "a\nB\nc")!;

        Assert.Equal(
            [new DiffLine(DiffKind.Same, "a"), new DiffLine(DiffKind.Removed, "b"), new DiffLine(DiffKind.Added, "B"), new DiffLine(DiffKind.Same, "c")],
            diff);
    }

    [Fact]
    public void Compare_LinesAddedAndRemovedAtTheEnds_AreKept()
    {
        var diff = LineDiff.Compare("x\na\nb", "a\nb\ny\nz")!;

        Assert.Equal(
            [(DiffKind.Removed, "x"), (DiffKind.Same, "a"), (DiffKind.Same, "b"), (DiffKind.Added, "y"), (DiffKind.Added, "z")],
            diff.Select(line => (line.Kind, line.Text)));
    }

    [Fact]
    public void Compare_InsertionInTheMiddle_IsAdded() =>
        Assert.Equal(
            [(DiffKind.Same, "a"), (DiffKind.Added, "new"), (DiffKind.Same, "b")],
            LineDiff.Compare("a\r\nb", "a\nnew\nb")!.Select(line => (line.Kind, line.Text)));

    [Fact]
    public void Compare_EverythingRemoved_ListsTheOldLines() =>
        Assert.Equal([DiffKind.Removed, DiffKind.Removed, DiffKind.Added], LineDiff.Compare("a\nb", string.Empty)!.Select(line => line.Kind));

    [Fact]
    public void Compare_TooManyLines_IsRefused()
    {
        var large = string.Join('\n', Enumerable.Range(0, LineDiff.MaxLines + 1));

        Assert.Null(LineDiff.Compare(large, "a"));
        Assert.Null(LineDiff.Compare("a", large));
    }
}
