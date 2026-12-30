using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TenantInvoices.Data;
using TenantInvoices.Tenancy;
using static TenantInvoices.Tests.PostgresFixture;

namespace TenantInvoices.Tests;

/// <summary>Both layers together, through the model, the save checks and the real HTTP pipeline.</summary>
public sealed class ApplicationTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_tenant_owned_entity_has_the_tenant_filter()
    {
        await using var db = postgres.CreateContext(TenantA);
        var missing = db.Model.GetEntityTypes()
            .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType))
            .Where(t => t.FindDeclaredQueryFilter(BillingDbContext.TenantFilter) is null)
            .Select(t => t.ClrType.Name);
        Assert.Empty(missing);
    }

    [Fact]
    public async Task Saving_stamps_the_current_tenant()
    {
        await using var db = postgres.CreateContext(TenantA);
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        var customer = new Customer { Name = "New customer" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(TenantA, customer.TenantId);
    }

    [Fact]
    public async Task Saving_a_row_for_another_tenant_or_without_a_tenant_throws()
    {
        await using var db = postgres.CreateContext(TenantA);
        db.Customers.Add(new Customer { TenantId = TenantB, Name = "Wrong tenant" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));

        await using var none = postgres.CreateContext(tenant: null);
        none.Customers.Add(new Customer { Name = "No tenant" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Two_tenants_can_use_the_same_invoice_number()
    {
        foreach (var tenant in new[] { TenantA, TenantB })
        {
            await using var db = postgres.CreateContext(tenant);
            Assert.Equal(1, await db.Invoices.CountAsync(i => i.Number == "INV-1", Ct));
        }
    }

    [Fact]
    public async Task HasPrefix_translates_to_the_leakproof_function()
    {
        await using var db = postgres.CreateContext(TenantA);
        var query = db.Invoices.Where(i => BillingDbContext.HasPrefix(i.Number, "INV"));
        Assert.Contains("starts_with(", query.ToQueryString());
        Assert.Equal(1, await query.CountAsync(Ct));
    }

    [Fact]
    public async Task The_api_returns_only_the_callers_invoices()
    {
        await using var app = CreateApp();
        var invoiceOfB = await ScalarAsync<Guid>(postgres.AdminConnection,
            $"SELECT id FROM invoices WHERE tenant_id = '{TenantB}' LIMIT 1");

        using var clientA = ClientFor(app, TenantA);
        var list = await clientA.GetFromJsonAsync<List<InvoiceSummary>>("/invoices", Ct);
        Assert.Equal("Northwind Traders", Assert.Single(list!).Customer);
        Assert.Equal(HttpStatusCode.NotFound, (await clientA.GetAsync($"/invoices/{invoiceOfB}", Ct)).StatusCode);

        using var clientB = ClientFor(app, TenantB);
        Assert.Equal(HttpStatusCode.OK, (await clientB.GetAsync($"/invoices/{invoiceOfB}", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_api_rejects_callers_without_a_tenant()
    {
        await using var app = CreateApp();
        using var anonymous = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/invoices", Ct)).StatusCode);
        using var noTenant = ClientFor(app, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await noTenant.GetAsync("/invoices", Ct)).StatusCode);
    }

    private WebApplicationFactory<Program> CreateApp() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Billing", postgres.AppConnection);
            host.ConfigureTestServices(services => services
                .AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", null));
        });

    private static HttpClient ClientFor(WebApplicationFactory<Program> app, Guid? tenant)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Tenant", tenant?.ToString() ?? "none");
        return client;
    }

    /// <summary>Stands in for token validation only. It exists in the test project, never in the API.</summary>
    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Tenant", out var tenant))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity("Test");
            if (Guid.TryParse(tenant, out _))
                identity.AddClaim(new Claim("tenant_id", tenant!));
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), "Test")));
        }
    }
}
