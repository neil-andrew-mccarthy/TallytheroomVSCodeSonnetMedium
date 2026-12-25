using TallyTheRoom.Data;

namespace TallyTheRoom.Api.Auth;

public sealed class HttpTenantContext(IHttpContextAccessor accessor) : TenantContext
{
    public const string OrgClaim = "org_id";

    public override Guid? OrgId =>
        base.OrgId
        ?? (Guid.TryParse(accessor.HttpContext?.User.FindFirst(OrgClaim)?.Value, out var id) ? id : null);
}
