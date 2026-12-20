using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary>Applying corrections to inferences (DEC-093, spec §7): status, staleness and what the terminal shows.</summary>
public sealed class OverridesTests
{
    private static readonly string Anchor = ArtifactHash.OfText("line 4");
    private static readonly string OtherAnchor = ArtifactHash.OfText("line 4, changed");

    private static readonly Inference Guess = new("acme.total", "value", "What is the total?", "1200", "model:default")
    {
        Confidence = 0.6,
        Anchor = Anchor,
        Alternatives = [new InferenceAlternative("1250", 0.4)],
    };

    private static Override Correction(OverrideAction action, string? value = null, string? anchor = null) =>
        new("acme.total", "value", action, anchor ?? Anchor) { Value = value };

    [Fact]
    public void Resolve_NoCorrection_LeavesTheGuess()
    {
        var resolution = Overrides.Resolve(Guess, null);

        Assert.Equal((InferenceStatus.Inferred, null, false, "1200"), (resolution.Inference.Status, resolution.Applied, resolution.Stale, resolution.Answer));
    }

    [Theory]
    [InlineData(OverrideAction.Confirm, null, InferenceStatus.Confirmed, "1200")]
    [InlineData(OverrideAction.Choose, "1250", InferenceStatus.Overridden, "1250")]
    [InlineData(OverrideAction.Edit, "1300", InferenceStatus.Overridden, "1300")]
    [InlineData(OverrideAction.Reject, null, InferenceStatus.Rejected, "1200")]
    [InlineData(OverrideAction.Regenerate, null, InferenceStatus.Inferred, "1200")]
    public void Resolve_MatchingCorrection_Applies(OverrideAction action, string? value, InferenceStatus status, string answer)
    {
        var resolution = Overrides.Resolve(Guess, [Correction(action, value)]);

        Assert.Equal((status, answer, false), (resolution.Inference.Status, resolution.Answer, resolution.Stale));
        Assert.NotNull(resolution.Applied);
    }

    [Fact]
    public void Resolve_InputChanged_IsStaleAndNotApplied()
    {
        var correction = Correction(OverrideAction.Edit, "1300", OtherAnchor);

        var resolution = Overrides.Resolve(Guess, [correction]);

        Assert.True(resolution.Stale);
        Assert.Null(resolution.Applied);
        Assert.Equal(correction, resolution.Unapplied);
        Assert.Equal((InferenceStatus.Stale, "1200", "1300"), (resolution.Inference.Status, resolution.Answer, resolution.Inference.Correction));
    }

    [Fact]
    public void Find_Several_TakesTheLast() =>
        Assert.Equal("2", Overrides.Find([Correction(OverrideAction.Edit, "1"), Correction(OverrideAction.Edit, "2")], "acme.total", "value")!.Value);

    [Fact]
    public void WithAndWithout_ReplaceAndRemoveBySubjectAndKind()
    {
        var other = new Override("acme.date", "value", OverrideAction.Confirm, Anchor);
        var list = Overrides.With([Correction(OverrideAction.Edit, "1"), other], Correction(OverrideAction.Reject));

        Assert.Equal([other, Correction(OverrideAction.Reject)], list);
        Assert.Equal([other], Overrides.Without(list, "acme.total", "value"));
        Assert.Empty(Overrides.Without(null, "acme.total", "value"));
    }

    [Fact]
    public void Unmatched_QuestionGone_IsListed()
    {
        var gone = new Override("old.doc", "value", OverrideAction.Confirm, Anchor);

        Assert.Equal([gone], Overrides.Unmatched([gone, Correction(OverrideAction.Confirm)], [Guess]));
    }

    [Fact]
    public void Trace_Applied_ListsEachForTheTerminal()
    {
        var resolutions = new[]
        {
            Overrides.Resolve(Guess, [Correction(OverrideAction.Edit, "1300")]),
            Overrides.Resolve(Guess with { Subject = "acme.date" }, [new Override("acme.date", "value", OverrideAction.Regenerate, Anchor) { Hint = "page 2" }]),
            Overrides.Resolve(Guess with { Subject = "acme.vat" }, [new Override("acme.vat", "value", OverrideAction.Confirm, Anchor)]),
            Overrides.Resolve(Guess with { Subject = "acme.due" }, [new Override("acme.due", "value", OverrideAction.Reject, Anchor)]),
            Overrides.Resolve(Guess with { Subject = "acme.none" }, null),
        };

        var entry = Overrides.Trace(resolutions)!;

        Assert.Equal((TraceKind.Decision, "4 corrections of yours applied"), (entry.Kind, entry.Message));
        Assert.Equal(
            ["value/acme.total → \"1300\"", "value/acme.date → asked again: \"page 2\"", "value/acme.vat → confirmed", "value/acme.due → rejected"],
            ArtifactTrace.Lines(entry.Details![ArtifactTrace.Override]));
    }

    [Fact]
    public void Trace_NoneApplied_IsNull() => Assert.Null(Overrides.Trace([Overrides.Resolve(Guess, null)]));

    [Fact]
    public void Trace_One_IsSingular() =>
        Assert.Equal("1 correction of yours applied", Overrides.Trace([Overrides.Resolve(Guess, [Correction(OverrideAction.Edit, new string('x', 100))])])!.Message);

    [Fact]
    public void Inferences_ToJsonThenRead_RoundTrips()
    {
        var guesses = new[] { Guess with { Evidence = [new InferenceEvidence("acme.pdf › line 4", "Total 1200")], Warning = "FCH6004" }, Guess with { Subject = "acme.date", Answer = null, Confidence = null } };

        Assert.Equal(guesses, Inferences.Read(Inferences.ToJson(guesses)), new InferenceComparer());
    }

    [Fact]
    public void Inferences_Read_LeavesOutWhatIsntOne()
    {
        var json = JsonNode.Parse("""{ "inferences": [ { "subject": "Bad Subject", "kind": "value", "question": "q", "method": "m" }, 5, { "subject": "a", "kind": "value", "question": "q", "method": "m", "status": "nonsense" }, { "subject": "a", "kind": "value", "question": "q", "method": "m", "status": "confirmed" } ] }""");

        var read = Assert.Single(Inferences.Read(json));

        Assert.Equal(InferenceStatus.Confirmed, read.Status);
        Assert.Empty(Inferences.Read(JsonNode.Parse("{}")));
    }

    [Fact]
    public void Inferences_Limit_CutsAndClamps()
    {
        var limited = Inferences.Limit(Guess with
        {
            Answer = new string('a', Inference.MaxTextLength + 10),
            Confidence = 3,
            Alternatives = [.. Enumerable.Range(0, 9).Select(index => new InferenceAlternative($"{index}", double.NaN))],
            Evidence = [.. Enumerable.Range(0, 9).Select(index => new InferenceEvidence($"line {index}"))],
        });

        Assert.Equal(Inference.MaxTextLength, limited.Answer!.Length);
        Assert.Equal(1, limited.Confidence);
        Assert.Equal(Inference.MaxAlternatives, limited.Alternatives.Count);
        Assert.All(limited.Alternatives, alternative => Assert.Equal(0, alternative.Score));
        Assert.Equal(Inference.MaxEvidence, limited.Evidence.Count);
        Assert.Null(Inferences.Limit(Guess with { Confidence = double.PositiveInfinity }).Confidence);
    }

    [Fact]
    public void Inferences_Draft_IsAJsonDecisionsArtifact()
    {
        var draft = Inferences.Draft("acme", [Guess]);

        Assert.Equal((ArtifactFolder.Inferences, "acme", Inferences.Kind), (draft.Folder, draft.Subject, draft.Kind));
        Assert.Null(ArtifactNames.Problem(draft));
    }

    // Records with lists compare the lists by reference: compare them by their JSON.
    private sealed class InferenceComparer : IEqualityComparer<Inference>
    {
        public bool Equals(Inference? x, Inference? y) =>
            JsonNode.DeepEquals(Inferences.ToJson([x!]), Inferences.ToJson([y!]));

        public int GetHashCode(Inference obj) => obj.Subject.GetHashCode(StringComparison.Ordinal);
    }
}
