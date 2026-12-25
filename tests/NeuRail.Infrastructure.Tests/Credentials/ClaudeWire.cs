using System.Text.Json;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>Answers in the Claude API's own format.</summary>
internal static class ClaudeWire
{
    public const string Usage = """{"input_tokens":10,"cache_read_input_tokens":5,"cache_creation_input_tokens":2,"output_tokens":7}""";

    public static string Message(string content, string stopReason = "end_turn") =>
        $$"""{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-6","content":[{{content}}],"stop_reason":"{{stopReason}}","stop_sequence":null,"usage":{{Usage}}}""";

    public static string Text(string text) => $$"""{"type":"text","text":{{JsonSerializer.Serialize(text)}}}""";

    public static string Error(string type, string message) => $$"""{"type":"error","error":{"type":"{{type}}","message":{{JsonSerializer.Serialize(message)}}},"request_id":"req_1"}""";
}
