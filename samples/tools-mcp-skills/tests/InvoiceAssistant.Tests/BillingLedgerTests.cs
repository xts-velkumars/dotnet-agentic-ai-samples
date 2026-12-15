namespace InvoiceAssistant.Tests;

public class BillingLedgerTests
{
    [Fact]
    public void Overdue_lists_only_unpaid_invoices_past_due_most_overdue_first()
    {
        var overdue = TestData.Ledger().GetOverdue(customerName: null);

        Assert.Equal(["INV-1001", "INV-1002", "INV-2001"], overdue.Select(o => o.InvoiceId));
        Assert.Equal(45, overdue[0].DaysOverdue);
    }

    [Fact]
    public void Partly_paid_invoice_shows_outstanding_amount()
    {
        var invoice = TestData.Ledger().GetOverdue("northwind").Single(o => o.InvoiceId == "INV-1002");

        Assert.Equal(280.00m, invoice.Outstanding);
    }

    [Fact]
    public void Payment_cannot_exceed_outstanding_balance()
    {
        var ledger = TestData.Ledger();

        Assert.Throws<InvalidOperationException>(() => ledger.RecordPayment("INV-1002", 500m));
        Assert.Equal(480.00m, ledger.RecordPayment("INV-1002", 280m).Paid);
    }
}
