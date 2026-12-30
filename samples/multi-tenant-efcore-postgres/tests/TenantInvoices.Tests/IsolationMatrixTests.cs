using Microsoft.EntityFrameworkCore;
using Npgsql;
using TenantInvoices.Data;
using static TenantInvoices.Tests.PostgresFixture;

namespace TenantInvoices.Tests;

public enum Layer { QueryFilter, RowLevelSecurity }

/// <summary>
/// Tenant A tries to reach tenant B's data in eight ways, with only one layer switched on at a time.
/// The expected results are the comparison table in the article.
/// Save checks are off here, so each layer is judged on its own.
/// </summary>
public sealed class IsolationMatrixTests(PostgresFixture postgres)
{
    [Theory]
    [InlineData("LINQ query without a tenant condition", Layer.QueryFilter, false)]
    [InlineData("LINQ query without a tenant condition", Layer.RowLevelSecurity, false)]
    [InlineData("ExecuteUpdate without a tenant condition", Layer.QueryFilter, false)]
    [InlineData("ExecuteUpdate without a tenant condition", Layer.RowLevelSecurity, false)]
    [InlineData("FromSql composed with LINQ", Layer.QueryFilter, false)]
    [InlineData("FromSql composed with LINQ", Layer.RowLevelSecurity, false)]
    [InlineData("IgnoreQueryFilters()", Layer.QueryFilter, true)]
    [InlineData("IgnoreQueryFilters()", Layer.RowLevelSecurity, false)]
    [InlineData("SqlQuery to a non-entity type", Layer.QueryFilter, true)]
    [InlineData("SqlQuery to a non-entity type", Layer.RowLevelSecurity, false)]
    [InlineData("ExecuteSql update", Layer.QueryFilter, true)]
    [InlineData("ExecuteSql update", Layer.RowLevelSecurity, false)]
    [InlineData("SaveChanges on an attached stub", Layer.QueryFilter, true)]
    [InlineData("SaveChanges on an attached stub", Layer.RowLevelSecurity, false)]
    [InlineData("Insert with another tenant's id", Layer.QueryFilter, true)]
    [InlineData("Insert with another tenant's id", Layer.RowLevelSecurity, false)]
    public async Task Crosses_the_tenant_boundary(string attempt, Layer layer, bool expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = layer is Layer.QueryFilter ? postgres.NoRlsConnection : postgres.AppConnection;
        await using var db = postgres.CreateContext(TenantA, connection, checkSaves: false);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // When row-level security is judged alone, the query filter is switched off everywhere.
        var invoices = layer is Layer.QueryFilter ? db.Invoices : db.Invoices.IgnoreQueryFilters();
        var victim = await VictimInvoiceId();

        var crossed = attempt switch
        {
            "LINQ query without a tenant condition" =>
                await invoices.AnyAsync(i => i.TenantId == TenantB, ct),

            "ExecuteUpdate without a tenant condition" =>
                await invoices.Where(i => i.Id == victim)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Void), ct) > 0,

            "FromSql composed with LINQ" =>
                await FromSql(db, layer).AnyAsync(i => i.TenantId == TenantB, ct),

            "IgnoreQueryFilters()" =>
                await db.Invoices.IgnoreQueryFilters().AnyAsync(i => i.TenantId == TenantB, ct),

            "SqlQuery to a non-entity type" =>
                (await db.Database.SqlQuery<Guid>($"SELECT tenant_id AS \"Value\" FROM invoices").ToListAsync(ct))
                    .Contains(TenantB),

            "ExecuteSql update" =>
                await db.Database.ExecuteSqlAsync($"UPDATE invoices SET status = 'Void' WHERE id = {victim}", ct) > 0,

            "SaveChanges on an attached stub" => await UpdateStub(db, victim),
            "Insert with another tenant's id" => await InsertForTenantB(db),
            _ => throw new ArgumentOutOfRangeException(nameof(attempt)),
        };

        Assert.Equal(expected, crossed);
        // The transaction rolls back, so attempts do not affect each other.
    }

    private static IQueryable<Invoice> FromSql(BillingDbContext db, Layer layer)
    {
        var query = db.Invoices.FromSql($"SELECT * FROM invoices");
        return layer is Layer.QueryFilter ? query : query.IgnoreQueryFilters();
    }

    // The stub claims to be tenant A's, but the primary key is tenant B's invoice.
    private static async Task<bool> UpdateStub(BillingDbContext db, Guid victim)
    {
        var stub = new Invoice { Id = victim, TenantId = TenantA, Number = "x" };
        db.Attach(stub);
        stub.Status = InvoiceStatus.Void;
        try
        {
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken) > 0;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;   // zero rows matched
        }
    }

    private static async Task<bool> InsertForTenantB(BillingDbContext db)
    {
        db.Customers.Add(new Customer { TenantId = TenantB, Name = "Planted by tenant A" });
        try
        {
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken) > 0;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "42501" })
        {
            return false;   // new row violates row-level security policy
        }
    }

    private Task<Guid> VictimInvoiceId() =>
        ScalarAsync<Guid>(postgres.AdminConnection, $"SELECT id FROM invoices WHERE tenant_id = '{TenantB}' LIMIT 1");
}
