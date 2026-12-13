using Flowchemy.Core.References;
using Flowchemy.Core.Validation;

namespace Flowchemy.Widgets.Loaders;

/// <summary>
/// The store field shared by Document Loader and Save to Store (rule of two): it holds <c>$store:Name</c> (R1.40), and
/// a separate path field holds the place inside the store.
/// </summary>
internal static class StoreField
{
    /// <summary>The store's name from the field's text, or <see langword="null"/> when the field is empty or holds anything else.</summary>
    public static string? NameOf(string? field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return null;
        }

        var tokens = ReferenceSyntax.Store.Tokenize(field.Trim());
        return tokens is [{ Kind: ReferenceTokenKind.Reference, Name: { } name, Start: 0 }] && tokens[0].Length == field.Trim().Length ? name : null;
    }

    /// <summary>An error when the field has text that isn't exactly one <c>$store:Name</c>.</summary>
    public static ValidationIssue? Check(string? field, string propertyId) =>
        !string.IsNullOrWhiteSpace(field) && NameOf(field) is null
            ? ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    "The store field needs one store, written as $store:Name.",
                    "Pick a store from the field's list, and put the path inside it in the Path field.")
                .AtPath(propertyId)
            : null;

    /// <summary>The path's text, trimmed, with <c>\</c> as <c>/</c> and no leading or trailing <c>/</c>.</summary>
    public static string Normalize(string? path) => (path ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
}
