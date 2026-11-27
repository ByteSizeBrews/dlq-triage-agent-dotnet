using System.Text.Json;

namespace DlqTriageAgent.Tests;

public sealed class AgentLoopTests : IDisposable
{
    private const string Model = "test-model";
    private const string Prompt = "Triage msg-001.";

    private readonly string _tracePath =
        Path.Combine(Path.GetTempPath(), $"dlq-trace-{Guid.NewGuid():N}.jsonl");
    private readonly DlqTools _tools = new(DlqStore.CreateSynthetic());
    private readonly TraceLog _trace;

    public AgentLoopTests() => _trace = new TraceLog(_tracePath);

    public void Dispose()
    {
        _trace.Dispose();
        File.Delete(_tracePath);
    }

    [Fact]
    public async Task EndTurn_StopsAfterOneCall_WithModelAndPrompt()
    {
        var model = new FakeModel(Reply.With("end_turn", Reply.Text("Done.")));

        await Run(model);

        var request = Assert.Single(model.Requests);
        Assert.Equal(Model, request.GetProperty("model").GetString());
        var message = Assert.Single(request.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", message.GetProperty("role").GetString());
        Assert.Equal(Prompt, message.GetProperty("content").GetString());
    }

    [Fact]
    public async Task ToolUse_ThenEndTurn_SendsAllResultsInOneUserMessage()
    {
        var model = new FakeModel(
            Reply.With("tool_use",
                Reply.Thinking("signature-123"),
                Reply.ToolUse("toolu_1", "classify", new { id = "msg-001", category = "transient" }),
                Reply.ToolUse("toolu_2", "delete_message", new { id = "msg-001" })),
            Reply.With("end_turn", Reply.Text("Done.")));

        await Run(model);

        Assert.Equal("transient", _tools.Labels["msg-001"]);
        Assert.Equal(2, model.Requests.Count);

        var messages = model.Requests[1].GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(
            ["user", "assistant", "user"],
            messages.Select(m => m.GetProperty("role").GetString()));

        var thinking = messages[1].GetProperty("content")[0];
        Assert.Equal("signature-123", thinking.GetProperty("signature").GetString());

        var results = messages[2].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(
            ["toolu_1", "toolu_2"],
            results.Select(r => r.GetProperty("tool_use_id").GetString()));
        Assert.False(results[0].GetProperty("is_error").GetBoolean());
        Assert.True(results[1].GetProperty("is_error").GetBoolean());
    }

    [Fact]
    public async Task ToolUseForever_StopsAtTenCalls()
    {
        var replies = Enumerable.Range(1, 11)
            .Select(i => Reply.With("tool_use",
                Reply.ToolUse($"toolu_{i}", "get_dlq_message", new { id = "msg-001" })))
            .ToArray();
        var model = new FakeModel(replies);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        Assert.Equal(10, model.Requests.Count);
    }

    [Fact]
    public async Task Refusal_ThrowsWithoutRunningTools()
    {
        var model = new FakeModel(Reply.Refusal("cyber", ClassifyCall()));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        Assert.Contains("Refusal", error.Message);
        Assert.Empty(_tools.Labels);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Refusal_PutsTheCategoryInTheTrace()
    {
        var model = new FakeModel(Reply.Refusal("cyber"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        var response = ReadTrace().Single(line => line.GetProperty("kind").GetString() == "response");
        Assert.Equal(
            "cyber",
            response.GetProperty("body").GetProperty("stop_details").GetProperty("category").GetString());
    }

    [Fact]
    public async Task RequestTrace_ContainsOnlyTheWireBody()
    {
        var model = new FakeModel(Reply.With("end_turn", Reply.Text("Done.")));

        await Run(model);

        var request = ReadTrace().Single(line => line.GetProperty("kind").GetString() == "request");
        var keys = request.GetProperty("body").EnumerateObject().Select(property => property.Name).ToList();
        Assert.Contains("messages", keys);
        Assert.DoesNotContain("RawHeaderData", keys);
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("pause_turn")] // any stop reason the loop doesn't handle
    public async Task OtherStopReason_ThrowsWithoutAnotherCall(string stopReason)
    {
        var model = new FakeModel(Reply.With(stopReason, Reply.Text("Partial.")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        Assert.Single(model.Requests);
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("pause_turn")] // any stop reason the loop doesn't handle
    public async Task OtherStopReason_ThrowsWithoutRunningTools(string stopReason)
    {
        var model = new FakeModel(Reply.With(stopReason, ClassifyCall()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        Assert.Empty(_tools.Labels);
    }

    [Fact]
    public async Task UnknownContentBlock_ThrowsWithoutAnotherCall()
    {
        var model = new FakeModel(Reply.With("tool_use", new { type = "future_block" }, ClassifyCall()));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(model));

        Assert.Contains("future_block", error.Message);
        Assert.Empty(_tools.Labels);
        Assert.Single(model.Requests);
    }

    private static object ClassifyCall() =>
        Reply.ToolUse("toolu_1", "classify", new { id = "msg-001", category = "transient" });

    private Task Run(FakeModel model) =>
        AgentLoop.RunAsync(model.CreateMessage, Model, Prompt, _tools, _trace);

    private List<JsonElement> ReadTrace()
    {
        _trace.Dispose();
        return File.ReadLines(_tracePath)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
            .ToList();
    }
}
