namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// SQL Server without the native SNI library (DEC-073): its package is excluded, and SqlClient uses its managed network
/// layer on Windows too. Directory.Build.props sets both for every project that gets SqlClient; these tests read the
/// result from this test app, which is built the same way as NeuRail.Web.
/// </summary>
public sealed class SqlClientNetworkingTests
{
    private const string NativePackage = "Microsoft.Data.SqlClient.SNI.runtime";

    [Fact]
    public void UseManagedNetworkingOnWindows_InThisTestApp_IsOn()
    {
        Assert.True(AppContext.TryGetSwitch("Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows", out var on));
        Assert.True(on);
    }

    [Fact]
    public void NativeNetworkLibrary_InThisTestApp_IsNeitherADependencyNorCopied()
    {
        var folder = AppContext.BaseDirectory;
        var deps = Directory.GetFiles(folder, "*.deps.json");
        Assert.NotEmpty(deps);
        foreach (var file in deps)
        {
            Assert.DoesNotContain(NativePackage, File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(Directory.GetFiles(folder, "Microsoft.Data.SqlClient.SNI.dll", SearchOption.AllDirectories));
    }
}
