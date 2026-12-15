using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Saves rows whose name is unique in the workspace (variables, API keys, document stores). The endpoints check the
/// name first; another request may take it between the check and the save, and then the unique index refuses the save
/// and the answer is the same problem as the check's.
/// </summary>
internal static class UniqueNames
{
    /// <summary>Runs a save and turns a unique-index refusal into the name problem.</summary>
    /// <param name="save">The save, such as <c>db.SaveChangesAsync</c> or an audit entry that saves the change with it.</param>
    /// <param name="nameInUse">The message for the name field, such as <c>A variable named "X" already exists.</c></param>
    /// <param name="title">The problem's title, such as <c>The variable has problems.</c></param>
    /// <returns>The problem to answer with, or <see langword="null"/> when the save worked.</returns>
    public static async Task<ValidationProblem?> SaveAsync(Func<Task> save, string nameInUse, string title)
    {
        ArgumentNullException.ThrowIfNull(save);
        try
        {
            await save();
            return null;
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            return NameProblem(nameInUse, title);
        }
    }

    /// <summary>A problem on the name field alone.</summary>
    /// <param name="message">The message for the name field.</param>
    /// <param name="title">The problem's title.</param>
    /// <returns>The problem.</returns>
    public static ValidationProblem NameProblem(string message, string title) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = [message] }, title: title);
}
