using System.Security.Claims;

namespace InvoiceMcp.Data;

/// <summary>
/// The only place the tenant comes from: the validated access token.
/// Never from a tool argument the model can fill in.
/// </summary>
public sealed class TenantContext(IHttpContextAccessor accessor)
{
    private ClaimsPrincipal User =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("No HTTP context.");

    public string TenantId =>
        User.FindFirst("tid")?.Value ?? throw new UnauthorizedAccessException("Token has no tenant.");

    public string UserId =>
        User.FindFirst("oid")?.Value ?? throw new UnauthorizedAccessException("Token has no user id.");
}
