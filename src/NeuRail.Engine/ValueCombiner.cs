using System.Collections;
using System.Globalization;

namespace NeuRail.Engine;

/// <summary>
/// Combines the values of an input that takes several links (R1.48, DEC-045). Text is joined by a blank line; list
/// values, such as documents, are flattened or paired up by position. Values of other types aren't joined: the first
/// one stands for them.
/// </summary>
internal static class ValueCombiner
{
    /// <summary>Joins values into one: text by a blank line, lists one after another.</summary>
    /// <param name="type">The input's value type.</param>
    /// <param name="values">At least one value of that type.</param>
    /// <returns>The joined value.</returns>
    public static object Join(Type type, IReadOnlyList<object> values)
    {
        if (values.Count == 1)
        {
            return values[0];
        }

        if (type == typeof(string))
        {
            return string.Join("\n\n", values.Cast<string>());
        }

        return ElementType(type) is { } element ? ToArray(element, values.SelectMany(value => ((IEnumerable)value).Cast<object>())) : values[0];
    }

    /// <summary>Pairs up the items of list values by position: the first of each, then the second of each, and so on.</summary>
    /// <param name="type">The input's value type.</param>
    /// <param name="values">The values of that type.</param>
    /// <returns>One zipped list, or the values unchanged when the type isn't a list.</returns>
    public static IReadOnlyList<object> Zip(Type type, IReadOnlyList<object> values)
    {
        if (values.Count < 2 || ElementType(type) is not { } element)
        {
            return values;
        }

        var lists = values.Select(value => ((IEnumerable)value).Cast<object>().ToList()).ToList();
        var longest = lists.Max(list => list.Count);
        var items = new List<object>();
        for (var i = 0; i < longest; i++)
        {
            items.AddRange(lists.Where(list => i < list.Count).Select(list => list[i]));
        }

        return [ToArray(element, items)];
    }

    /// <summary>The value as text for the step cache's hash; unambiguous because every part carries its length.</summary>
    /// <param name="value">An input value.</param>
    /// <returns>A text form that differs whenever the value differs.</returns>
    public static string HashText(object? value) => value switch
    {
        null => "null",
        string text => Part("s", text),
        IEnumerable items => Part("l", string.Concat(items.Cast<object?>().Select(HashText))),
        IFormattable formattable => Part("f", formattable.ToString(null, CultureInfo.InvariantCulture)),
        _ => Part("o", value.ToString() ?? string.Empty),
    };

    /// <summary>The item type of a list type whose array is assignable to it, or <see langword="null"/>.</summary>
    private static Type? ElementType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        var enumerable = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            ? type
            : type.GetInterfaces().FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        var element = enumerable?.GetGenericArguments()[0];
        return element is not null && type.IsAssignableFrom(element.MakeArrayType()) ? element : null;
    }

    private static Array ToArray(Type element, IEnumerable<object> items)
    {
        var list = items.ToList();
        var array = Array.CreateInstance(element, list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            array.SetValue(list[i], i);
        }

        return array;
    }

    private static string Part(string kind, string text) => string.Create(CultureInfo.InvariantCulture, $"{kind}{text.Length}:{text}");
}
