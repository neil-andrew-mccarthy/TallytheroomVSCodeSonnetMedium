namespace TallyTheRoom.Data;

public interface ITenantContext
{
    /// <summary>The organisation in scope, or null when there is none yet.</summary>
    Guid? OrgId { get; }

    /// <summary>Sets the organisation where there is no signed-in user: public pages, webhooks, the worker.</summary>
    void Use(Guid orgId);
}

public class TenantContext : ITenantContext
{
    private Guid? _orgId;
    public virtual Guid? OrgId => _orgId;
    public void Use(Guid orgId) => _orgId = orgId;
}
