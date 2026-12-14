using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Tests.Data;

/// <summary>A lost name race is told from other database errors, so it can be answered as a validation problem.</summary>
public sealed class DbErrorsTests
{
    [Fact]
    public void IsUniqueViolation_SameNameInAnyCase_IsTrue()
    {
        using var database = new TestDatabase();
        var workspaceId = database.AddWorkspace();
        using (var db = database.CreateContext(workspaceId))
        {
            db.ApiKeys.Add(Key("OpenAIKey"));
            db.SaveChanges();
        }

        using var second = database.CreateContext(workspaceId);
        second.ApiKeys.Add(Key("openaikey"));
        var exception = Assert.Throws<DbUpdateException>(() => second.SaveChanges());

        Assert.True(DbErrors.IsUniqueViolation(exception));
    }

    [Fact]
    public void IsUniqueViolation_MissingWorkspace_IsFalse()
    {
        using var database = new TestDatabase();
        using var db = database.CreateContext(Guid.NewGuid());
        db.ApiKeys.Add(Key("OpenAIKey"));

        var exception = Assert.Throws<DbUpdateException>(() => db.SaveChanges());

        Assert.False(DbErrors.IsUniqueViolation(exception));
    }

    [Fact]
    public void IsUniqueViolation_OtherException_IsFalse()
    {
        Assert.False(DbErrors.IsUniqueViolation(new DbUpdateException("x", new InvalidOperationException())));
        Assert.Throws<ArgumentNullException>(() => DbErrors.IsUniqueViolation(null!));
    }

    private static ApiKey Key(string name) => new() { Id = Guid.NewGuid(), Name = name, ProtectedValue = "protected" };
}
