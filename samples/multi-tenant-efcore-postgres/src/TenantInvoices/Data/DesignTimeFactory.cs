using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TenantInvoices.Tenancy;

namespace TenantInvoices.Data;

/// <summary>Used by "dotnet ef". Migrations run as the owner role, never as the application role.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BillingDbContext>
{
    public BillingDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("MIGRATIONS_CONNECTION")
            ?? "Host=localhost;Database=billing;Username=billing_owner";
        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseNpgsql(connection)
            .UseSnakeCaseNamingConvention()
            .Options;
        return new BillingDbContext(options, new FixedTenantContext(null));
    }
}
