using System.Text.Json;
using Anthropic.Models.Messages;

namespace DlqTriageAgent;

public sealed record ToolResult(string Content, bool IsError);

public sealed class DlqTools(DlqStore store)
{
    public static readonly string[] Categories = ["transient", "poison", "code-bug", "unknown"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, string> _labels = [];

    public IReadOnlyDictionary<string, string> Labels => _labels;

    public IEnumerable<string> UnlabelledIds =>
        store.All.Select(message => message.Id).Where(id => !_labels.ContainsKey(id));

    public static IReadOnlyList<Tool> Definitions { get; } =
    [
        new Tool
        {
            Name = "get_dlq_message",
            Description = "Fetch one dead-letter-queue message by id: its last error, delivery count, and body.",
            InputSchema = new()
            {
                Properties = new Dictionary<string, JsonElement>
                {
                    ["id"] = JsonSerializer.SerializeToElement(
                        new { type = "string", description = "Message id, for example msg-001." }),
                },
                Required = ["id"],
            },
        },
        new Tool
        {
            Name = "classify",
            Description = "Record your triage label for one DLQ message. Call once per message.",
            InputSchema = new()
            {
                Properties = new Dictionary<string, JsonElement>
                {
                    ["id"] = JsonSerializer.SerializeToElement(
                        new { type = "string", description = "Id of the message being labelled." }),
                    ["category"] = JsonSerializer.SerializeToElement(
                        new { type = "string", @enum = Categories, description = "The triage label." }),
                },
                Required = ["id", "category"],
            },
        },
    ];

    // The name and input are untrusted model output. Bad ones return an error result instead of
    // throwing, so the model has a chance to correct itself.
    public ToolResult Dispatch(string toolName, IReadOnlyDictionary<string, JsonElement> input) =>
        toolName switch
        {
            "get_dlq_message" => GetMessage(input),
            "classify" => Classify(input),
            _ => Error($"Unknown tool '{toolName}'. Available tools: get_dlq_message, classify."),
        };

    private ToolResult GetMessage(IReadOnlyDictionary<string, JsonElement> input)
    {
        if (!TryGetString(input, "id", out var id))
            return Error("Missing or non-string 'id'.");

        return store.TryGet(id, out var message)
            ? new ToolResult(JsonSerializer.Serialize(message, Json), IsError: false)
            : Error($"No message with id '{id}'.");
    }

    private ToolResult Classify(IReadOnlyDictionary<string, JsonElement> input)
    {
        if (!TryGetString(input, "id", out var id))
            return Error("Missing or non-string 'id'.");
        if (!TryGetString(input, "category", out var category))
            return Error("Missing or non-string 'category'.");
        if (!Categories.Contains(category))
            return Error($"Invalid category '{category}'. Allowed: {string.Join(", ", Categories)}.");
        if (!store.TryGet(id, out _))
            return Error($"No message with id '{id}'.");

        _labels[id] = category;
        return new ToolResult($"Recorded {id} as {category}.", IsError: false);
    }

    private static bool TryGetString(
        IReadOnlyDictionary<string, JsonElement> input, string key, out string value)
    {
        if (input.TryGetValue(key, out var element) && element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString()!;
            return true;
        }

        value = "";
        return false;
    }

    private static ToolResult Error(string message) => new(message, IsError: true);
}
