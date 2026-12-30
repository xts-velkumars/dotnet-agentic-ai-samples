using TenantInvoices.Tenancy;

namespace TenantInvoices.Data;

public sealed class Customer : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
}

public enum InvoiceStatus { Draft, Issued, Paid, Void }

public sealed class Invoice : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public required string Number { get; set; }
    public Guid CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly IssuedOn { get; set; }
    public decimal Total { get; set; }
    public InvoiceStatus Status { get; set; }
}
