using System.Net;
using System.Text.Json;
using InvoiceMcp.Data;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace InvoiceMcp.Tests;

public sealed class InvoiceToolsTests : IClassFixture<InvoiceServerFactory>
{
    private readonly InvoiceServerFactory _factory;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public InvoiceToolsTests(InvoiceServerFactory factory)
    {
        _factory = factory;
        _factory.Store.Add(new("INV-T1-001", "tenant-1", "Acme Traders", new(2026, 12, 1), 1180m, "INR", InvoiceStatus.Issued));
        _factory.Store.Add(new("INV-T2-001", "tenant-2", "Other Tenant Co", new(2026, 12, 2), 500m, "INR", InvoiceStatus.Issued));
    }

    [Fact]
    public async Task Request_without_token_gets_401_with_resource_metadata()
    {
        using var http = _factory.CreateClient();
        var response = await http.PostAsync("/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("resource_metadata", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Read_scope_does_not_see_write_tool()
    {
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read");
        var tools = await client.ListToolsAsync(cancellationToken: Ct);

        Assert.Equal(["get_invoice", "search_invoices"], tools.Select(t => t.Name).Order());
    }

    [Fact]
    public async Task Search_only_returns_callers_tenant()
    {
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read");
        var result = await client.CallToolAsync("search_invoices", new Dictionary<string, object?>(), cancellationToken: Ct);

        var ids = result.StructuredContent!.Value.GetProperty("invoices").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString());
        Assert.All(ids, id => Assert.StartsWith("INV-T1-", id));
    }

    [Fact]
    public async Task Cannot_read_another_tenants_invoice()
    {
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read");
        var result = await client.CallToolAsync("get_invoice",
            new Dictionary<string, object?> { ["invoiceId"] = "INV-T2-001" }, cancellationToken: Ct);

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Read_scope_cannot_call_write_tool()
    {
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read");

        await Assert.ThrowsAsync<McpProtocolException>(() => client.CallToolAsync("void_invoice",
            new Dictionary<string, object?> { ["invoiceId"] = "INV-T1-001" }, cancellationToken: Ct).AsTask());
    }

    [Fact]
    public async Task Declined_confirmation_leaves_invoice_unchanged()
    {
        _factory.Store.Add(new("INV-T1-002", "tenant-1", "Acme Traders", new(2026, 12, 3), 250m, "INR", InvoiceStatus.Issued));
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read invoices.write",
            Answer(new ElicitResult { Action = "decline" }));

        await client.CallToolAsync("void_invoice",
            new Dictionary<string, object?> { ["invoiceId"] = "INV-T1-002" }, cancellationToken: Ct);

        var invoice = await _factory.Store.GetAsync("tenant-1", "INV-T1-002", Ct);
        Assert.Equal(InvoiceStatus.Issued, invoice!.Status);
    }

    [Fact]
    public async Task Accepted_confirmation_voids_invoice()
    {
        _factory.Store.Add(new("INV-T1-003", "tenant-1", "Acme Traders", new(2026, 12, 4), 900m, "INR", InvoiceStatus.Issued));
        string? askedMessage = null;
        await using var client = await _factory.ConnectAsync("tenant-1", "invoices.read invoices.write",
            Answer(new ElicitResult
            {
                Action = "accept",
                Content = new Dictionary<string, JsonElement> { ["reason"] = JsonSerializer.SerializeToElement("Duplicate invoice") },
            }, message => askedMessage = message));

        await client.CallToolAsync("void_invoice",
            new Dictionary<string, object?> { ["invoiceId"] = "INV-T1-003" }, cancellationToken: Ct);

        Assert.Contains("INV-T1-003", askedMessage);
        var invoice = await _factory.Store.GetAsync("tenant-1", "INV-T1-003", Ct);
        Assert.Equal(InvoiceStatus.Void, invoice!.Status);
    }

    private static McpClientHandlers Answer(ElicitResult result, Action<string>? onAsk = null) => new()
    {
        ElicitationHandler = (request, _) =>
        {
            onAsk?.Invoke(request!.Message);
            return ValueTask.FromResult(result);
        },
    };
}
