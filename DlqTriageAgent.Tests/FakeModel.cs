using System.Text.Json;
using Anthropic.Models.Messages;

namespace DlqTriageAgent.Tests;

// Stands in for the API: returns scripted replies and records what the loop sent.
internal sealed class FakeModel(params Message[] replies)
{
    private readonly Queue<Message> _replies = new(replies);

    // Serialized at call time, because the loop reuses and grows one message list.
    public List<JsonElement> Requests { get; } = [];

    public Task<Message> CreateMessage(MessageCreateParams request)
    {
        // RawBodyData is the request body in wire format (snake_case keys).
        Requests.Add(JsonSerializer.SerializeToElement(request.RawBodyData));

        // Not InvalidOperationException: the loop throws that, and a test must not confuse the two.
        return _replies.TryDequeue(out var reply)
            ? Task.FromResult(reply)
            : throw new NotSupportedException("The fake model has no scripted reply left.");
    }
}

// Builds replies from the API's wire format, so the loop sees real SDK objects.
internal static class Reply
{
    public static Message With(string stopReason, params object[] content) =>
        Build(stopReason, stopDetails: null, content);

    public static Message Refusal(string category, params object[] content) =>
        Build("refusal", new { type = "refusal", category, explanation = "Scripted refusal." }, content);

    public static object ToolUse(string id, string name, object input) =>
        new { type = "tool_use", id, name, input, caller = new { type = "direct" } };

    public static object Thinking(string signature) =>
        new { type = "thinking", thinking = "", signature };

    public static object Text(string text) =>
        new { type = "text", text, citations = (object?)null };

    private static Message Build(string stopReason, object? stopDetails, object[] content)
    {
        var json = JsonSerializer.Serialize(new
        {
            id = "msg_test",
            type = "message",
            role = "assistant",
            model = "claude-opus-5-5",
            content,
            stop_reason = stopReason,
            stop_sequence = (string?)null,
            stop_details = stopDetails,
            usage = new { input_tokens = 1, output_tokens = 1 },
        });

        return JsonSerializer.Deserialize<Message>(json)!;
    }
}
