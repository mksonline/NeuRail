using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Data;

/// <summary>Tells database errors apart, so an endpoint can answer a lost race as a validation problem rather than a 500.</summary>
public static class DbErrors
{
    // SQLITE_CONSTRAINT and its extended code SQLITE_CONSTRAINT_UNIQUE (https://www.sqlite.org/rescode.html).
    private const int Constraint = 19;
    private const int ConstraintUnique = 2067;

    /// <summary>
    /// Whether a save failed on a unique index, such as two requests creating a variable or an API key of the same name
    /// at once: both pass the name check, and the index refuses the second.
    /// </summary>
    /// <param name="exception">The save's exception.</param>
    /// <returns><see langword="true"/> when a unique index refused the save.</returns>
    public static bool IsUniqueViolation(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.InnerException is SqliteException { SqliteErrorCode: Constraint, SqliteExtendedErrorCode: ConstraintUnique };
    }
}
