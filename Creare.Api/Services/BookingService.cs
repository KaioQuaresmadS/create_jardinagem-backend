using Creare.Api.Data;
using Creare.Api.Dtos;
using Creare.Api.Models;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Creare.Api.Services;

public class BookingService(CreareDbContext db)
{
    // Catálogo inicial; o painel administrativo poderá torná-lo configurável.
    public static readonly ServiceOption[] Catalog =
    [
        new("manutencao", "Manutenção de jardim", 90),
        new("plantio", "Plantio e renovação", 120),
        new("poda", "Poda e limpeza", 60)
    ];

    private static readonly TimeOnly Opening = new(7, 0);
    private static readonly TimeOnly Closing = new(18, 0);
    private static readonly TimeSpan ServiceInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan SlotStep = TimeSpan.FromMinutes(30);
    private static readonly TimeZoneInfo ServiceTimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    public static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ServiceTimeZone));
    private static DateTime ServiceLocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ServiceTimeZone);

    public async Task<IReadOnlyList<AppointmentSlot>> GetAvailableSlots(DateOnly date, int durationMinutes, Guid? excludeAppointmentId = null)
    {
        if (!IsBookableDate(date) || durationMinutes is < 30 or > 600) return [];

        var allAppointments = await db.Appointments.AsNoTracking()
            .Where(item => item.ServiceDate == date &&
                (!excludeAppointmentId.HasValue || item.Id != excludeAppointmentId.Value))
            .Select(item => new { item.StartTime, item.DurationMinutes, item.Status })
            .ToListAsync();
        var appointments = allAppointments.Where(item => !IsCancelledStatus(item.Status)).ToArray();

        var slots = new List<AppointmentSlot>();
        for (var start = Opening; start.ToTimeSpan() + TimeSpan.FromMinutes(durationMinutes) <= Closing.ToTimeSpan(); start = TimeOnly.FromTimeSpan(start.ToTimeSpan() + SlotStep))
        {
            if (date == Today && start <= TimeOnly.FromDateTime(ServiceLocalNow)) continue;
            var end = start.ToTimeSpan() + TimeSpan.FromMinutes(durationMinutes);
            var hasConflict = appointments.Any(item =>
            {
                var existingStart = item.StartTime.ToTimeSpan();
                var existingEnd = existingStart + TimeSpan.FromMinutes(item.DurationMinutes);
                return start.ToTimeSpan() < existingEnd + ServiceInterval && end + ServiceInterval > existingStart;
            });

            if (!hasConflict) slots.Add(new(start.ToString("HH:mm"), TimeOnly.FromTimeSpan(end).ToString("HH:mm")));
        }

        return slots;
    }

    public static bool IsBookableDate(DateOnly date) =>
        date >= Today &&
        date <= Today.AddDays(90) &&
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public async Task<Appointment?> Create(CreateAppointmentRequest request, string googleSubject, string customerName, string customerEmail)
    {
        var service = Catalog.SingleOrDefault(item => item.Code == request.ServiceCode);
        if (service is null || !IsBookableDate(request.ServiceDate)) return null;

        // Serializa os pedidos do mesmo dia para não confirmar dois horários incompatíveis juntos.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({request.ServiceDate.ToString("yyyy-MM-dd")}))");
        var slots = await GetAvailableSlots(request.ServiceDate, service.DurationMinutes);
        if (!slots.Any(slot => slot.StartTime == request.StartTime.ToString("HH:mm"))) return null;

        var appointment = new Appointment
        {
            GoogleSubject = googleSubject,
            CustomerName = customerName.Trim(),
            CustomerEmail = customerEmail.Trim().ToLowerInvariant(),
            Phone = request.Phone.Trim(),
            Address = request.Address.Trim(),
            PaymentMethod = request.PaymentMethod,
            ServiceCode = service.Code,
            ServiceName = service.Name,
            ServiceDate = request.ServiceDate,
            StartTime = request.StartTime,
            DurationMinutes = service.DurationMinutes
        };

        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return appointment;
    }

    public async Task<Appointment?> CreateByAdmin(string customerName, string customerEmail, string phone, string address,
        string serviceCode, DateOnly serviceDate, TimeOnly startTime, string paymentMethod = "Pagar na hora")
    {
        var service = Catalog.SingleOrDefault(item => item.Code == serviceCode);
        if (service is null || !IsBookableDate(serviceDate)) return null;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({serviceDate.ToString("yyyy-MM-dd")}))");
        var slots = await GetAvailableSlots(serviceDate, service.DurationMinutes);
        if (!slots.Any(slot => slot.StartTime == startTime.ToString("HH:mm"))) return null;

        var normalizedEmail = customerEmail.Trim().ToLowerInvariant();
        var appointment = new Appointment
        {
            GoogleSubject = $"admin:{normalizedEmail}",
            CustomerName = customerName.Trim(),
            CustomerEmail = normalizedEmail,
            Phone = phone.Trim(),
            Address = address.Trim(),
            PaymentMethod = paymentMethod,
            ServiceCode = service.Code,
            ServiceName = service.Name,
            ServiceDate = serviceDate,
            StartTime = startTime,
            DurationMinutes = service.DurationMinutes
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return appointment;
    }

    public static DateOnly WeekStart(DateOnly date)
    {
        var daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysSinceMonday);
    }

    public static string NormalizeStatus(string? status) => (status ?? "").Trim().Normalize(System.Text.NormalizationForm.FormD)
        .Replace("\u0300", "").Replace("\u0301", "").ToLowerInvariant();

    public static bool IsCancelledStatus(string? status) => NormalizeStatus(status) is "cancelado" or "cancelada";
    public static bool IsTerminalStatus(string? status) => IsCancelledStatus(status) || NormalizeStatus(status) is "concluido" or "concluida";

    public async Task<bool> Reschedule(Appointment appointment, DateOnly newDate, TimeOnly newStartTime)
    {
        if (!IsBookableDate(newDate) || WeekStart(appointment.ServiceDate) == WeekStart(newDate)) return false;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        // Trava os dias em ordem estável para evitar colisões e deadlocks entre remarcações.
        if (db.Database.IsNpgsql())
            foreach (var day in new[] { appointment.ServiceDate, newDate }.Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({day.ToString("yyyy-MM-dd")}))");

        var slots = await GetAvailableSlots(newDate, appointment.DurationMinutes, appointment.Id);
        if (!slots.Any(slot => slot.StartTime == newStartTime.ToString("HH:mm"))) return false;

        appointment.ServiceDate = newDate;
        appointment.StartTime = newStartTime;
        appointment.Status = "Solicitado";
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> AdminReschedule(Appointment appointment, DateOnly newDate, TimeOnly newStartTime)
    {
        if (!IsBookableDate(newDate)) return false;
        if (appointment.ServiceDate == newDate && appointment.StartTime == newStartTime) return true;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (db.Database.IsNpgsql())
            foreach (var day in new[] { appointment.ServiceDate, newDate }.Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({day.ToString("yyyy-MM-dd")}))");

        var slots = await GetAvailableSlots(newDate, appointment.DurationMinutes, appointment.Id);
        if (!slots.Any(slot => slot.StartTime == newStartTime.ToString("HH:mm"))) return false;

        appointment.ServiceDate = newDate;
        appointment.StartTime = newStartTime;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> AdminUpdate(Appointment appointment, string customerName, string customerEmail,
        string phone, string address, string serviceCode, DateOnly newDate, TimeOnly newStartTime,
        string paymentMethod = "Pagar na hora")
    {
        var service = Catalog.SingleOrDefault(item => item.Code == serviceCode);
        if (service is null || !IsBookableDate(newDate)) return false;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (db.Database.IsNpgsql())
            foreach (var day in new[] { appointment.ServiceDate, newDate }.Distinct().Order())
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({day.ToString("yyyy-MM-dd")}))");

        var slots = await GetAvailableSlots(newDate, service.DurationMinutes, appointment.Id);
        if (!slots.Any(slot => slot.StartTime == newStartTime.ToString("HH:mm"))) return false;

        var normalizedEmail = customerEmail.Trim().ToLowerInvariant();
        appointment.CustomerName = customerName.Trim();
        appointment.CustomerEmail = normalizedEmail;
        appointment.Phone = phone.Trim();
        appointment.Address = address.Trim();
        appointment.PaymentMethod = paymentMethod;
        appointment.ServiceCode = service.Code;
        appointment.ServiceName = service.Name;
        appointment.DurationMinutes = service.DurationMinutes;
        appointment.ServiceDate = newDate;
        appointment.StartTime = newStartTime;
        if (appointment.GoogleSubject.StartsWith("admin:", StringComparison.Ordinal))
            appointment.GoogleSubject = $"admin:{normalizedEmail}";

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }
}
