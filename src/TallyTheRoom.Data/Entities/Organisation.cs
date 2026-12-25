namespace TallyTheRoom.Data.Entities;

public class Organisation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public string BrandColour { get; set; } = "#6366F1";
    public string? LogoUrl { get; set; }
    public required string SenderName { get; set; }
    public string Timezone { get; set; } = "Europe/London";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
