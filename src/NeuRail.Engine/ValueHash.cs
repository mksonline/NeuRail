using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;

namespace NeuRail.Engine;

/// <summary>
/// Hashes an input value for the step cache's key by what it holds: text, numbers and dates as they are, a list by its
/// items, anything else by its type and its public properties, so a table differs when a cell, a column or a label of it
/// does. A value whose content can't be seen (no public property, a stream, a loop) has no hash, and a step that takes
/// it is never reused.
/// </summary>
internal static class ValueHash
{
    // Values are trees of a few levels; deeper than this is a value that holds itself.
    private const int MaxDepth = 64;

    private static readonly ConcurrentDictionary<Type, MemberInfo[]> Members = new();

    /// <summary>The hash of a value's content.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The hash, as lowercase hexadecimal; <see langword="null"/> when the content can't be seen.</returns>
    public static string? Of(object? value)
    {
        using var hash = SHA256.Create();
        using (var sink = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write))
        using (var buffer = new BufferedStream(sink, 64 * 1024))
        using (var writer = new BinaryWriter(buffer))
        {
            if (!Write(writer, value, 0))
            {
                return null;
            }
        }

        return Convert.ToHexStringLower(hash.Hash!);
    }

    // Each value starts with what it is, and text carries its length, so two different values never read the same.
    private static bool Write(BinaryWriter writer, object? value, int depth)
    {
        switch (value)
        {
            case null:
                writer.Write('0');
                return true;
            case string text:
                writer.Write('s');
                writer.Write(text);
                return true;
            case byte[] bytes:
                writer.Write('b');
                writer.Write(bytes.Length);
                writer.Write(bytes);
                return true;
            case bool yes:
                writer.Write(yes ? 'y' : 'n');
                return true;
            case DateTimeOffset or DateTime or DateOnly or TimeOnly:
                // The round-trip form: the usual one drops parts of a second.
                return Text(writer, value, ((IFormattable)value).ToString("O", CultureInfo.InvariantCulture));
            case IFormattable formattable:
                return Text(writer, value, formattable.ToString(null, CultureInfo.InvariantCulture));
            case Stream or Delegate or Type:
                return false;
            case IEnumerable items:
                return depth < MaxDepth && Items(writer, items, depth + 1);
            default:
                return depth < MaxDepth && Object(writer, value, depth + 1);
        }
    }

    private static bool Text(BinaryWriter writer, object value, string? text)
    {
        writer.Write('f');
        writer.Write(value.GetType().FullName ?? string.Empty);
        writer.Write(text ?? string.Empty);
        return true;
    }

    private static bool Items(BinaryWriter writer, IEnumerable items, int depth)
    {
        writer.Write('[');
        foreach (var item in items)
        {
            if (!Write(writer, item, depth))
            {
                return false;
            }
        }

        writer.Write(']');
        return true;
    }

    private static bool Object(BinaryWriter writer, object value, int depth)
    {
        var members = Members.GetOrAdd(value.GetType(), MembersOf);
        if (members.Length == 0)
        {
            return false;
        }

        writer.Write('{');
        writer.Write(value.GetType().FullName ?? string.Empty);
        foreach (var member in members)
        {
            object? held;
            try
            {
                held = member is PropertyInfo property ? property.GetValue(value) : ((FieldInfo)member).GetValue(value);
            }
            catch (TargetInvocationException)
            {
                return false;
            }

            if (!Write(writer, held, depth))
            {
                return false;
            }
        }

        writer.Write('}');
        return true;
    }

    private static MemberInfo[] MembersOf(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0)
            .Concat<MemberInfo>(type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            .OrderBy(member => member.Name, StringComparer.Ordinal),
    ];
}
