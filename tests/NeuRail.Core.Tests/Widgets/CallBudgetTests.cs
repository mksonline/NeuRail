using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>A budget that counts in another one (R7.10, DEC-145): both rise, and the first to end wins.</summary>
public sealed class CallBudgetTests
{
    [Fact]
    public void Use_InAHelper_CountsInTheSharedBudgetToo()
    {
        var shared = new CallBudget(5, 100);
        var first = new CallBudget(2, 1000, shared);
        var second = new CallBudget(10, 60, shared);

        shared.UseStep();
        first.UseStep();
        first.UseTokens(30);
        second.UseStep();
        second.UseTokens(20, estimated: true);

        Assert.Equal((1, 30L, false), (first.Steps, first.Tokens, first.Estimated));
        Assert.Equal((3, 50L, true), (shared.Steps, shared.Tokens, shared.Estimated));
        Assert.Equal((1, 2, 2), (first.StepsLeft, second.StepsLeft, shared.StepsLeft));
        Assert.Equal((50L, 40L), (first.TokensLeft, second.TokensLeft));
        Assert.Same(first, first.TightestInSteps);
        Assert.Same(shared, second.TightestInSteps);
        Assert.Same(shared, first.TightestInTokens);
        Assert.Same(second, second.TightestInTokens);
    }

    [Fact]
    public void Left_PastTheEnd_IsZero()
    {
        var budget = new CallBudget(1, 10);
        budget.UseStep();
        budget.UseStep();
        budget.UseTokens(25);

        Assert.Equal((0, 0L, 2, 25L), (budget.StepsLeft, budget.TokensLeft, budget.Steps, budget.Tokens));
        Assert.Throws<ArgumentOutOfRangeException>(() => budget.UseTokens(-1));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Create_WithoutRoom_IsRefused(int steps, long tokens) => Assert.Throws<ArgumentOutOfRangeException>(() => new CallBudget(steps, tokens));

    [Fact]
    public void RefusalsAndIds_AreOneForEverybody()
    {
        var shared = new CallBudget(5, 100);
        var (first, second) = (new CallBudget(5, 100, shared), new CallBudget(5, 100, shared));

        first.Refuse("add_note x");

        Assert.True(second.WasRefused("add_note x") && shared.WasRefused("add_note x"));
        Assert.False(second.WasRefused("add_note y"));
        Assert.Equal(["1", "2", "3"], [first.NextId(), second.NextId(), shared.NextId()]);
    }
}
