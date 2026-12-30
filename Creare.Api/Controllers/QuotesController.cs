using Creare.Api.Data;
using Creare.Api.Models;
using Microsoft.AspNetCore.Mvc;

namespace Creare.Api.Controllers;

[ApiController]
[Route("api/quotes")]
public class QuotesController(CreareDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly HashSet<string> AllowedTypes = ["image/jpeg", "image/png", "image/webp"];

    [HttpPost]
    [RequestSizeLimit(26_000_000)]
    public async Task<IActionResult> Create([FromForm] CreateQuoteRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName) || request.CustomerName.Length > 120 ||
            string.IsNullOrWhiteSpace(request.CustomerEmail) || request.CustomerEmail.Length > 254 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.CustomerEmail) ||
            string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Length > 30 ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 3000)
            return ValidationProblem("Confira seus dados e descreva o que você precisa (até 3.000 caracteres).");

        if (request.Photos.Count > 5 || request.Photos.Any(file => file.Length > 5_000_000 || !AllowedTypes.Contains(file.ContentType)))
            return BadRequest(new { message = "Envie até 5 fotos JPG, PNG ou WEBP de no máximo 5 MB cada." });

        var quote = new QuoteRequest
        {
            CustomerName = request.CustomerName.Trim(),
            CustomerEmail = request.CustomerEmail.Trim().ToLowerInvariant(),
            Phone = request.Phone.Trim(),
            Description = request.Description.Trim()
        };

        var uploadsDirectory = Path.Combine(environment.ContentRootPath, "Data", "uploads", "quotes");
        Directory.CreateDirectory(uploadsDirectory);
        foreach (var photo in request.Photos.Where(file => file.Length > 0))
        {
            var extension = photo.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", _ => ".webp" };
            var fileName = $"{Guid.NewGuid():N}{extension}";
            await using var output = System.IO.File.Create(Path.Combine(uploadsDirectory, fileName));
            await photo.CopyToAsync(output, cancellationToken);
            quote.Photos.Add(new QuotePhoto { FileName = $"/uploads/quotes/{fileName}" });
        }

        db.QuoteRequests.Add(quote);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/quotes/{quote.Id}", new { quote.Id, quote.Status, message = "Seu pedido de orçamento foi enviado. Vamos entrar em contato." });
    }
}

public class CreateQuoteRequest
{
    public string CustomerName { get; set; } = "";
    public string CustomerEmail { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Description { get; set; } = "";
    public List<IFormFile> Photos { get; set; } = [];
}
