namespace NeuRail.TestKit;

/// <summary>Cleans up the temporary folders tests create.</summary>
public static class TempFolder
{
    private const int Attempts = 5;

    /// <summary>
    /// Deletes <paramref name="path"/> and everything in it, if it exists. A file can stay open for a moment after a host
    /// stops (on Windows, a SQLite file a background task still holds), so the delete is retried a few times and then
    /// given up quietly: a leftover temp folder isn't a test result.
    /// </summary>
    /// <param name="path">The folder to delete.</param>
    public static void DeleteQuietly(string path)
    {
        for (var attempt = 1; attempt <= Attempts && Directory.Exists(path); attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }
}
