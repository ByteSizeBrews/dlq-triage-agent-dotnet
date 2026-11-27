# dlq-triage-agent-dotnet

A small .NET console agent that triages a **simulated** dead-letter queue with Claude. The tool loop is written by hand, with no agent framework, so every request, tool call, and result is visible.

> **Synthetic data only.** The seven messages are hard-coded in `DlqStore.cs`. There is no real queue, broker, or customer data here. Don't point it at real messages.

## What it does

1. Sends one prompt listing the message ids.
2. Claude calls `get_dlq_message(id)` to read each message.
3. Claude calls `classify(id, category)` with `transient`, `poison`, `code-bug`, or `unknown`.
4. When Claude stops asking for tools, the program prints the recorded labels and lists any message left unlabelled. Claude's written summary is in the trace.

It only reads and labels. It cannot requeue, delete, or fix anything, and labels are kept in memory.

## Requirements

- .NET 10 SDK
- An Anthropic API key with API credit
- The official [`Anthropic`](https://www.nuget.org/packages/Anthropic) NuGet package, which restores automatically

## Run it

Set the key in PowerShell. `Read-Host` keeps it out of your command history:

```powershell
$env:DLQ_AGENT_API_KEY = Read-Host "Paste API key"
```

Then, from the repository folder:

```bash
dotnet run --project DlqTriageAgent
```

If you save it as a Windows user environment variable instead, open a new terminal before running. Don't put the key in source code or in any file you might commit.

| Environment variable | Required | Meaning |
|---|---|---|
| `DLQ_AGENT_API_KEY` | Yes | Your API key |
| `AGENT_MODEL` | No | Model id. Default `claude-opus-5-5`, the only one tried so far |

**Cost:** one run used 6,052 input and 1,768 output tokens, about $0.06 at $4 / $20 per million tokens. Check current pricing. Your token counts will vary.

## Test it

```bash
dotnet test
```

The tests use a fake model, so they need no key and cost nothing.

## Trace

Each run writes the request and response bodies to the console and to `logs/trace-<UTC time>.jsonl`, relative to the working directory (from Visual Studio that is under `bin/`). Headers and the API key are not logged. The bodies include message contents, which is acceptable only because the data is synthetic.

## How the loop stops

| Stop reason | Behavior |
|---|---|
| `tool_use` | Run every tool call, send all results in one user message, call again |
| `end_turn` | Done |
| `refusal` | Fail with the refusal category. No fallback model, on purpose (see below) |
| `max_tokens` | Fail. The reply was cut off |
| Anything else | Fail |
| 10 calls without `end_turn` | Fail |

Tools don't run for a reply that was refused, cut off, or ended with an unrecognized stop reason. A content block the loop doesn't recognize also fails the run, though tool calls earlier in that reply will already have run.

**Why no fallback model:** the agent reads message bodies it didn't write. Retrying a refused request on another model could let whoever wrote a message influence which model handles it, so the run stops instead.

## Files

| File | Purpose |
|---|---|
| `DlqTriageAgent/AgentLoop.cs` | The loop |
| `DlqTriageAgent/DlqTools.cs` | Tool definitions, validation, and dispatch |
| `DlqTriageAgent/DlqStore.cs` | The synthetic messages |
| `DlqTriageAgent/TraceLog.cs` | Console and `.jsonl` logging |
| `DlqTriageAgent/Program.cs` | Wiring |
| `DlqTriageAgent.Tests/` | Tool tests, and loop tests against a fake model |

## Known limits

- All messages share one conversation, so text in one message could influence how others are labelled.
- Input validation checks that an id exists and a category is allowed. It cannot tell whether the label is correct, or whether the model was manipulated into choosing it.
- Claude can end its turn without labelling every message. The program lists those ids but doesn't retry them.
- A second `classify` call for the same message overwrites the first label.
- This is a learning project, not production code.
