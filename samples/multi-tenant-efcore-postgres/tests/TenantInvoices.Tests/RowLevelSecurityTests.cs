using Microsoft.EntityFrameworkCore;
using Npgsql;
using TenantInvoices.Data;
using static TenantInvoices.Tests.PostgresFixture;

namespace TenantInvoices.Tests;

/// <summary>The edges of row-level security: what it covers, what it does not, and how it fails.</summary>
public sealed class RowLevelSecurityTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_tenant_nothing_is_visible()
    {
        await using var db = postgres.CreateContext(tenant: null);
        Assert.Empty(await db.Invoices.IgnoreQueryFilters().ToListAsync(Ct));
        Assert.Equal(0, await ScalarAsync<long>(postgres.AppConnection, "SELECT count(*) FROM invoices"));
    }

    [Fact]
    public async Task Force_applies_the_policy_to_the_table_owner()
    {
        Assert.Equal(0, await ScalarAsync<long>(postgres.OwnerConnection, "SELECT count(*) FROM invoices"));
    }

    [Fact]
    public async Task Superusers_always_bypass_the_policy()
    {
        Assert.True(await ScalarAsync<long>(postgres.AdminConnection, "SELECT count(*) FROM invoices") >= 2);
    }

    [Fact]
    public async Task Every_table_with_a_tenant_id_has_forced_rls_and_a_policy()
    {
        var unprotected = await ScalarAsync<string>(postgres.AdminConnection, """
            SELECT coalesce(string_agg(c.relname, ', '), '')
            FROM pg_class c
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
            WHERE c.relkind IN ('r', 'p') AND c.relnamespace = 'public'::regnamespace
              AND NOT (c.relrowsecurity AND c.relforcerowsecurity
                       AND EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid))
            """);
        Assert.Equal("", unprotected);
    }

    [Fact]
    public async Task The_application_role_cannot_bypass_rls_and_owns_no_tables()
    {
        Assert.True(await ScalarAsync<bool>(postgres.AdminConnection, """
            SELECT NOT r.rolsuper AND NOT r.rolbypassrls
                   AND NOT EXISTS (SELECT 1 FROM pg_class c WHERE c.relowner = r.oid)
            FROM pg_roles r WHERE r.rolname = 'billing_app'
            """));
    }

    [Fact]
    public async Task Pooled_connections_do_not_carry_the_tenant_to_the_next_user()
    {
        var pool = new NpgsqlConnectionStringBuilder(postgres.AppConnection)
            { MaxPoolSize = 1, ApplicationName = "reset-on" }.ConnectionString;

        await using (var db = postgres.CreateContext(TenantA, pool))
            Assert.Single(await db.Invoices.ToListAsync(Ct));

        // Same physical connection, opened without the interceptor.
        Assert.Equal(0, await ScalarAsync<long>(pool, "SELECT count(*) FROM invoices"));
    }

    [Fact]
    public async Task No_Reset_On_Close_leaks_the_tenant_to_the_next_user()
    {
        var pool = new NpgsqlConnectionStringBuilder(postgres.AppConnection)
            { MaxPoolSize = 1, NoResetOnClose = true, ApplicationName = "reset-off" }.ConnectionString;

        await using (var db = postgres.CreateContext(TenantA, pool))
            Assert.Single(await db.Invoices.ToListAsync(Ct));

        Assert.Equal(1, await ScalarAsync<long>(pool, "SELECT count(*) FROM invoices"));
    }

    [Fact]
    public async Task Anyone_who_can_run_arbitrary_sql_can_choose_the_tenant()
    {
        // Row-level security stops forgotten conditions, not SQL injection: the setting is not a secret.
        Assert.True(await ScalarAsync<bool>(postgres.AppConnection, $"""
            BEGIN; SET LOCAL app.tenant_id = '{TenantB}';
            SELECT count(*) > 0 FROM invoices
            """));
    }

    [Fact]
    public async Task Without_nullif_a_reused_session_fails_instead_of_returning_no_rows()
    {
        await using var connection = new NpgsqlConnection(postgres.AppConnection);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "BEGIN; SET LOCAL app.other = 'x'; COMMIT";
        await command.ExecuteNonQueryAsync(Ct);

        command.CommandText = "SELECT current_setting('app.other', true)";
        Assert.Equal("", await command.ExecuteScalarAsync(Ct));

        command.CommandText = "SELECT current_setting('app.other', true)::uuid";
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct));
        Assert.Equal("22P02", error.SqlState);
    }

    [Fact]
    public async Task A_plain_foreign_key_accepts_another_tenants_row_and_a_composite_one_does_not()
    {
        await ExecuteAsync(postgres.OwnerConnection, """
            CREATE TABLE demo_notes (id int PRIMARY KEY, tenant_id uuid NOT NULL,
                customer_id uuid NOT NULL REFERENCES customers (id));
            ALTER TABLE demo_notes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE demo_notes FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON demo_notes
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            """);
        try
        {
            var customerOfB = await ScalarAsync<Guid>(postgres.AdminConnection,
                $"SELECT id FROM customers WHERE tenant_id = '{TenantB}' LIMIT 1");
            await using var db = postgres.CreateContext(TenantA);

            // Tenant A cannot see this customer, but the foreign key check can.
            Assert.False(await db.Customers.AnyAsync(c => c.Id == customerOfB, Ct));
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"INSERT INTO demo_notes VALUES (1, {TenantA}, {customerOfB})", Ct));

            db.Invoices.Add(new Invoice { Number = "INV-X", CustomerId = customerOfB, IssuedOn = new(2026, 12, 2) });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
            Assert.Equal("23503", ((PostgresException)error.InnerException!).SqlState);
        }
        finally
        {
            await ExecuteAsync(postgres.OwnerConnection, "DROP TABLE demo_notes");
        }
    }

    [Fact]
    public async Task A_view_bypasses_the_policy_unless_it_is_security_invoker()
    {
        // Created by an administrator, as often happens with reporting views.
        await ExecuteAsync(postgres.AdminConnection, """
            CREATE VIEW demo_plain AS SELECT * FROM invoices;
            CREATE VIEW demo_invoker WITH (security_invoker = true) AS SELECT * FROM invoices;
            GRANT SELECT ON demo_plain, demo_invoker TO billing_app;
            """);
        try
        {
            Assert.True(await ScalarAsync<long>(postgres.AppConnection, "SELECT count(*) FROM demo_plain") >= 2);
            Assert.Equal(0, await ScalarAsync<long>(postgres.AppConnection, "SELECT count(*) FROM demo_invoker"));
        }
        finally
        {
            await ExecuteAsync(postgres.AdminConnection, "DROP VIEW demo_plain, demo_invoker");
        }
    }
}
