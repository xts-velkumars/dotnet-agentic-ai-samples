# Multi-tenant invoices with EF Core and PostgreSQL

One shared schema, two layers of tenant isolation: EF Core named query filters and PostgreSQL row-level security.
The tests attack each layer on its own, so you can see what each one stops.

## What is inside

| Path | What it does |
| --- | --- |
| `db/roles.sql` | An owner role for migrations and an application role that cannot bypass the policies |
| `src/TenantInvoices/Tenancy` | Tenant context, connection interceptor, save checks, migration helper |
| `src/TenantInvoices/Data` | Entities, `BillingDbContext`, migrations |
| `tests/TenantInvoices.Tests` | Isolation matrix, row-level security edge cases, API tests |
| `bench/TenantInvoices.Bench` | Cost of each layer on one million synthetic invoices |

## Run the tests

You need the .NET 10 SDK and Docker. Testcontainers starts PostgreSQL for you.

```bash
dotnet test
POSTGRES_IMAGE=postgres:18 dotnet test     # another PostgreSQL version
dotnet run -c Release --project bench/TenantInvoices.Bench
```

## Add a new tenant-owned table

1. Implement `ITenantOwned` on the entity.
2. Add the named `Tenant` query filter in `BillingDbContext`.
3. Call `migrationBuilder.EnableTenantRowLevelSecurity("table")` in the migration that creates it.

Forget step 2 or 3 and a test fails.

All data is synthetic.
