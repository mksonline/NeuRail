using NeuRail.Core.Services;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>The Data Table SQL rule (R2.10): a corpus of statements it lets through and statements it refuses.</summary>
public sealed class SqlAllowListTests
{
    private static readonly SqlAllowList Rule = new();

    [Theory]
    [InlineData("SELECT * FROM Invoices")]
    [InlineData("select client, sum(amount) from Invoices group by client;")]
    [InlineData("  SELECT 1 ;  ")]
    [InlineData("WITH paid AS (SELECT * FROM Invoices WHERE paid = 1) SELECT client FROM paid")]
    [InlineData("SELECT 'DELETE FROM x; DROP TABLE y' AS text")]
    [InlineData("SELECT replace(client, 'Inc.', '') FROM Invoices")]
    [InlineData("SELECT \"Update\", [Delete] FROM t")]
    [InlineData("SELECT 1e5 AS big, 0x1F AS hex")]
    [InlineData("SELECT \"into\", [update], `set` FROM t")]
    [InlineData("SELECT a -- DROP TABLE t\nFROM t")]
    [InlineData("SELECT a /* ; DELETE */ FROM t")]
    [InlineData("SELECT 'it''s' FROM t WHERE c = @client")]
    [InlineData("SELECT updated_at, created_by, settings FROM t")]
    public void Refuse_Read_LetsItThrough(string sql) => Assert.Null(Rule.Refuse(sql));

    [Theory]
    [InlineData("DELETE FROM Invoices", "must start with SELECT or WITH")]
    [InlineData("UPDATE Invoices SET paid = 1", "must start with SELECT or WITH")]
    [InlineData("INSERT INTO t VALUES (1)", "must start with SELECT or WITH")]
    [InlineData("DROP TABLE Invoices", "must start with SELECT or WITH")]
    [InlineData("PRAGMA writable_schema = 1", "must start with SELECT or WITH")]
    [InlineData("ATTACH DATABASE 'flowchemy.db' AS app", "must start with SELECT or WITH")]
    [InlineData("EXEC xp_cmdshell 'dir'", "must start with SELECT or WITH")]
    [InlineData("SELECT 1; DELETE FROM Invoices", "one statement only")]
    [InlineData("SELECT 1; SELECT 2", "one statement only")]
    [InlineData("SELECT 1 -- comment\n; DROP TABLE t", "one statement only")]
    [InlineData("SELECT * INTO copy FROM Invoices", "can't use INTO")]
    [InlineData("WITH gone AS (DELETE FROM t RETURNING *) SELECT * FROM gone", "can't use DELETE")]
    [InlineData("WITH x AS (SELECT 1) UPDATE t SET a = 1", "can't use UPDATE")]
    [InlineData("WITH x AS (SELECT 1) REPLACE INTO t VALUES (1)", "can't use INTO")]
    [InlineData("SELECT 'a'COMMIT SELECT 'b'DELETE FROM dbo.Invoices", "can't use COMMIT")]
    [InlineData("SELECT 'a'EXEC('master..xp_dirtree ''x''')", "can't use EXEC")]
    [InlineData("SELECT [a]DELETE FROM t", "can't use DELETE")]
    [InlineData("SELECT 1COMMIT", "can't use COMMIT")]
    [InlineData("SELECT 0xFSET", "can't use SET")]
    [InlineData("SELECT $1EXEC('x')", "can't use EXEC")]
    [InlineData("SELECT \"load_extension\"('evil')", "can't use LOAD_EXTENSION")]
    [InlineData("SELECT [readfile] ('/etc/passwd')", "can't use READFILE")]
    [InlineData("SELECT * FROM fn_trace_gettable('x', default)", "can't use FN_TRACE_GETTABLE")]
    [InlineData("SELECT load_extension('evil')", "can't use LOAD_EXTENSION")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=x', 'SELECT 1')", "can't use OPENROWSET")]
    [InlineData("SELECT * FROM t; ATTACH 'x' AS y", "one statement only")]
    [InlineData("SELECT NEXT VALUE FOR seq", "can't use NEXT")]
    [InlineData("SELECT sp_configure FROM t", "can't use SP_CONFIGURE")]
    [InlineData("SELECT 1 WAITFOR DELAY '00:01'", "can't use WAITFOR")]
    [InlineData("SELECT a /* unclosed FROM t", "isn't closed")]
    [InlineData("SELECT 'open FROM t", "isn't closed")]
    [InlineData("SELECT [open FROM t", "isn't closed")]
    [InlineData("SELECT 1 /* /* */ ; DELETE FROM t; */", "isn't closed, or a comment holds another")]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("-- only a comment", "must start with SELECT or WITH")]
    public void Refuse_NotASingleRead_SaysWhy(string sql, string expected)
    {
        var refused = Rule.Refuse(sql);

        Assert.NotNull(refused);
        Assert.Contains(expected, refused, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Refuse_TooLong_SaysTheLimit() =>
        Assert.Contains("characters", Rule.Refuse("SELECT " + new string('a', DataTableQuery.MaxSqlLength)), StringComparison.Ordinal);

    [Fact]
    public void Refuse_Null_Throws() => Assert.Throws<ArgumentNullException>(() => Rule.Refuse(null!));

    [Fact]
    public void Mask_HidesCommentsLiteralsAndQuotedNames() =>
        Assert.Equal("SELECT  _ ,  _    FROM  _   ", SqlAllowList.Mask("SELECT 'a;b', \"c\" /*;*/ FROM [d] -- e"));
}
