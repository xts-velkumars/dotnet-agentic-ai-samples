using System.Collections.Concurrent;

namespace InvoiceMcp.Data;

public enum InvoiceStatus { Draft, Issued, Paid, Void }

public sealed record Invoice(
    string Id, string TenantId, string CustomerName, DateOnly IssuedOn,
    decimal Total, string Currency, InvoiceStatus Status);

public interface IInvoiceStore
{
    Task<IReadOnlyList<Invoice>> SearchAsync(string tenantId, string? customer,
        InvoiceStatus? status, DateOnly? from, DateOnly? to, int take, CancellationToken ct);
    Task<Invoice?> GetAsync(string tenantId, string invoiceId, CancellationToken ct);
    Task<bool> VoidAsync(string tenantId, string invoiceId, string reason, string userId, CancellationToken ct);
}

/// <summary>Demo store. Swap for EF Core or Dapper; keep the tenantId in every query.</summary>
public sealed class InMemoryInvoiceStore : IInvoiceStore
{
    private readonly ConcurrentDictionary<string, Invoice> _invoices = new();

    public void Add(Invoice invoice) => _invoices[invoice.Id] = invoice;

    public Task<IReadOnlyList<Invoice>> SearchAsync(string tenantId, string? customer,
        InvoiceStatus? status, DateOnly? from, DateOnly? to, int take, CancellationToken ct)
    {
        IReadOnlyList<Invoice> result = _invoices.Values
            .Where(i => i.TenantId == tenantId)
            .Where(i => customer is null || i.CustomerName.Contains(customer, StringComparison.OrdinalIgnoreCase))
            .Where(i => status is null || i.Status == status)
            .Where(i => from is null || i.IssuedOn >= from)
            .Where(i => to is null || i.IssuedOn <= to)
            .OrderByDescending(i => i.IssuedOn)
            .Take(take)
            .ToList();
        return Task.FromResult(result);
    }

    public Task<Invoice?> GetAsync(string tenantId, string invoiceId, CancellationToken ct) =>
        Task.FromResult(_invoices.TryGetValue(invoiceId, out var i) && i.TenantId == tenantId ? i : null);

    public Task<bool> VoidAsync(string tenantId, string invoiceId, string reason, string userId, CancellationToken ct)
    {
        if (!_invoices.TryGetValue(invoiceId, out var current) || current.TenantId != tenantId)
            return Task.FromResult(false);
        return Task.FromResult(_invoices.TryUpdate(invoiceId, current with { Status = InvoiceStatus.Void }, current));
    }
}
