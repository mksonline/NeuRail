namespace NeuRail.Core.Validation;

/// <summary>
/// Finds "Did you mean …?" suggestions for misspelt names, such as an unknown widget type (FCH3001) or property
/// (FCH3002), so issue recommendations can name the likely fix.
/// </summary>
public static class Suggestions
{
    /// <summary>Finds the valid value closest to a misspelt one.</summary>
    /// <param name="value">The value that wasn't found, for example <c>flowchemy.promt-template</c>.</param>
    /// <param name="candidates">The valid values.</param>
    /// <returns>
    /// The candidate with the fewest edits, ignoring case, when that is at most a quarter of the length of
    /// <paramref name="value"/> (and at least 1); otherwise <see langword="null"/>. An edit is inserting, deleting or
    /// replacing a character, or swapping two neighbouring ones. Ties go to the earlier candidate.
    /// </returns>
    /// <example>
    /// <c>Suggestions.Closest("temprature", ["model", "temperature"])</c> returns <c>"temperature"</c>.
    /// </example>
    public static string? Closest(string value, IEnumerable<string> candidates)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(candidates);
        var limit = Math.Max(1, value.Length / 4);
        string? closest = null;
        var closestDistance = int.MaxValue;
        foreach (var candidate in candidates)
        {
            // It takes at least one edit per character of difference in length, so those candidates are skipped cheaply.
            if (Math.Abs(candidate.Length - value.Length) > limit)
            {
                continue;
            }

            var distance = Distance(value, candidate);
            if (distance <= limit && distance < closestDistance)
            {
                closest = candidate;
                closestDistance = distance;
            }
        }

        return closest;
    }

    /// <summary>The optimal string alignment distance between two strings, ignoring case.</summary>
    private static int Distance(string first, string second)
    {
        var beforePrevious = new int[second.Length + 1];
        var previous = new int[second.Length + 1];
        var current = new int[second.Length + 1];
        for (var j = 0; j <= second.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= first.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= second.Length; j++)
            {
                var replace = previous[j - 1] + (Same(first[i - 1], second[j - 1]) ? 0 : 1);
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1, replace);
                if (i > 1 && j > 1 && Same(first[i - 1], second[j - 2]) && Same(first[i - 2], second[j - 1]))
                {
                    current[j] = Math.Min(current[j], beforePrevious[j - 2] + 1);
                }
            }

            (beforePrevious, previous, current) = (previous, current, beforePrevious);
        }

        return previous[second.Length];
    }

    private static bool Same(char first, char second) => char.ToLowerInvariant(first) == char.ToLowerInvariant(second);
}
