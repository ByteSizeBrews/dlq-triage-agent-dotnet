using System.Text.Json;

namespace DlqTriageAgent.Tests;

public class DlqToolsTests
{
    private readonly DlqTools _tools = new(DlqStore.CreateSynthetic());

    [Fact]
    public void GetMessage_WithKnownId_ReturnsTheMessage()
    {
        var result = Dispatch("get_dlq_message", new { id = "msg-001" });

        Assert.False(result.IsError);
        using var message = JsonDocument.Parse(result.Content);
        Assert.Equal("msg-001", message.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public void Classify_WithValidCategory_RecordsTheLabel()
    {
        var result = Dispatch("classify", new { id = "msg-002", category = "poison" });

        Assert.False(result.IsError);
        Assert.Equal("poison", _tools.Labels["msg-002"]);
    }

    [Fact]
    public void UnlabelledIds_ListsOnlyMessagesWithoutALabel()
    {
        Dispatch("classify", new { id = "msg-002", category = "poison" });

        Assert.Equal(
            ["msg-001", "msg-003", "msg-004", "msg-005", "msg-006", "msg-007"],
            _tools.UnlabelledIds);
    }

    [Theory]
    [InlineData("""{"id":"msg-001","category":"urgent"}""")] // not in the enum
    [InlineData("""{"id":"msg-001","category":"POISON"}""")] // enum is case sensitive
    [InlineData("""{"id":"msg-001","category":7}""")]
    [InlineData("""{"id":"msg-001"}""")]
    [InlineData("""{"category":"poison"}""")]
    [InlineData("""{"id":"msg-999","category":"poison"}""")]
    public void Classify_WithBadInput_ReturnsErrorAndRecordsNothing(string inputJson)
    {
        var result = _tools.Dispatch("classify", Parse(inputJson));

        Assert.True(result.IsError);
        Assert.Empty(_tools.Labels);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"id":42}""")]
    [InlineData("""{"id":null}""")]
    [InlineData("""{"id":"msg-999"}""")]
    public void GetMessage_WithMissingOrUnknownId_ReturnsError(string inputJson)
    {
        var result = _tools.Dispatch("get_dlq_message", Parse(inputJson));

        Assert.True(result.IsError);
    }

    [Fact]
    public void Dispatch_WithUnknownTool_ReturnsError()
    {
        var result = Dispatch("delete_message", new { id = "msg-001" });

        Assert.True(result.IsError);
        Assert.Contains("delete_message", result.Content);
    }

    private ToolResult Dispatch(string toolName, object input) =>
        _tools.Dispatch(toolName, Parse(JsonSerializer.Serialize(input)));

    private static Dictionary<string, JsonElement> Parse(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
}
