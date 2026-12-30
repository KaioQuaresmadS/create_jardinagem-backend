namespace Creare.Api.Models;

public class QuoteRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string CustomerName { get; set; }
    public required string CustomerEmail { get; set; }
    public required string Phone { get; set; }
    public required string Description { get; set; }
    public string Status { get; set; } = "Aguardando resposta";
    public decimal? Price { get; set; }
    public int? DurationMinutes { get; set; }
    public DateOnly? ResponseDeadline { get; set; }
    public string? ResponseMessage { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<QuotePhoto> Photos { get; set; } = [];
}

public class QuotePhoto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuoteRequestId { get; set; }
    public required string FileName { get; set; }
    public QuoteRequest? QuoteRequest { get; set; }
}
