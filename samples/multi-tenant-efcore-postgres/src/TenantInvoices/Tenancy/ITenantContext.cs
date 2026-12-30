namespace TenantInvoices.Tenancy;

/// <summary>Marks an entity as belonging to exactly one tenant.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

/// <summary>The tenant of the current unit of work. Null means "no tenant", never "all tenants".</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Reads the tenant from the validated access token, never from a header, route or body.</summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public Guid? TenantId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst("tenant_id")?.Value, out var id) ? id : null;
}

/// <summary>For background jobs, tests and tools that already know which tenant they work for.</summary>
public sealed record FixedTenantContext(Guid? TenantId) : ITenantContext;
