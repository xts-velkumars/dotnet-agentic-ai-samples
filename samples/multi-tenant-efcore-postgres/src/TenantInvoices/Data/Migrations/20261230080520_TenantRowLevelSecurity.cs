using Microsoft.EntityFrameworkCore.Migrations;
using TenantInvoices.Tenancy;

#nullable disable

namespace TenantInvoices.Data.Migrations
{
    /// <inheritdoc />
    public partial class TenantRowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnableTenantRowLevelSecurity("customers");
            migrationBuilder.EnableTenantRowLevelSecurity("invoices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity("invoices");
            migrationBuilder.DisableTenantRowLevelSecurity("customers");
        }
    }
}
