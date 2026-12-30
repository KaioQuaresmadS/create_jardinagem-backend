namespace Creare.Api.Dtos;

public record ServiceOption(string Code, string Name, int DurationMinutes);
public record AppointmentSlot(string StartTime, string EndTime);
public record CreateAppointmentRequest(
    string Phone,
    string Address,
    string ServiceCode,
    DateOnly ServiceDate,
    TimeOnly StartTime,
    string PaymentMethod = "Pagar na hora");
public record RescheduleAppointmentRequest(DateOnly ServiceDate, TimeOnly StartTime);
public record AppointmentCreatedResponse(Guid Id, string Status, string Message);
