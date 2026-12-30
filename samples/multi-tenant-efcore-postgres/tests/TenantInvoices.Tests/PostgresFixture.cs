using Microsoft.EntityFrameworkCore;
using Npgsql;
using TenantInvoices.Data;
using TenantInvoices.Tenancy;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(TenantInvoices.Tests.PostgresFixture))]

namespace TenantInvoices.Tests;

/// <summary>A real PostgreSQL with the real roles and migrations. Set POSTGRES_IMAGE to test another version.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public static readonly Guid TenantA = new("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid TenantB = new("bbbbbbbb-0000-0000-0000-000000000001");

    private readonly PostgreSqlContainer _container =
        new PostgreSqlBuilder(Environment.GetEnvironmentVariable("POSTGRES_IMAGE") ?? "postgres:19").Build();

    public string AdminConnection => _container.GetConnectionString();
    public string AppConnection => For("billing_app");
    public string OwnerConnection => For("billing_owner");

    /// <summary>Same rights as the app but skips the policies, so tests can see what query filters do alone.</summary>
    public string NoRlsConnection => For("billing_no_rls");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        var roles = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "roles.sql"));
        await ExecuteAsync(AdminConnection, roles + """
            ALTER ROLE billing_owner PASSWORD 'test';
            ALTER ROLE billing_app PASSWORD 'test';
            CREATE ROLE billing_no_rls LOGIN BYPASSRLS PASSWORD 'test' IN ROLE billing_app;
            """);

        await using (var owner = CreateContext(null, OwnerConnection))
            await owner.Database.MigrateAsync();

        foreach (var (tenant, name) in new[] { (TenantA, "Northwind Traders"), (TenantB, "Contoso Retail") })
        {
            await using var db = CreateContext(tenant);
            var customer = new Customer { Name = name };
            db.Customers.Add(customer);
            db.Invoices.Add(new Invoice
            {
                Number = "INV-1", Customer = customer, IssuedOn = new(2026, 12, 1),
                Total = 1180, Status = InvoiceStatus.Issued,
            });
            await db.SaveChangesAsync();
        }
    }

    /// <summary>The context exactly as the API registers it.</summary>
    public BillingDbContext CreateContext(Guid? tenant, string? connection = null, bool checkSaves = true)
    {
        var context = new FixedTenantContext(tenant);
        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseNpgsql(connection ?? AppConnection)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new TenantConnectionInterceptor(context));
        if (checkSaves)
            options.AddInterceptors(new TenantSaveChangesInterceptor(context));
        return new BillingDbContext(options.Options, context);
    }

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private string For(string role) =>
        new NpgsqlConnectionStringBuilder(AdminConnection) { Username = role, Password = "test" }.ConnectionString;
}
