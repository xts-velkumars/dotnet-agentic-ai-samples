using System.Text.Json;
using InvoiceAssistant.Billing;
using Microsoft.Extensions.AI;
using Microsoft.ML.Tokenizers;
using ModelContextProtocol.Client;

namespace InvoiceAssistant.Measurement;

public sealed record Footprint(
    AssistantSetup Setup,
    int ToolCount,
    int InstructionTokens,
    int ToolDefinitionTokens,
    int OnDemandTokens)
{
    /// <summary>Tokens sent with every request before the user says anything.</summary>
    public int FixedTokens => InstructionTokens + ToolDefinitionTokens;
}

/// <summary>
/// Measures what each setup adds to the model's context, using the o200k_base
/// tokenizer (used by the GPT-4o and GPT-5 model families). Other model families
/// tokenize differently, so compare the setups with each other, not with a bill.
/// </summary>
public static class ContextFootprint
{
    private static readonly Tokenizer Tokenizer = TiktokenTokenizer.CreateForEncoding("o200k_base");

    public static int CountTokens(string text) => Tokenizer.CountTokens(text);

    public static async Task<Footprint> MeasureAsync(
        AssistantSetup setup, BillingLedger ledger, McpClient? mcpClient, CancellationToken ct = default)
    {
        // For a skill, also measure what loading it and its policy costs, on demand.
        var model = setup.UseSkill
            ? new ScriptedChatClient(
                () => ScriptedChatClient.Call("load_skill", new() { ["skillName"] = "payment-reminders" }),
                () => ScriptedChatClient.Call("read_skill_resource", new()
                {
                    ["skillName"] = "payment-reminders",
                    ["resourceName"] = "references/reminder-policy.md",
                }),
                () => ScriptedChatClient.Reply("Done."))
            : new ScriptedChatClient(() => ScriptedChatClient.Reply("Done."));

        var agent = await AssistantFactory.CreateAsync(model, setup, ledger, mcpClient, ct: ct);
        await agent.RunAsync("Draft a payment reminder for Northwind Traders.", cancellationToken: ct);

        var (messages, options) = model.Requests[0];

        var instructions = string.Join("\n",
            new[] { options?.Instructions }
                .Concat(messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text))
                .Where(s => !string.IsNullOrEmpty(s)));

        var tools = options?.Tools?.OfType<AIFunctionDeclaration>().ToList() ?? [];
        var toolTokens = tools.Sum(t => CountTokens(ToWireFormat(t)));

        // Everything the skill tools returned, which only enters the context when used.
        var onDemand = model.Requests[^1].Messages
            .SelectMany(m => m.Contents.OfType<FunctionResultContent>())
            .Sum(r => CountTokens(r.Result?.ToString() ?? ""));

        return new Footprint(setup, tools.Count, CountTokens(instructions), toolTokens, onDemand);
    }

    /// <summary>A tool as it is sent to the model: name, description and JSON schema.</summary>
    public static string ToWireFormat(AIFunctionDeclaration tool) =>
        JsonSerializer.Serialize(new
        {
            type = "function",
            name = tool.Name,
            description = tool.Description,
            parameters = tool.JsonSchema,
        });
}
