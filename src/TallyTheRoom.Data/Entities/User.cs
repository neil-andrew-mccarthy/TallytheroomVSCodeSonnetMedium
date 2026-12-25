namespace TallyTheRoom.Data.Entities;

public enum UserRole { Admin, Staff }

public class User : IOrgScoped
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public Organisation? Organisation { get; set; }
    /// <summary>Stored trimmed and lower-case.</summary>
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
