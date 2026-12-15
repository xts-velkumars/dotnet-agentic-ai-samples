using InvoiceAssistant.Billing;
using InvoiceAssistant.Integrations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace InvoiceAssistant;

/// <summary>Where the agent's tools come from.</summary>
public enum ToolSource
{
    None,
    /// <summary>C# methods in this process.</summary>
    Functions,
    /// <summary>Every tool the MCP server lists.</summary>
    Mcp,
    /// <summary>Only the MCP tools this feature needs.</summary>
    McpFiltered,
}

public sealed record AssistantSetup(ToolSource Tools, bool UseSkill)
{
    public override string ToString() =>
        (Tools, UseSkill) switch
        {
            (ToolSource.None, true) => "Skill only",
            (_, true) => $"{Tools} + skill",
            _ => Tools.ToString(),
        };
}

public static class AssistantFactory
{
    public const string Instructions =
        "You help the accounts receivable team with unpaid invoices. " +
        "Use the tools to get facts. Never guess amounts, dates or email addresses.";

    /// <summary>The MCP tools the payment reminder feature actually needs.</summary>
    public static readonly IReadOnlySet<string> ReminderToolNames =
        new HashSet<string>(StringComparer.Ordinal) { "list_overdue_invoices", "get_customer" };

    public static string DefaultSkillsPath => Path.Combine(AppContext.BaseDirectory, "skills");

    public static async Task<AIAgent> CreateAsync(
        IChatClient chatClient,
        AssistantSetup setup,
        BillingLedger ledger,
        McpClient? mcpClient = null,
        string? skillsPath = null,
        CancellationToken ct = default)
    {
        var tools = await GetToolsAsync(setup.Tools, ledger, mcpClient, ct);

        var options = new ChatClientAgentOptions
        {
            Name = "invoice-assistant",
            ChatOptions = new() { Instructions = Instructions, Tools = tools },
        };

        if (setup.UseSkill)
        {
            // Option 3: a skill. The model sees only the skill's name and description
            // until it decides to load it. Load and read are read-only, and the skill
            // ships with this app, so they run without asking the user. The skill has
            // no scripts, so no script runner is configured.
            options.AIContextProviders =
            [
                new AgentSkillsProvider(
                    skillsPath ?? DefaultSkillsPath,
                    options: new AgentSkillsProviderOptions
                    {
                        DisableLoadSkillApproval = true,
                        DisableReadSkillResourceApproval = true,
                    }),
            ];
        }

        return chatClient.AsAIAgent(options);
    }

    private static async Task<List<AITool>> GetToolsAsync(
        ToolSource source, BillingLedger ledger, McpClient? mcpClient, CancellationToken ct)
    {
        switch (source)
        {
            case ToolSource.None:
                return [];

            case ToolSource.Functions:
                return [.. BillingFunctions.Create(ledger)];

            case ToolSource.Mcp:
            case ToolSource.McpFiltered:
                ArgumentNullException.ThrowIfNull(mcpClient);
                var mcpTools = await mcpClient.ListToolsAsync(cancellationToken: ct);
                return
                [
                    .. mcpTools.Where(t => source == ToolSource.Mcp || ReminderToolNames.Contains(t.Name)),
                ];

            default:
                throw new ArgumentOutOfRangeException(nameof(source));
        }
    }
}
