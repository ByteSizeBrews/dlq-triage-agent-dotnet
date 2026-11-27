using Anthropic;
using DlqTriageAgent;

var model = Environment.GetEnvironmentVariable("AGENT_MODEL") ?? "claude-opus-5-5";

var store = DlqStore.CreateSynthetic();
var ids = string.Join(", ", store.All.Select(message => message.Id));
var prompt = $"Triage these dead-letter-queue messages: {ids}. " +
    "Read each one, record a label with the classify tool, then give a short summary.";

var apiKey = Environment.GetEnvironmentVariable("DLQ_AGENT_API_KEY")
     ?? throw new InvalidOperationException("Set the DLQ_AGENT_API_KEY environment variable.");
AnthropicClient client = new() { ApiKey = apiKey };

var tools = new DlqTools(store);
using var trace = new TraceLog(Path.Combine("logs", $"trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl"));

await AgentLoop.RunAsync(request => client.Messages.Create(request), model, prompt, tools, trace);

foreach (var (id, category) in tools.Labels)
{
    Console.WriteLine($"{id}: {category}");
}

// The model can end its turn early, and a shorter list of labels is easy to miss.
var unlabelled = tools.UnlabelledIds.ToList();
if (unlabelled.Count > 0)
{
    Console.WriteLine($"Not labelled: {string.Join(", ", unlabelled)}");
}