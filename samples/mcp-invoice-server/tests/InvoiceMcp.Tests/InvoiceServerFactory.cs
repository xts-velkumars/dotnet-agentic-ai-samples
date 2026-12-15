using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using InvoiceMcp.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace InvoiceMcp.Tests;

/// <summary>
/// Hosts the real server in memory. Only token validation is swapped:
/// tests sign their own tokens instead of calling a real identity provider.
/// </summary>
public sealed class InvoiceServerFactory : WebApplicationFactory<Program>
{
    private const string Issuer = "https://test-issuer";
    private const string Audience = "api://invoices-test";
    private static readonly SymmetricSecurityKey SigningKey =
        new(Encoding.UTF8.GetBytes("test-signing-key-that-is-long-enough-for-hmac-sha256"));

    public InMemoryInvoiceStore Store { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Auth:Authority", Issuer);
        builder.UseSetting("Auth:Audience", Audience);
        builder.UseSetting("Mcp:PublicUrl", "http://localhost/mcp");

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IInvoiceStore>(Store);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                options.ConfigurationManager = null;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = Issuer,
                    ValidAudience = Audience,
                    IssuerSigningKey = SigningKey,
                };
            });
        });
    }

    public static string CreateToken(string tenantId, string userId, string scopes) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: [new Claim("tid", tenantId), new Claim("oid", userId), new Claim("scp", scopes)],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256)));

    public async Task<McpClient> ConnectAsync(string tenantId, string scopes, McpClientHandlers? handlers = null)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Authorization =
            new("Bearer", CreateToken(tenantId, $"user-{tenantId}", scopes));

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/mcp") },
            http, ownsHttpClient: true);

        return await McpClient.CreateAsync(transport, new McpClientOptions { Handlers = handlers ?? new() },
            cancellationToken: TestContext.Current.CancellationToken);
    }
}
