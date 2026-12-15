using System.ComponentModel;
using InvoiceAssistant.Billing;
using Microsoft.Extensions.AI;

namespace InvoiceAssistant.Integrations;

/// <summary>
/// Option 1: plain function tools. The model calls C# methods in this process.
/// Only this application can use them.
/// </summary>
public static class BillingFunctions
{
    public static IList<AITool> Create(BillingLedger ledger) =>
    [
        AIFunctionFactory.Create(
            ([Description("Part of the customer name. Leave empty for all customers.")] string? customer) =>
                ledger.GetOverdue(customer),
            name: "list_overdue_invoices",
            description: "Lists unpaid invoices that are past their due date, most overdue first."),

        AIFunctionFactory.Create(
            ([Description("Customer id, for example C-100.")] string customerId) =>
                ledger.GetCustomer(customerId) is { } c
                    ? (object)c
                    : $"Customer '{customerId}' was not found.",
            name: "get_customer",
            description: "Gets a customer's billing email and payment terms."),
    ];
}
