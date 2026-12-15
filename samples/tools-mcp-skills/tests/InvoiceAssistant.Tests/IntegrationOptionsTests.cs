using InvoiceAssistant.Integrations;
using InvoiceAssistant.Measurement;
using Microsoft.Extensions.AI;
using static InvoiceAssistant.Measurement.ScriptedChatClient;

namespace InvoiceAssistant.Tests;

public class IntegrationOptionsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Function_tools_call_the_ledger_in_process()
    {
        var model = new ScriptedChatClient(
            () => Call("list_overdue_invoices", new() { ["customer"] = "Northwind" }),
            () => Reply("Two invoices are overdue."));
        var agent = await AssistantFactory.CreateAsync(model, new(ToolSource.Functions, false), TestData.Ledger(), ct: Ct);

        await agent.RunAsync("Which Northwind invoices are overdue?", cancellationToken: Ct);

        var result = Assert.Single(TestData.ToolResults(model.Requests[^1].Messages));
        Assert.Contains("INV-1001", result);
        Assert.Contains("INV-1002", result);
        Assert.DoesNotContain("INV-1003", result); // not due yet
        Assert.DoesNotContain("INV-2001", result); // another customer
    }

    [Fact]
    public async Task Mcp_tools_return_the_same_data_through_the_protocol()
    {
        var ledger = TestData.Ledger();
        await using var mcp = await InProcessMcpServer.StartAsync(ledger, Ct);
        var model = new ScriptedChatClient(
            () => Call("list_overdue_invoices", new() { ["customer"] = "Northwind" }),
            () => Reply("Two invoices are overdue."));
        var agent = await AssistantFactory.CreateAsync(model, new(ToolSource.Mcp, false), ledger, mcp.Client, ct: Ct);

        await agent.RunAsync("Which Northwind invoices are overdue?", cancellationToken: Ct);

        var result = Assert.Single(TestData.ToolResults(model.Requests[^1].Messages));
        Assert.Contains("INV-1001", result);
        Assert.Contains("INV-1002", result);
        Assert.DoesNotContain("INV-2001", result);
    }

    [Fact]
    public async Task Filtered_mcp_setup_sends_only_the_tools_the_feature_needs()
    {
        var ledger = TestData.Ledger();
        await using var mcp = await InProcessMcpServer.StartAsync(ledger, Ct);
        var model = new ScriptedChatClient(() => Reply("Hello."));
        var agent = await AssistantFactory.CreateAsync(model, new(ToolSource.McpFiltered, false), ledger, mcp.Client, ct: Ct);

        await agent.RunAsync("Hi", cancellationToken: Ct);

        var sent = model.Requests[0].Options!.Tools!.Select(t => t.Name).Order();
        Assert.Equal(["get_customer", "list_overdue_invoices"], sent);
        Assert.Equal(5, (await mcp.Client.ListToolsAsync(cancellationToken: Ct)).Count);
    }

    [Fact]
    public async Task Skill_is_advertised_by_name_and_description_only()
    {
        var model = new ScriptedChatClient(() => Reply("Hello."));
        var agent = await AssistantFactory.CreateAsync(model, new(ToolSource.None, true), TestData.Ledger(), ct: Ct);

        await agent.RunAsync("Hi", cancellationToken: Ct);

        var instructions = model.Requests[0].Options!.Instructions!;
        Assert.Contains("<name>payment-reminders</name>", instructions);
        Assert.Contains("Company policy for chasing overdue invoices", instructions);
        Assert.DoesNotContain("Never promise a discount", instructions); // the body stays on disk
        Assert.DoesNotContain("Final notice", instructions);              // so does the policy
    }

    [Fact]
    public async Task Skill_and_filtered_mcp_tools_work_together_to_draft_a_reminder()
    {
        var ledger = TestData.Ledger();
        await using var mcp = await InProcessMcpServer.StartAsync(ledger, Ct);
        var model = new ScriptedChatClient(
            () => Call("load_skill", new() { ["skillName"] = "payment-reminders" }),
            () => Call("read_skill_resource", new()
            {
                ["skillName"] = "payment-reminders",
                ["resourceName"] = "references/reminder-policy.md",
            }),
            () => Call("list_overdue_invoices", new() { ["customer"] = "Northwind" }),
            () => Call("get_customer", new() { ["customerId"] = "C-100" }),
            () => Reply("To: accounts@northwind.example\nSubject: Final notice: invoice INV-1001"));
        var agent = await AssistantFactory.CreateAsync(model, new(ToolSource.McpFiltered, true), ledger, mcp.Client, ct: Ct);

        var response = await agent.RunAsync("Draft a payment reminder for Northwind Traders.", cancellationToken: Ct);

        var results = TestData.ToolResults(model.Requests[^1].Messages);
        Assert.Equal(4, results.Count);
        Assert.Contains("Never promise a discount", results[0]);   // skill body
        Assert.Contains("45 or more", results[1]);                 // policy resource
        Assert.Contains("INV-1001", results[2]);                   // MCP data
        Assert.Contains("accounts@northwind.example", results[3]); // MCP data
        Assert.Contains("Final notice", response.Text);
    }
}
