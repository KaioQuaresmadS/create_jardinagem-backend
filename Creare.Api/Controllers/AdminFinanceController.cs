using Creare.Api.Data;
using Creare.Api.Models;
using Creare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Controllers;

public record CreateExpenseRequest(DateOnly Date, string Category, string Description, decimal Amount);
public record FinanceExpenseItem(Guid Id, DateOnly Date, string Category, string Description, decimal Amount);
public record FinanceAppointmentItem(Guid Id, DateOnly ServiceDate, TimeOnly StartTime, string CustomerName, string ServiceName, string Status, string PaymentStatus, decimal? Price);
public record FinanceReportResponse(
    string Period, DateOnly StartDate, DateOnly EndDate, decimal Revenue, decimal DirectCosts,
    decimal GrossProfit, decimal GeneralExpenses, decimal NetProfit, int ServicesCompleted,
    IReadOnlyList<FinanceAppointmentItem> PaidAppointments, IReadOnlyList<FinanceExpenseItem> Expenses);

[ApiController]
[Route("api/admin/finance")]
[Authorize(Policy = "AdminOnly")]
public class AdminFinanceController(CreareDbContext db) : ControllerBase
{
    private static readonly HashSet<string> Categories = ["Plantas", "Insumos", "Combustível", "Ferramentas", "Taxas", "Outros"];

    [HttpGet("report")]
    public async Task<ActionResult<FinanceReportResponse>> Report([FromQuery] DateOnly referenceDate, [FromQuery] string period = "daily", CancellationToken cancellationToken = default)
    {
        if (!TryGetRange(referenceDate, period, out var startDate, out var endDate))
            return BadRequest(new { message = "Escolha um período diário, semanal ou mensal." });

        return Ok(await BuildReport(period, startDate, endDate, cancellationToken));
    }

    private async Task<FinanceReportResponse> BuildReport(string period, DateOnly startDate, DateOnly endDate, CancellationToken cancellationToken)
    {

        var expenses = await db.Expenses.AsNoTracking()
            .Where(item => item.Date >= startDate && item.Date <= endDate)
            .OrderBy(item => item.Date).ThenBy(item => item.Category)
            .Select(item => new FinanceExpenseItem(item.Id, item.Date, item.Category, item.Description, item.Amount))
            .ToListAsync(cancellationToken);

        var startUtc = LocalMidnightUtc(startDate);
        var endExclusiveUtc = LocalMidnightUtc(endDate.AddDays(1));
        var paidAppointments = await db.Appointments.AsNoTracking()
            .Where(item => item.PaymentStatus == "Pago" && item.PaidAtUtc >= startUtc && item.PaidAtUtc < endExclusiveUtc)
            .OrderBy(item => item.PaidAtUtc)
            .Select(item => new FinanceAppointmentItem(item.Id, item.ServiceDate, item.StartTime, item.CustomerName, item.ServiceName, item.Status, item.PaymentStatus, item.Price))
            .ToListAsync(cancellationToken);
        var servicesCompleted = await db.Appointments.AsNoTracking()
            .CountAsync(item => item.Status == "Concluído" && item.ServiceDate >= startDate && item.ServiceDate <= endDate, cancellationToken);

        var revenue = paidAppointments.Sum(item => item.Price ?? 0m);
        var directCosts = expenses.Where(item => item.Category is "Plantas" or "Insumos").Sum(item => item.Amount);
        var generalExpenses = expenses.Where(item => item.Category is not ("Plantas" or "Insumos")).Sum(item => item.Amount);
        var response = new FinanceReportResponse(period, startDate, endDate, revenue, directCosts,
            revenue - directCosts, generalExpenses, revenue - directCosts - generalExpenses,
            servicesCompleted, paidAppointments, expenses);
        return response;
    }

    [HttpGet("report.xlsx")]
    public async Task<IActionResult> Export([FromQuery] DateOnly referenceDate, [FromQuery] string period = "monthly", CancellationToken cancellationToken = default)
    {
        if (!TryGetRange(referenceDate, period, out var startDate, out var endDate))
            return BadRequest(new { message = "Escolha um período diário, semanal ou mensal." });
        var report = await BuildReport(period, startDate, endDate, cancellationToken);
        var content = FinanceExcelWriter.Create(report);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"creare-relatorio-{report.StartDate:yyyy-MM-dd}-{report.EndDate:yyyy-MM-dd}.xlsx");
    }

    [HttpPost("expenses")]
    public async Task<IActionResult> CreateExpense(CreateExpenseRequest request, CancellationToken cancellationToken)
    {
        if (!Categories.Contains(request.Category) || string.IsNullOrWhiteSpace(request.Description) ||
            request.Description.Length > 240 || request.Amount <= 0 || request.Amount > 1_000_000)
            return ValidationProblem("Confira a categoria, a descrição (até 240 caracteres) e o valor do gasto.");

        var expense = new Expense
        {
            Date = request.Date,
            Category = request.Category,
            Description = request.Description.Trim(),
            Amount = decimal.Round(request.Amount, 2)
        };
        db.Expenses.Add(expense);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/admin/finance/expenses/{expense.Id}",
            new FinanceExpenseItem(expense.Id, expense.Date, expense.Category, expense.Description, expense.Amount));
    }

    [HttpDelete("expenses/{id:guid}")]
    public async Task<IActionResult> DeleteExpense(Guid id, CancellationToken cancellationToken)
    {
        var expense = await db.Expenses.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (expense is null) return NotFound();
        db.Expenses.Remove(expense);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static bool TryGetRange(DateOnly referenceDate, string period, out DateOnly start, out DateOnly end)
    {
        switch (period.ToLowerInvariant())
        {
            case "daily":
            case "diario":
                start = referenceDate; end = referenceDate; return true;
            case "weekly":
            case "semanal":
                start = BookingService.WeekStart(referenceDate); end = start.AddDays(6); return true;
            case "monthly":
            case "mensal":
                start = new DateOnly(referenceDate.Year, referenceDate.Month, 1); end = start.AddMonths(1).AddDays(-1); return true;
            default:
                start = referenceDate; end = referenceDate; return false;
        }
    }

    private static DateTime LocalMidnightUtc(DateOnly date)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
