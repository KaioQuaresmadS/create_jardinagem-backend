namespace Creare.Api.Models;

public class PortfolioItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Title { get; set; }
    public required string Category { get; set; }
    public required string Description { get; set; }
    public required string PhotoFileName { get; set; }
    public int DisplayOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
