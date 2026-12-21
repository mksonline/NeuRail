namespace NeuRail.Core.Tests.Architecture;

/// <summary>Finds the repository's files from the test output folder, for the tests that read the source tree.</summary>
internal static class Repository
{
    /// <summary>Gets the folder that holds <c>NeuRail.slnx</c>.</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Join(directory.FullName, "NeuRail.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("NeuRail.slnx wasn't found above the test output folder.");
    }
}
