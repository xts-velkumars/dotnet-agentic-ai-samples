using Microsoft.EntityFrameworkCore;
using TenantInvoices.Tenancy;

namespace TenantInvoices.Data;

public sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, ITenantContext tenant)
    : DbContext(options)
{
    public const string TenantFilter = "Tenant";

    // Query filters read this property on the context instance, so the value becomes
    // a SQL parameter for each query instead of being baked into the cached model.
    private Guid? CurrentTenantId => tenant.TenantId;

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <summary>
    /// Prefix search that can still use an index under row-level security.
    /// string.StartsWith becomes LIKE, which PostgreSQL does not mark as leakproof; starts_with is.
    /// </summary>
    public static bool HasPrefix(string value, string prefix) =>
        throw new InvalidOperationException("Use inside a LINQ query only.");

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDbFunction(() => HasPrefix(default!, default!)).HasName("starts_with").IsBuiltIn();

        model.Entity<Customer>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasAlternateKey(x => new { x.TenantId, x.Id });      // target for the composite foreign key
        });

        model.Entity<Invoice>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();   // unique per tenant, not globally
            e.HasIndex(x => new { x.TenantId, x.IssuedOn });
            e.HasOne(x => x.Customer).WithMany()
                .HasForeignKey(x => new { x.TenantId, x.CustomerId })   // an invoice can only point at
                .HasPrincipalKey(x => new { x.TenantId, x.Id })         // a customer of the same tenant
                .OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Customer>().HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
        model.Entity<Invoice>().HasQueryFilter(TenantFilter, x => x.TenantId == CurrentTenantId);
    }
}
