using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using TenantInvoices.Data;
using TenantInvoices.Tenancy;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = builder.Configuration["Auth:Authority"];
        options.Audience = builder.Configuration["Auth:Audience"];
        options.MapInboundClaims = false;
    });
builder.Services.AddAuthorization(options =>
    options.AddPolicy("tenant", p => p.RequireAuthenticatedUser().RequireClaim("tenant_id")));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddScoped<TenantConnectionInterceptor>();
builder.Services.AddScoped<TenantSaveChangesInterceptor>();

builder.Services.AddDbContext<BillingDbContext>((services, options) => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Billing"))   // the billing_app role
    .UseSnakeCaseNamingConvention()
    .AddInterceptors(
        services.GetRequiredService<TenantConnectionInterceptor>(),
        services.GetRequiredService<TenantSaveChangesInterceptor>()));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

var invoices = app.MapGroup("/invoices").RequireAuthorization("tenant");

// No tenant in the query: the filter and the policy both add it.
invoices.MapGet("/", (BillingDbContext db, CancellationToken ct) =>
    db.Invoices
        .OrderByDescending(i => i.IssuedOn)
        .Take(25)
        .Select(i => new InvoiceSummary(i.Id, i.Number, i.Customer!.Name, i.IssuedOn, i.Total, i.Status.ToString()))
        .ToListAsync(ct));

invoices.MapGet("/{id:guid}", async (Guid id, BillingDbContext db, CancellationToken ct) =>
    await db.Invoices
        .Where(i => i.Id == id)
        .Select(i => new InvoiceSummary(i.Id, i.Number, i.Customer!.Name, i.IssuedOn, i.Total, i.Status.ToString()))
        .SingleOrDefaultAsync(ct) is { } invoice
            ? Results.Ok(invoice)
            : Results.NotFound());   // another tenant's id looks exactly like an unknown id

app.Run();

public sealed record InvoiceSummary(Guid Id, string Number, string Customer, DateOnly IssuedOn, decimal Total, string Status);
public partial class Program;
