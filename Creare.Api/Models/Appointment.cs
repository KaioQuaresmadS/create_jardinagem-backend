namespace Creare.Api.Models;

public class Appointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string GoogleSubject { get; set; }
    public required string CustomerName { get; set; }
    public required string CustomerEmail { get; set; }
    public required string Phone { get; set; }
    public required string Address { get; set; }
    public required string ServiceCode { get; set; }
    public required string ServiceName { get; set; }
    public DateOnly ServiceDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public int DurationMinutes { get; set; }
    public string Status { get; set; } = "Solicitado";
    public string PaymentStatus { get; set; } = "Pendente";
    public string PaymentMethod { get; set; } = "Pagar na hora";
    public decimal? Price { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
