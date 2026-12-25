namespace TallyTheRoom.Data.Entities;

/// <summary>Every business table implements this; AppDbContext then filters and guards it by organisation.</summary>
public interface IOrgScoped
{
    Guid OrgId { get; set; }
}
