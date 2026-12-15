namespace InvoiceAssistant.Billing;

public sealed record Customer(string Id, string Name, string BillingEmail, int PaymentTermsDays);

public sealed record Invoice(
    string Id, string CustomerId, DateOnly IssuedOn, DateOnly DueOn,
    decimal Total, decimal Paid, string Currency)
{
    public decimal Outstanding => Total - Paid;
}

public sealed record OverdueInvoice(
    string InvoiceId, string CustomerId, string Customer, DateOnly DueOn, int DaysOverdue,
    decimal Outstanding, string Currency);

/// <summary>
/// In-memory billing data for one tenant. Synthetic data only.
/// In a real system this is your EF Core or Dapper repository.
/// </summary>
public sealed class BillingLedger(TimeProvider clock)
{
    private readonly Dictionary<string, Customer> _customers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Invoice> _invoices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public void Add(Customer customer)
    {
        lock (_gate) _customers[customer.Id] = customer;
    }

    public void Add(Invoice invoice)
    {
        lock (_gate) _invoices[invoice.Id] = invoice;
    }

    public Customer? GetCustomer(string customerId)
    {
        lock (_gate) return _customers.GetValueOrDefault(customerId);
    }

    public Invoice? GetInvoice(string invoiceId)
    {
        lock (_gate) return _invoices.GetValueOrDefault(invoiceId);
    }

    public IReadOnlyList<Invoice> Search(string? customerName, DateOnly? issuedFrom, DateOnly? issuedTo, int take)
    {
        lock (_gate)
        {
            return _invoices.Values
                .Where(i => customerName is null || NameOf(i).Contains(customerName, StringComparison.OrdinalIgnoreCase))
                .Where(i => issuedFrom is null || i.IssuedOn >= issuedFrom)
                .Where(i => issuedTo is null || i.IssuedOn <= issuedTo)
                .OrderByDescending(i => i.IssuedOn)
                .Take(take)
                .ToList();
        }
    }

    public IReadOnlyList<OverdueInvoice> GetOverdue(string? customerName)
    {
        var today = Today;
        lock (_gate)
        {
            return _invoices.Values
                .Where(i => i.Outstanding > 0 && i.DueOn < today)
                .Where(i => customerName is null || NameOf(i).Contains(customerName, StringComparison.OrdinalIgnoreCase))
                .Select(i => new OverdueInvoice(i.Id, i.CustomerId, NameOf(i), i.DueOn,
                    today.DayNumber - i.DueOn.DayNumber, i.Outstanding, i.Currency))
                .OrderByDescending(o => o.DaysOverdue)
                .ToList();
        }
    }

    public Invoice RecordPayment(string invoiceId, decimal amount)
    {
        lock (_gate)
        {
            var invoice = _invoices.GetValueOrDefault(invoiceId)
                ?? throw new InvalidOperationException($"Invoice '{invoiceId}' was not found.");
            if (amount <= 0 || amount > invoice.Outstanding)
                throw new InvalidOperationException($"Amount must be between 0 and {invoice.Outstanding}.");
            var updated = invoice with { Paid = invoice.Paid + amount };
            _invoices[invoiceId] = updated;
            return updated;
        }
    }

    private string NameOf(Invoice i) => _customers.GetValueOrDefault(i.CustomerId)?.Name ?? i.CustomerId;

    /// <summary>Synthetic demo data, relative to today so the sample never goes stale.</summary>
    public static BillingLedger CreateDemo(TimeProvider clock)
    {
        var ledger = new BillingLedger(clock);
        var today = ledger.Today;

        ledger.Add(new Customer("C-100", "Northwind Traders", "accounts@northwind.example", 30));
        ledger.Add(new Customer("C-200", "Contoso Pharmacy", "billing@contoso.example", 15));
        ledger.Add(new Customer("C-300", "Fabrikam Fitness", "finance@fabrikam.example", 30));

        ledger.Add(new Invoice("INV-1001", "C-100", today.AddDays(-75), today.AddDays(-45), 1_250.00m, 0m, "USD"));
        ledger.Add(new Invoice("INV-1002", "C-100", today.AddDays(-40), today.AddDays(-10), 480.00m, 200.00m, "USD"));
        ledger.Add(new Invoice("INV-1003", "C-100", today.AddDays(-5), today.AddDays(25), 900.00m, 0m, "USD"));
        ledger.Add(new Invoice("INV-2001", "C-200", today.AddDays(-20), today.AddDays(-5), 320.00m, 0m, "USD"));
        ledger.Add(new Invoice("INV-3001", "C-300", today.AddDays(-60), today.AddDays(-30), 2_000.00m, 2_000.00m, "USD"));

        return ledger;
    }
}
