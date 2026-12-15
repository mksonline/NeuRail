using Microsoft.Data.Sqlite;

namespace NeuRail.Infrastructure.Storage;

/// <summary>
/// Where NeuRail keeps its data (configuration <c>Flowchemy:DataDirectory</c>): the SQLite database, the Data
/// Protection key ring and uploaded files (<c>docs/ARCHITECTURE.md</c> §7).
/// </summary>
public sealed class StorageOptions
{
    /// <summary>The data directory. Hosts set an absolute path; the default is relative to the working directory.</summary>
    public string DataDirectory { get; set; } = "App_Data";

    /// <summary>The SQLite database file.</summary>
    public string DatabasePath => Path.Join(DataDirectory, "flowchemy.db"); // file name keeps the old Flowchemy name on purpose (DEC-061), so an existing data folder opens

    /// <summary>The Data Protection key ring, which protects credential secrets and cookies.</summary>
    public string KeysDirectory => Path.Join(DataDirectory, "keys");

    /// <summary>Uploaded files, as <c>files/&lt;workspaceId&gt;/&lt;fileId&gt;</c>.</summary>
    public string FilesDirectory => Path.Join(DataDirectory, "files");

    /// <summary>The connection string of <see cref="DatabasePath"/>.</summary>
    public string ConnectionString => new SqliteConnectionStringBuilder { DataSource = DatabasePath }.ToString();
}
