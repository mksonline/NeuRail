namespace NeuRail.TestKit;

/// <summary>
/// Finds the repository's own files from a test's output folder, for tests that read the source tree: the dependency
/// rules, the docs link check and the analyzer's project file test.
/// </summary>
public static class RepositoryFiles
{
    /// <summary>Gets the folder that holds <c>NeuRail.slnx</c>.</summary>
    /// <exception cref="InvalidOperationException">No folder above the test's output folder holds <c>NeuRail.slnx</c>.</exception>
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
