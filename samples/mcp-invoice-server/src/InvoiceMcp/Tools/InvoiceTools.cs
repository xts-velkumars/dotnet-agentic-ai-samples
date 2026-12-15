using System.ComponentModel;
using System.Text.Json;
using InvoiceMcp.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InvoiceMcp.Tools;

[McpServerToolType]
public sealed class InvoiceTools(
    IInvoiceStore store,
    TenantContext tenant,
    IDataProtectionProvider protection,
    ILogger<InvoiceTools> logger)
{
    private const int MaxResults = 25;
    private readonly IDataProtector _stateProtector =
        protection.CreateProtector("InvoiceMcp.VoidInvoice.RequestState.v1");

    public sealed record InvoiceSummary(string Id, string Customer, DateOnly IssuedOn,
        decimal Total, string Currency, string Status);

    public sealed record SearchResult(IReadOnlyList<InvoiceSummary> Invoices, bool Truncated);

    [McpServerTool(Name = "search_invoices", Title = "Search invoices",
        ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Searches the caller's invoices. Returns at most 25 results, newest first. " +
                 "Use get_invoice for full details of one invoice.")]
    public async Task<SearchResult> SearchInvoices(
        [Description("Part of the customer name, case-insensitive.")] string? customer = null,
        [Description("Draft, Issued, Paid or Void.")] InvoiceStatus? status = null,
        [Description("Earliest issue date, yyyy-MM-dd.")] DateOnly? from = null,
        [Description("Latest issue date, yyyy-MM-dd.")] DateOnly? to = null,
        CancellationToken ct = default)
    {
        if (from > to)
            throw new McpException("'from' must be on or before 'to'.");

        // Ask for one more than we return, so we can tell the model the list was cut.
        var rows = await store.SearchAsync(tenant.TenantId, customer?.Trim(), status, from, to, MaxResults + 1, ct);

        return new SearchResult(
            rows.Take(MaxResults).Select(ToSummary).ToList(),
            Truncated: rows.Count > MaxResults);
    }

    [McpServerTool(Name = "get_invoice", Title = "Get invoice",
        ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Gets one invoice by id.")]
    public async Task<InvoiceSummary> GetInvoice(
        [Description("Invoice id, for example INV-2026-0042.")] string invoiceId,
        CancellationToken ct = default)
    {
        var invoice = await store.GetAsync(tenant.TenantId, invoiceId, ct)
            ?? throw new McpException($"Invoice '{invoiceId}' was not found.");
        return ToSummary(invoice);
    }

    [Authorize(Policy = "invoices.write")]
    [McpServerTool(Name = "void_invoice", Title = "Void invoice",
        ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Voids an issued invoice. The user is always asked to confirm and give a reason.")]
    public async Task<string> VoidInvoice(
        McpServer server,
        RequestContext<CallToolRequestParams> context,
        [Description("Invoice id to void.")] string invoiceId,
        CancellationToken ct = default)
    {
        var invoice = await store.GetAsync(tenant.TenantId, invoiceId, ct)
            ?? throw new McpException($"Invoice '{invoiceId}' was not found.");

        if (invoice.Status is not InvoiceStatus.Issued)
            return $"Invoice {invoiceId} is {invoice.Status}; only issued invoices can be voided.";

        // Second round trip: the client is retrying with the user's answer.
        if (context.Params?.RequestState is { } state)
        {
            ValidateState(state, invoiceId);

            ElicitResult? answer = null;
            if (context.Params.InputResponses?.TryGetValue("confirm_void", out var response) == true)
                answer = response.Deserialize(InputResponse.ElicitResultJsonTypeInfo);

            string? reason = null;
            if (answer is { IsAccepted: true } &&
                answer.Content?.TryGetValue("reason", out var value) == true &&
                value.ValueKind == JsonValueKind.String)
            {
                reason = value.GetString()?.Trim();
            }

            if (reason is not { Length: >= 5 })
                return $"Invoice {invoiceId} was not voided: the user declined or gave no reason.";

            if (!await store.VoidAsync(tenant.TenantId, invoiceId, reason, tenant.UserId, ct))
                return $"Invoice {invoiceId} changed meanwhile; check it and try again.";

            logger.LogInformation("Invoice {InvoiceId} voided by {UserId} in {TenantId}",
                invoiceId, tenant.UserId, tenant.TenantId);
            return $"Invoice {invoiceId} is now void.";
        }

        // First round trip: no destructive action without a human in the loop.
        if (!server.IsMrtrSupported)
            return "This client cannot ask the user for confirmation, so voiding is disabled here.";

        throw new InputRequiredException(
            inputRequests: new Dictionary<string, InputRequest>
            {
                ["confirm_void"] = InputRequest.ForElicitation(new ElicitRequestParams
                {
                    Message = $"Void invoice {invoice.Id} for {invoice.CustomerName}, " +
                              $"{invoice.Total:N2} {invoice.Currency}? This cannot be undone.",
                    RequestedSchema = new()
                    {
                        Properties =
                        {
                            ["reason"] = new ElicitRequestParams.StringSchema
                            {
                                Title = "Reason",
                                Description = "Why is this invoice being voided?",
                                MinLength = 5,
                                MaxLength = 200,
                            },
                        },
                        Required = ["reason"],
                    },
                }),
            },
            requestState: ProtectState(invoiceId));
    }

    // requestState goes to the client and comes back. Treat it like a cookie:
    // encrypt it, bind it to tenant, user and invoice, and give it a short life.
    private string ProtectState(string invoiceId) =>
        _stateProtector.ToTimeLimitedDataProtector().Protect(
            $"{tenant.TenantId}|{tenant.UserId}|{invoiceId}", TimeSpan.FromMinutes(5));

    private void ValidateState(string state, string invoiceId)
    {
        string payload;
        try
        {
            payload = _stateProtector.ToTimeLimitedDataProtector().Unprotect(state);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new McpException("The confirmation expired or is invalid. Start again.");
        }

        if (payload != $"{tenant.TenantId}|{tenant.UserId}|{invoiceId}")
            throw new McpException("The confirmation does not match this request.");
    }

    private static InvoiceSummary ToSummary(Invoice i) =>
        new(i.Id, i.CustomerName, i.IssuedOn, i.Total, i.Currency, i.Status.ToString());
}
