using Creare.Api.Data;
using Creare.Api.Models;
using Creare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Controllers;

public record UpdateAppointmentStatusRequest(string Status);
public record UpdateAppointmentScheduleRequest(DateOnly ServiceDate, TimeOnly StartTime);
public record AdminAppointmentRequest(string CustomerName, string CustomerEmail, string Phone, string Address,
    string ServiceCode, DateOnly ServiceDate, TimeOnly StartTime, string PaymentMethod = "Pagar na hora");
public record UpdateAppointmentPaymentRequest(decimal Price, bool Paid);

[ApiController]
[Route("api/admin/appointments")]
[Authorize(Policy = "AdminOnly")]
public class AdminAppointmentsController(CreareDbContext db, BookingService booking) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var appointments = await db.Appointments.AsNoTracking()
            .OrderBy(item => item.ServiceDate).ThenBy(item => item.StartTime)
            .Select(item => new
            {
                item.Id, item.CustomerName, item.CustomerEmail, item.Phone, item.Address,
                item.ServiceCode, item.ServiceName, item.ServiceDate, item.StartTime, item.DurationMinutes,
                item.Status, item.PaymentStatus, item.PaymentMethod, item.Price, item.PaidAtUtc
            })
            .ToListAsync(cancellationToken);
        return Ok(appointments);
    }

    [HttpPost]
    public async Task<IActionResult> Create(AdminAppointmentRequest request)
    {
        if (!IsValid(request)) return ValidationProblem("Confira nome, e-mail, telefone e endereço do cliente.");
        var appointment = await booking.CreateByAdmin(request.CustomerName, request.CustomerEmail, request.Phone,
            request.Address, request.ServiceCode, request.ServiceDate, request.StartTime, request.PaymentMethod);
        if (appointment is null) return Conflict(new { message = "A data ou o horário não está disponível para esse serviço." });
        return Created($"/api/admin/appointments/{appointment.Id}", appointment);
    }

    [HttpGet("{id:guid}/availability")]
    public async Task<IActionResult> Availability(Guid id, [FromQuery] DateOnly date, [FromQuery] int? durationMinutes, CancellationToken cancellationToken)
    {
        var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (appointment is null) return NotFound(new { message = "Pedido não encontrado." });
        var duration = durationMinutes is >= 30 and <= 1440 ? durationMinutes.Value : appointment.DurationMinutes;
        return Ok(await booking.GetAvailableSlots(date, duration, appointment.Id));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, UpdateAppointmentStatusRequest request, CancellationToken cancellationToken)
    {
        if (request.Status is not ("Confirmado" or "Cancelado" or "Concluído"))
            return BadRequest(new { message = "Status inválido." });

        var appointment = await db.Appointments.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (appointment is null) return NotFound(new { message = "Pedido não encontrado." });
        if (BookingService.IsTerminalStatus(appointment.Status))
            return Conflict(new { message = "Este pedido não pode mais ser alterado." });
        if (request.Status == "Concluído" &&
            (appointment.Status != "Confirmado" || appointment.ServiceDate > BookingService.Today))
            return Conflict(new { message = "Só é possível concluir uma visita confirmada que já aconteceu." });

        appointment.Status = request.Status;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { appointment.Id, appointment.Status });
    }

    [HttpPatch("{id:guid}/schedule")]
    public async Task<IActionResult> ChangeSchedule(Guid id, UpdateAppointmentScheduleRequest request)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(item => item.Id == id);
        if (appointment is null) return NotFound(new { message = "Pedido não encontrado." });
        if (BookingService.IsTerminalStatus(appointment.Status))
            return Conflict(new { message = "Visitas concluídas ou canceladas não podem ser remarcadas." });

        var updated = await booking.AdminReschedule(appointment, request.ServiceDate, request.StartTime);
        if (!updated) return Conflict(new { message = "A data ou o horário escolhido não está disponível." });
        return Ok(new { appointment.Id, appointment.ServiceDate, appointment.StartTime, appointment.Status });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, AdminAppointmentRequest request)
    {
        if (!IsValid(request)) return ValidationProblem("Confira nome, e-mail, telefone e endereço do cliente.");
        var appointment = await db.Appointments.SingleOrDefaultAsync(item => item.Id == id);
        if (appointment is null) return NotFound(new { message = "Visita não encontrada." });
        if (BookingService.IsTerminalStatus(appointment.Status))
            return Conflict(new { message = "Visitas concluídas ou canceladas não podem ser alteradas." });
        var updated = await booking.AdminUpdate(appointment, request.CustomerName, request.CustomerEmail,
            request.Phone, request.Address, request.ServiceCode, request.ServiceDate, request.StartTime, request.PaymentMethod);
        if (!updated) return Conflict(new { message = "A data ou o horário não está disponível para esse serviço." });
        return Ok(appointment);
    }

    [HttpPatch("{id:guid}/payment")]
    public async Task<IActionResult> UpdatePayment(Guid id, UpdateAppointmentPaymentRequest request, CancellationToken cancellationToken)
    {
        if (request.Price < 0 || request.Price > 1_000_000 || (request.Paid && request.Price <= 0))
            return BadRequest(new { message = "Informe um valor válido. Um pagamento recebido precisa ter valor maior que zero." });
        var appointment = await db.Appointments.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (appointment is null) return NotFound(new { message = "Visita não encontrada." });

        appointment.Price = decimal.Round(request.Price, 2);
        appointment.PaymentStatus = request.Paid ? "Pago" : "Pendente";
        appointment.PaidAtUtc = request.Paid ? appointment.PaidAtUtc ?? DateTime.UtcNow : null;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new
        {
            appointment.Id, appointment.ServiceName, appointment.ServiceDate, appointment.StartTime,
            appointment.DurationMinutes, appointment.Status, appointment.PaymentStatus, appointment.Price, appointment.PaidAtUtc
        });
    }

    private static bool IsValid(AdminAppointmentRequest request) =>
        !string.IsNullOrWhiteSpace(request.CustomerName) && request.CustomerName.Length <= 120 &&
        !string.IsNullOrWhiteSpace(request.CustomerEmail) && request.CustomerEmail.Length <= 254 &&
        new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.CustomerEmail) &&
        !string.IsNullOrWhiteSpace(request.Phone) && request.Phone.Length <= 30 &&
        !string.IsNullOrWhiteSpace(request.Address) && request.Address.Length <= 300 &&
        request.PaymentMethod is "Pix" or "Pagar na hora";
}
