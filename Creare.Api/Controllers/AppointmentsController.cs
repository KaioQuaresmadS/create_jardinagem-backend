using Creare.Api.Data;
using Creare.Api.Dtos;
using Creare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Creare.Api.Controllers;

[ApiController]
[Route("api/appointments")]
public class AppointmentsController(BookingService booking, CreareDbContext db) : ControllerBase
{
    [HttpGet("availability")]
    public async Task<ActionResult<IReadOnlyList<AppointmentSlot>>> Availability([FromQuery] DateOnly date, [FromQuery] int durationMinutes)
    {
        if (!BookingService.IsBookableDate(date)) return Ok(Array.Empty<AppointmentSlot>());
        return Ok(await booking.GetAvailableSlots(date, durationMinutes));
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Create(CreateAppointmentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Length > 30 ||
            string.IsNullOrWhiteSpace(request.Address) || request.Address.Length > 300 ||
            request.PaymentMethod is not ("Pix" or "Pagar na hora"))
            return ValidationProblem("Confira telefone e endereço.");

        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var name = User.FindFirstValue(ClaimTypes.Name)!;
        var email = User.FindFirstValue(ClaimTypes.Email)!;
        var appointment = await booking.Create(request, subject, name, email);
        if (appointment is null)
            return Conflict(new { message = "Esse horário não está mais disponível. Escolha outro horário." });

        return Created($"/api/appointments/{appointment.Id}", new AppointmentCreatedResponse(
            appointment.Id, appointment.Status, "Recebemos seu pedido. Vamos confirmar a visita em breve."));
    }

    [HttpGet("mine")]
    [Authorize]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var email = User.FindFirstValue(ClaimTypes.Email)!.Trim().ToLowerInvariant();
        var items = await db.Appointments.AsNoTracking()
            .Where(item => item.GoogleSubject == subject || item.CustomerEmail == email)
            .OrderBy(item => item.ServiceDate).ThenBy(item => item.StartTime)
            .Select(item => new
            {
                item.Id, item.ServiceName, item.ServiceDate, item.StartTime,
                item.DurationMinutes, item.Status, item.PaymentStatus, item.PaymentMethod, item.Price,
                CanReschedule = item.ServiceDate >= BookingService.Today && !BookingService.IsTerminalStatus(item.Status)
            })
            .ToListAsync(cancellationToken);
        return Ok(items);
    }

    [HttpPost("{id:guid}/reschedule")]
    [Authorize]
    public async Task<IActionResult> Reschedule(Guid id, RescheduleAppointmentRequest request)
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var appointment = await db.Appointments.SingleOrDefaultAsync(item => item.Id == id && item.GoogleSubject == subject);
        if (appointment is null) return NotFound(new { message = "Agendamento não encontrado." });
        if (BookingService.IsTerminalStatus(appointment.Status) || appointment.ServiceDate < BookingService.Today)
            return Conflict(new { message = "Este agendamento não pode ser remarcado pelo cliente." });
        if (BookingService.WeekStart(appointment.ServiceDate) == BookingService.WeekStart(request.ServiceDate))
            return BadRequest(new { message = "A nova data precisa ser de segunda a sexta e ficar em outra semana." });

        var updated = await booking.Reschedule(appointment, request.ServiceDate, request.StartTime);
        if (!updated) return Conflict(new { message = "A data ou o horário escolhido não está disponível." });
        return Ok(new { appointment.Id, appointment.ServiceDate, appointment.StartTime, appointment.Status,
            message = "Pedido de remarcação recebido. O horário antigo foi liberado após reservar o novo." });
    }
}
