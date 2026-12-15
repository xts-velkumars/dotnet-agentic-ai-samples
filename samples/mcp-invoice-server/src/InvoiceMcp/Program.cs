using System.Threading.RateLimiting;
using InvoiceMcp.Data;
using InvoiceMcp.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.AspNetCore.Authentication;

var builder = WebApplication.CreateBuilder(args);

var authority = builder.Configuration["Auth:Authority"]!;   // e.g. your Entra ID tenant
var audience  = builder.Configuration["Auth:Audience"]!;    // the API's App ID URI
var serverUrl = builder.Configuration["Mcp:PublicUrl"]!;    // e.g. https://invoices-mcp.example.com/mcp

// 1. Authentication: validate bearer tokens, and let the MCP handler publish
//    Protected Resource Metadata so clients can discover the authorization server.
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.Audience = audience;
        options.MapInboundClaims = false;
    })
    .AddMcp(options =>
    {
        options.ResourceMetadata = new()
        {
            Resource = serverUrl,
            AuthorizationServers = { authority },
            ScopesSupported = ["invoices.read", "invoices.write"],
        };
    });

// 2. Authorization: one policy per capability, not per tool.
//    Entra ID puts all delegated scopes in ONE space-separated "scp" claim, so split it.
static bool HasAnyScope(AuthorizationHandlerContext ctx, params string[] scopes) =>
    ctx.User.FindAll("scp").SelectMany(c => c.Value.Split(' ')).Intersect(scopes).Any();

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("invoices.read",  p => p.RequireAssertion(ctx => HasAnyScope(ctx, "invoices.read", "invoices.write")))
    .AddPolicy("invoices.write", p => p.RequireAssertion(ctx => HasAnyScope(ctx, "invoices.write")));

// 3. Per-user rate limiting. Agents retry and loop; your database should not pay for it.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("per-user", ctx => RateLimitPartition.GetTokenBucketLimiter(
        ctx.User.FindFirst("oid")?.Value ?? "anonymous",
        _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 30,
            TokensPerPeriod = 30,
            ReplenishmentPeriod = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

builder.Services.AddDataProtection();
builder.Services.AddSingleton<IInvoiceStore, InMemoryInvoiceStore>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<TenantContext>();

// 4. The MCP server: stateless Streamable HTTP (the 2.x default, stated explicitly).
builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .AddAuthorizationFilters()
    .WithTools<InvoiceTools>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapMcp("/mcp")
   .RequireAuthorization("invoices.read")
   .RequireRateLimiting("per-user");

app.Run();
