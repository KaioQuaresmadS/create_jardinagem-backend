using Creare.Api.Data;
using Creare.Api.Models;
using Creare.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Controllers;

public record QuoteResponseRequest(decimal Price, int DurationMinutes, DateOnly ResponseDeadline, string ResponseMessage);

[ApiController]
[Route("api/admin/quotes")]
[Authorize(Policy = "AdminOnly")]
public class AdminQuotesController(CreareDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var quotes = await db.QuoteRequests.AsNoTracking()
            .Include(item => item.Photos)
            .OrderBy(item => item.Status == "Aguardando resposta" ? 0 : 1)
            .ThenByDescending(item => item.CreatedAtUtc)
            .Select(item => new
            {
                item.Id, item.CustomerName, item.CustomerEmail, item.Phone, item.Description,
                item.Status, item.Price, item.DurationMinutes, item.ResponseDeadline,
                item.ResponseMessage, item.CreatedAtUtc,
                Photos = item.Photos.Select(photo => photo.Id).ToArray()
            })
            .ToListAsync(cancellationToken);
        return Ok(quotes);
    }

    [HttpGet("{quoteId:guid}/photos/{photoId:guid}")]
    public async Task<IActionResult> Photo(Guid quoteId, Guid photoId, CancellationToken cancellationToken)
    {
        var storedName = await db.QuotePhotos.AsNoTracking()
            .Where(item => item.Id == photoId && item.QuoteRequestId == quoteId)
            .Select(item => item.FileName)
            .SingleOrDefaultAsync(cancellationToken);
        if (storedName is null) return NotFound();

        var safeName = Path.GetFileName(storedName);
        var uploadsDirectory = Path.Combine(environment.ContentRootPath, "Data", "uploads", "quotes");
        var path = Path.Combine(uploadsDirectory, safeName);
        if (!System.IO.File.Exists(path))
            path = Path.Combine(uploadsDirectory, "quotes", safeName);
        // Lê fotos antigas do protótipo sem voltar a expô-las como conteúdo estático.
        if (!System.IO.File.Exists(path))
            path = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads", "quotes", safeName);
        if (!System.IO.File.Exists(path)) return NotFound();

        var contentType = Path.GetExtension(safeName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
        Response.Headers.CacheControl = "private, no-store";
        return PhysicalFile(path, contentType);
    }

    [HttpPatch("{id:guid}/response")]
    public async Task<IActionResult> Respond(Guid id, QuoteResponseRequest request, CancellationToken cancellationToken)
    {
        if (request.Price <= 0 || request.Price > 1_000_000 || request.DurationMinutes is < 30 or > 1440 ||
            request.ResponseDeadline < BookingService.Today ||
            string.IsNullOrWhiteSpace(request.ResponseMessage) || request.ResponseMessage.Length > 2000)
            return ValidationProblem("Informe valor, duração, prazo futuro ou de hoje e uma mensagem de até 2.000 caracteres.");

        var quote = await db.QuoteRequests.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (quote is null) return NotFound(new { message = "Pedido de orçamento não encontrado." });
        if (quote.Status is not ("Aguardando resposta" or "Respondido"))
            return Conflict(new { message = "Este pedido de orçamento não pode mais receber resposta." });

        quote.Price = decimal.Round(request.Price, 2);
        quote.DurationMinutes = request.DurationMinutes;
        quote.ResponseDeadline = request.ResponseDeadline;
        quote.ResponseMessage = request.ResponseMessage.Trim();
        quote.RespondedAtUtc = DateTime.UtcNow;
        quote.Status = "Respondido";
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { quote.Id, quote.Status, quote.Price, quote.DurationMinutes, quote.ResponseDeadline });
    }
}
