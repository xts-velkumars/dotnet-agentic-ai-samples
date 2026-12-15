using InvoiceAssistant.Integrations;
using InvoiceAssistant.Measurement;

namespace InvoiceAssistant.Tests;

public class ContextFootprintTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Whole_mcp_server_costs_more_context_than_the_tools_the_feature_needs()
    {
        var ledger = TestData.Ledger();
        await using var mcp = await InProcessMcpServer.StartAsync(ledger, Ct);

        var all = await ContextFootprint.MeasureAsync(new(ToolSource.Mcp, false), ledger, mcp.Client, Ct);
        var filtered = await ContextFootprint.MeasureAsync(new(ToolSource.McpFiltered, false), ledger, mcp.Client, Ct);
        var functions = await ContextFootprint.MeasureAsync(new(ToolSource.Functions, false), ledger, mcp.Client, Ct);

        Assert.Equal(5, all.ToolCount);
        Assert.Equal(2, filtered.ToolCount);
        Assert.True(all.ToolDefinitionTokens > 2 * filtered.ToolDefinitionTokens);
        // Same two tools, described the same way: the transport does not change the schema cost.
        Assert.InRange(filtered.ToolDefinitionTokens - functions.ToolDefinitionTokens, -10, 10);
    }

    [Fact]
    public async Task Skill_content_is_paid_for_only_when_loaded()
    {
        var ledger = TestData.Ledger();

        var skill = await ContextFootprint.MeasureAsync(new(ToolSource.None, true), ledger, null, Ct);

        Assert.True(skill.OnDemandTokens > 0);
        Assert.True(skill.InstructionTokens > ContextFootprint.CountTokens(AssistantFactory.Instructions));
    }
}
