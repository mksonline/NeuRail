using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// The live check (R4.12): a moment after an edit, never a stale answer, never during a run, never for a moved card, and
/// far below Check's rate limit while typing.
/// </summary>
public sealed class LiveCheckTests
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private readonly EditorSession _session;
    private readonly ManualTime _time = new();
    private readonly List<(TimeSpan Wait, TaskCompletionSource Done)> _waits = [];
    private readonly List<TaskCompletionSource<CheckResultDto>> _answers = [];
    private readonly LiveCheck _check;
    private readonly EditorNode _node;

    public LiveCheckTests()
    {
        _node = _model.AddNode("flowchemy.llm-chat", 0, 0);
        _session = new EditorSession(_model, Guid.NewGuid());
        _check = new LiveCheck(_session, Ask, LiveCheckSettings.Default, _time, Wait);
    }

    [Fact]
    public async Task Edit_AfterTheQuietMoment_PutsTheServersIssueOnTheWidget()
    {
        _model.SetProperty(_node.Id, "model", JsonValue.Create("echo"));
        Assert.Equal(LiveCheckSettings.Default.Quiet, _waits[^1].Wait);
        Assert.Empty(_answers);

        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result(_node.Id, "credential"));
        await _check.Current;

        var issue = Assert.Single(_session.IssuesOf(_node, "credential"), item => item.Code == IssueCodes.CredentialNotFound);
        Assert.Equal("Pick another.", issue.Recommendation);
        Assert.Equal(1, _check.Sent);
    }

    [Fact]
    public async Task Edit_WhileAnAnswerIsOnItsWay_DropsTheStaleAnswer()
    {
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        var stale = _answers[^1];
        var first = _check.Current;

        _model.SetProperty(_node.Id, "model", JsonValue.Create("ab"));
        stale.SetResult(Result(_node.Id, "credential"));
        await first;

        Assert.Null(_session.Check);
    }

    [Fact]
    public async Task Edits_InARow_SendOneCheckForTheLast()
    {
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        var first = _waits[^1].Done;
        _model.SetProperty(_node.Id, "model", JsonValue.Create("ab"));
        _model.SetProperty(_node.Id, "model", JsonValue.Create("abc"));

        // The earlier waits were cancelled with their edits; finishing them sends nothing.
        first.TrySetResult();
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result());
        await _check.Current;

        Assert.Equal(1, _check.Sent);
        Assert.Single(_answers);
    }

    [Fact]
    public async Task Edit_WhileARunIsActive_WaitsForTheRunToEnd()
    {
        _session.Run.Start(null);
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        await _check.Current;
        Assert.Equal(0, _check.Sent);

        _session.Run.Stop(null);
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result());
        await _check.Current;

        Assert.Equal(1, _check.Sent);
    }

    [Fact]
    public async Task Again_NothingChanged_ChecksOnceMore()
    {
        // A saved Configuration can add the project variable a row names, and the canvas is still the same.
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result(_node.Id, "credential"));
        await _check.Current;

        _check.Again();
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result());
        await _check.Current;

        Assert.Equal(2, _check.Sent);
        Assert.DoesNotContain(_session.IssuesOf(_node, "credential"), item => item.Code == IssueCodes.CredentialNotFound);
    }

    [Fact]
    public async Task MoveOrCollapse_NothingACheckReads_SendsNothingNew()
    {
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result());
        await _check.Current;

        _model.MoveNode(_node.Id, 40, 60);
        _model.SetCollapsed(_node.Id, true);
        _waits[^1].Done.SetResult();
        await _check.Current;

        Assert.Equal(1, _check.Sent);
    }

    [Fact]
    public async Task Edit_RightAfterACheck_WaitsOutTheMinimumInterval()
    {
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        _answers[^1].SetResult(Result());
        await _check.Current;

        _time.Advance(TimeSpan.FromMilliseconds(200));
        _model.SetProperty(_node.Id, "model", JsonValue.Create("ab"));

        Assert.Equal(TimeSpan.FromMilliseconds(800), _waits[^1].Wait);
    }

    [Fact]
    public async Task TwoMinutesOfTyping_StaysFarBelowTheRateLimit()
    {
        // A key every 150 ms with a pause of half a second after every tenth: the quiet moment passes only in the pauses.
        var text = string.Empty;
        for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromMinutes(2);)
        {
            text += "x";
            _model.SetProperty(_node.Id, "model", JsonValue.Create(text));
            var pause = TimeSpan.FromMilliseconds(text.Length % 10 == 0 ? 500 : 150);
            var wait = _waits[^1];
            if (wait.Wait <= pause)
            {
                _time.Advance(wait.Wait);
                wait.Done.SetResult();
                _answers[^1].SetResult(Result());
                await _check.Current;
                _time.Advance(pause - wait.Wait);
            }
            else
            {
                _time.Advance(pause);
            }

            elapsed += pause;
        }

        // The server allows 120 a minute; the editor sends at most one a second.
        Assert.InRange(_check.Sent, 1, 120);
    }

    [Fact]
    public async Task Answer_TooManyRequests_BacksOffAndDropsWhatIsStale()
    {
        _session.SetCheck(Result(_node.Id, "credential"));
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));
        _waits[^1].Done.SetResult();
        _answers[^1].SetException(new ApiException("Too many requests.", 429));
        await _check.Current;
        Assert.Null(_session.Check);

        _model.SetProperty(_node.Id, "model", JsonValue.Create("ab"));

        Assert.Equal(LiveCheckSettings.Default.BackOff, _waits[^1].Wait);
    }

    [Fact]
    public void Dispose_Disabled_SchedulesNothing()
    {
        using var off = new LiveCheck(_session, Ask, LiveCheckSettings.Default with { Enabled = false }, _time, Wait);
        var before = _waits.Count;
        off.Schedule();
        Assert.Equal(before, _waits.Count);

        _check.Dispose();
        _check.Dispose();
        _model.SetProperty(_node.Id, "model", JsonValue.Create("a"));

        Assert.Equal(before, _waits.Count);
    }

    private static CheckResultDto Result(string? widgetId = null, string? property = null) => new(
        widgetId is null ? [] : [ValidationIssue.Error(IssueCodes.CredentialNotFound, "The credential \"x\" doesn't exist.", "Pick another.").On(widgetId, property)],
        new CostEstimateDto(0, 0, 0, 0, null),
        []);

    private Task<CheckResultDto> Ask(WorkflowDocument document, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<CheckResultDto>();
        _answers.Add(answer);
        return answer.Task;
    }

    private Task Wait(TimeSpan span, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource();
        _waits.Add((span, done));
        return done.Task.ContinueWith(_ => cancellationToken.ThrowIfCancellationRequested(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>A clock the test moves.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan span) => _ticks += span.Ticks;
    }
}
