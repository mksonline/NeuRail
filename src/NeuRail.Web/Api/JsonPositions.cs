using System.Text;
using System.Text.Json;

namespace NeuRail.Web.Api;

/// <summary>
/// The path → position index of a JSON text (<c>docs/WORKFLOW_FORMAT.md</c> §4), so every import issue gets a line and a
/// column: paths look like <c>workflows[0].widgets[1].type</c>, and a property's position is its name's.
/// </summary>
internal sealed class JsonPositions
{
    private readonly Dictionary<string, (int Line, int Column)> _positions = new(StringComparer.Ordinal);

    private JsonPositions()
    {
    }

    /// <summary>Indexes a JSON text, reading as far as it is valid.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The index.</returns>
    public static JsonPositions Index(string json)
    {
        var index = new JsonPositions();
        var bytes = Encoding.UTF8.GetBytes(json);
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                lineStarts.Add(i + 1);
            }
        }

        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = Core.Serialization.ProjectReadOptions.MaxDepth,
        });
        var frames = new Stack<Frame>();
        try
        {
            while (reader.Read())
            {
                var position = Position(bytes, lineStarts, (int)reader.TokenStartIndex);
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        var frame = frames.Peek();
                        frame.Property = reader.GetString();
                        index._positions.TryAdd(Join(frame.Path, frame.Property!), position);
                        break;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        var path = ValuePath(frames, index, position);
                        frames.Push(new Frame(path, reader.TokenType == JsonTokenType.StartArray));
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        frames.Pop();
                        Advance(frames);
                        break;
                    default:
                        ValuePath(frames, index, position);
                        Advance(frames);
                        break;
                }
            }
        }
        catch (JsonException)
        {
            // Invalid from here on: the parser's own issue already has the position.
        }

        return index;
    }

    /// <summary>Finds the position of a path, or of the nearest enclosing path the text has.</summary>
    /// <param name="path">An issue's path; empty for the whole document.</param>
    /// <returns>The 1-based line and column, or <see langword="null"/> when nothing in the path was found.</returns>
    public (int Line, int Column)? Find(string? path)
    {
        while (!string.IsNullOrEmpty(path))
        {
            if (_positions.TryGetValue(path, out var position))
            {
                return position;
            }

            var cut = Math.Max(path.LastIndexOf('.'), path.LastIndexOf('['));
            path = cut > 0 ? path[..cut] : null;
        }

        return _positions.TryGetValue(string.Empty, out var root) ? root : null;
    }

    private static string ValuePath(Stack<Frame> frames, JsonPositions index, (int, int) position)
    {
        if (frames.Count == 0)
        {
            index._positions.TryAdd(string.Empty, position);
            return string.Empty;
        }

        var parent = frames.Peek();
        if (!parent.IsArray)
        {
            return Join(parent.Path, parent.Property!);
        }

        var path = $"{parent.Path}[{parent.Index}]";
        index._positions.TryAdd(path, position);
        return path;
    }

    private static void Advance(Stack<Frame> frames)
    {
        if (frames.Count > 0 && frames.Peek().IsArray)
        {
            frames.Peek().Index++;
        }
    }

    private static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}.{name}";

    private static (int Line, int Column) Position(byte[] bytes, List<int> lineStarts, int offset)
    {
        var line = lineStarts.BinarySearch(offset);
        line = line >= 0 ? line : ~line - 1;
        var column = Encoding.UTF8.GetCharCount(bytes, lineStarts[line], offset - lineStarts[line]);
        return (line + 1, column + 1);
    }

    private sealed class Frame(string path, bool isArray)
    {
        public string Path { get; } = path;

        public bool IsArray { get; } = isArray;

        public string? Property { get; set; }

        public int Index { get; set; }
    }
}
