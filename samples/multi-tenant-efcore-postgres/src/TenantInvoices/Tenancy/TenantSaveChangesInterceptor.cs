using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TenantInvoices.Tenancy;

/// <summary>Stamps new rows with the current tenant and refuses to save rows that name another one.</summary>
public sealed class TenantSaveChangesInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Check(eventData.Context!);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context!);
        return ValueTask.FromResult(result);
    }

    private void Check(DbContext context)
    {
        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
                continue;

            var current = tenant.TenantId
                ?? throw new InvalidOperationException("Cannot save tenant data without a tenant.");

            if (entry.State is EntityState.Added && entry.Entity.TenantId == Guid.Empty)
                entry.Entity.TenantId = current;

            if (entry.Entity.TenantId != current)
                throw new InvalidOperationException("Cannot save a row that belongs to another tenant.");
        }
    }
}
