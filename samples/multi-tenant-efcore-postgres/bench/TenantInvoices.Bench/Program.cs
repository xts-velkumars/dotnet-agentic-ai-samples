// Measures what each isolation layer costs, on one million synthetic invoices:
// one large tenant with 500,000 and one thousand small tenants with 500 each.
// Numbers from one machine compare the layers with each other; they are not a capacity plan.
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TenantInvoices.Data;
using TenantInvoices.Tenancy;
using Testcontainers.PostgreSql;

var large = Guid.Parse("00000000-0000-0000-0000-000000000001");
var small = Guid.Parse("00000000-0000-0000-0000-000000000002");

await using var container =
    new PostgreSqlBuilder(Environment.GetEnvironmentVariable("POSTGRES_IMAGE") ?? "postgres:19").Build();
await container.StartAsync();
await Prepare();

(string Name, string Role, bool Filter, bool SetTenant)[] setups =
[
    ("Query filter only", "billing_no_rls", true, false),
    ("RLS only", "billing_app", false, true),
    ("Query filter + RLS", "billing_app", true, true),
];
(string Name, Guid Tenant, int Runs, Func<IQueryable<Invoice>, IQueryable<Invoice>> Query)[] queries =
[
    ("Latest 25, small tenant", small, 1000, q => q.OrderByDescending(i => i.IssuedOn).Take(25)),
    ("Latest 25, large tenant", large, 1000, q => q.OrderByDescending(i => i.IssuedOn).Take(25)),
    ("Number prefix (LIKE), small tenant", small, 200, q => q.Where(i => i.Number.StartsWith("INV-499"))),
    ("Number prefix (LIKE), large tenant", large, 40, q => q.Where(i => i.Number.StartsWith("INV-4999"))),
    ("Number prefix (starts_with), large tenant", large, 200, q => q.Where(i => BillingDbContext.HasPrefix(i.Number, "INV-4999"))),
];

Console.WriteLine("| Query | Setup | Median ms | p95 ms |\n| --- | --- | ---: | ---: |");
foreach (var query in queries)
{
    var samples = setups.ToDictionary(s => s.Name, _ => new List<double>());
    var warmup = query.Runs / 10;
    for (var run = 0; run < query.Runs + warmup; run++)
    {
        foreach (var setup in setups)   // interleaved, so drift affects every setup equally
        {
            await using var db = CreateContext(setup.Role, query.Tenant, setup.SetTenant);
            var source = db.Invoices.AsNoTracking();
            if (!setup.Filter) source = source.IgnoreQueryFilters();
            var start = Stopwatch.GetTimestamp();
            await query.Query(source).ToListAsync();
            if (run >= warmup)
                samples[setup.Name].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
    foreach (var (name, values) in samples)
    {
        values.Sort();
        Console.WriteLine($"| {query.Name} | {name} | {values[values.Count / 2]:F2} | {values[(int)(values.Count * .95)]:F2} |");
    }
}

string Connection(string role) =>
    new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Username = role, Password = "bench" }.ConnectionString;

BillingDbContext CreateContext(string role, Guid? tenant, bool setTenant)
{
    var context = new FixedTenantContext(tenant);
    var options = new DbContextOptionsBuilder<BillingDbContext>()
        .UseNpgsql(Connection(role)).UseSnakeCaseNamingConvention();
    if (setTenant) options.AddInterceptors(new TenantConnectionInterceptor(context));
    return new BillingDbContext(options.Options, context);
}

async Task Prepare()
{
    await Execute(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "roles.sql")) + """
        ALTER ROLE billing_owner PASSWORD 'bench';
        ALTER ROLE billing_app PASSWORD 'bench';
        CREATE ROLE billing_no_rls LOGIN BYPASSRLS PASSWORD 'bench' IN ROLE billing_app;
        """);
    await using (var owner = CreateContext("billing_owner", null, false))
        await owner.Database.MigrateAsync();

    await Execute("""
        CREATE FUNCTION pg_temp.tid(t int) RETURNS uuid LANGUAGE sql IMMUTABLE
            AS $$ SELECT ('00000000-0000-0000-0000-' || lpad(t::text, 12, '0'))::uuid $$;
        CREATE FUNCTION pg_temp.cid(t int, c int) RETURNS uuid LANGUAGE sql IMMUTABLE
            AS $$ SELECT ('00000000-0000-0000-0001-' || lpad(((t - 1) * 100 + c)::text, 12, '0'))::uuid $$;
        INSERT INTO customers (id, tenant_id, name)
            SELECT pg_temp.cid(t, c), pg_temp.tid(t), 'Customer ' || c
            FROM generate_series(1, 1001) t, generate_series(0, 99) c;
        INSERT INTO invoices (id, tenant_id, number, customer_id, issued_on, total, status)
            SELECT gen_random_uuid(), pg_temp.tid(t), 'INV-' || n, pg_temp.cid(t, n % 100),
                   date '2026-12-01' - n % 1000, 100 + n % 900, 'Issued'
            FROM (SELECT 1 AS t, n FROM generate_series(1, 500000) n
                  UNION ALL
                  SELECT t, n FROM generate_series(2, 1001) t, generate_series(1, 500) n) s;
        CREATE INDEX ix_invoices_number_prefix ON invoices (tenant_id, number varchar_pattern_ops);
        """);
    await Execute("VACUUM ANALYZE");
}

async Task Execute(string sql)
{
    await using var connection = new NpgsqlConnection(container.GetConnectionString());
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 300 };
    await command.ExecuteNonQueryAsync();
}
