using System.ComponentModel;
using InvoiceAssistant.Billing;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace InvoiceAssistant.Integrations;

/// <summary>
/// Option 2: the billing API as an MCP server. Any MCP host (your agent, an IDE,
/// a chat app) can discover and call these tools. A shared server usually exposes
/// the whole API surface, not just what one feature needs.
/// </summary>
[McpServerToolType]
public sealed class BillingMcpTools(BillingLedger ledger)
{
    private const int MaxResults = 25;

    [McpServerTool(Name = "list_overdue_invoices", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists unpaid invoices that are past their due date, most overdue first.")]
    public IReadOnlyList<OverdueInvoice> ListOverdueInvoices(
        [Description("Part of the customer name. Leave empty for all customers.")] string? customer = null) =>
        ledger.GetOverdue(customer);

    [McpServerTool(Name = "get_customer", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Gets a customer's billing email and payment terms.")]
    public Customer GetCustomer(
        [Description("Customer id, for example C-100.")] string customerId) =>
        ledger.GetCustomer(customerId) ?? throw new McpException($"Customer '{customerId}' was not found.");

    [McpServerTool(Name = "search_invoices", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Searches invoices by customer and issue date. Returns at most 25 results, newest first.")]
    public IReadOnlyList<Invoice> SearchInvoices(
        [Description("Part of the customer name, case-insensitive.")] string? customer = null,
        [Description("Earliest issue date, yyyy-MM-dd.")] DateOnly? issuedFrom = null,
        [Description("Latest issue date, yyyy-MM-dd.")] DateOnly? issuedTo = null) =>
        ledger.Search(customer, issuedFrom, issuedTo, MaxResults);

    [McpServerTool(Name = "get_invoice", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Gets one invoice by id, including total, amount paid and due date.")]
    public Invoice GetInvoice(
        [Description("Invoice id, for example INV-1001.")] string invoiceId) =>
        ledger.GetInvoice(invoiceId) ?? throw new McpException($"Invoice '{invoiceId}' was not found.");

    [McpServerTool(Name = "record_payment", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Records a payment against an invoice. The amount cannot exceed the outstanding balance.")]
    public Invoice RecordPayment(
        [Description("Invoice id.")] string invoiceId,
        [Description("Amount received, in the invoice currency.")] decimal amount)
    {
        try
        {
            return ledger.RecordPayment(invoiceId, amount);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message);
        }
    }
}
