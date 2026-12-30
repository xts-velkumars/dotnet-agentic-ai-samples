using Microsoft.EntityFrameworkCore.Migrations;

namespace TenantInvoices.Tenancy;

public static class TenantRlsMigrationExtensions
{
    /// <summary>Adds the tenant policy to a table. Call it in the migration that creates the table.</summary>
    public static void EnableTenantRowLevelSecurity(this MigrationBuilder migration, string table)
    {
        // NULLIF matters: once a session has used a custom setting, resetting it
        // gives '' instead of NULL, and ''::uuid is an error rather than "no rows".
        migration.Sql($"""
            ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
            ALTER TABLE {table} FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON {table}
                USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
            """);
    }

    public static void DisableTenantRowLevelSecurity(this MigrationBuilder migration, string table) =>
        migration.Sql($"""
            DROP POLICY tenant_isolation ON {table};
            ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE {table} DISABLE ROW LEVEL SECURITY;
            """);
}
