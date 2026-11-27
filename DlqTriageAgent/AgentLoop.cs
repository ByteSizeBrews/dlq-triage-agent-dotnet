using Anthropic.Models.Messages;
using System.Text.Json;

namespace DlqTriageAgent;

public static class AgentLoop
{
    public static async Task RunAsync(
        Func<MessageCreateParams, Task<Message>> createMessage,
        string model,
        string userPrompt,
        DlqTools tools,
        TraceLog trace)
    {
        // Limits cost if the model never stops asking for tools.
        const int MaxIterations = 10;

        var messages = new List<MessageParam>
        {
            new UserMessageParam { Content = userPrompt }
        };

        for (int iteration = 1; iteration <= MaxIterations; iteration++)
        {
            var request = new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                Tools = [.. DlqTools.Definitions],
                OutputConfig = new OutputConfig { Effort = Effort.Medium },
                Messages = messages
            };

            trace.Write("request", JsonSerializer.Serialize(request.RawBodyData));
            var response = await createMessage(request);
            trace.Write("response", JsonSerializer.Serialize(response));

            // Stop reasons are checked before any content, so a refused or cut-off reply can't run tools.
            // No fallback to another model, on purpose: message bodies are untrusted, so a refusal stops the run.
            if (response.StopReason == StopReason.Refusal)
            {
                throw new InvalidOperationException(
                    $"Refusal (category: {response.StopDetails?.Category?.Raw()}). Run stopped; no tools were run.");
            }

            if (response.StopReason == StopReason.MaxTokens)
            {
                throw new InvalidOperationException("Reply was cut off at MaxTokens; no tools were run.");
            }

            if (response.StopReason != StopReason.ToolUse && response.StopReason != StopReason.EndTurn)
            {
                throw new InvalidOperationException($"Unexpected stop reason: {response.StopReason?.Raw()}");
            }

            // The reply goes back into the history unchanged, thinking blocks and signatures included.
            List<ContentBlockParam> assistantContent = [];
            List<ContentBlockParam> toolResults = [];
            foreach (ContentBlock block in response.Content)
            {
                if (block.TryPickText(out TextBlock? text))
                {
                    assistantContent.Add(new TextBlockParam { Text = text.Text });
                }
                else if (block.TryPickThinking(out ThinkingBlock? thinking))
                {
                    assistantContent.Add(new ThinkingBlockParam
                    {
                        Thinking = thinking.Thinking,
                        Signature = thinking.Signature,
                    });
                }
                else if (block.TryPickRedactedThinking(out RedactedThinkingBlock? redacted))
                {
                    assistantContent.Add(new RedactedThinkingBlockParam { Data = redacted.Data });
                }
                else if (block.TryPickToolUse(out ToolUseBlock? toolUse))
                {
                    assistantContent.Add(new ToolUseBlockParam
                    {
                        ID = toolUse.ID,
                        Name = toolUse.Name,
                        Input = toolUse.Input,
                    });

                    var result = tools.Dispatch(toolUse.Name, toolUse.Input);
                    toolResults.Add(new ToolResultBlockParam
                    {
                        ToolUseID = toolUse.ID,
                        Content = result.Content,
                        IsError = result.IsError
                    });
                }
                else
                {
                    // Skipping it would send back a history that differs from what the model said.
                    throw new InvalidOperationException(
                        $"Unhandled content block: {block.Json.GetProperty("type").GetString()}");
                }
            }

            messages.Add(new AssistantMessageParam { Content = assistantContent });

            switch (response.StopReason)
            {
                case "tool_use":
                    // The API expects the results for every tool call together in the next user message.
                    messages.Add(new UserMessageParam { Content = toolResults });
                    break;
                case "end_turn":
                    return;
            }
        }

        throw new InvalidOperationException(
            $"No end_turn after {MaxIterations} iterations; stopping.");
    }
}
