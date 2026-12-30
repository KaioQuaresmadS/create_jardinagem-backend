using Creare.Api.Data;
using Creare.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Controllers;

public record UpdatePortfolioRequest(string Title, string Category, string Description, int DisplayOrder);

[ApiController]
[Route("api/admin/portfolio")]
[Authorize(Policy = "AdminOnly")]
public class AdminPortfolioController(CreareDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly HashSet<string> AllowedTypes = ["image/jpeg", "image/png", "image/webp"];

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await db.PortfolioItems.AsNoTracking()
        .OrderBy(item => item.DisplayOrder).ThenBy(item => item.CreatedAtUtc)
        .Select(item => new { item.Id, item.Title, item.Category, item.Description, item.DisplayOrder,
            PhotoUrl = $"/api/portfolio/photos/{item.Id}" }).ToListAsync(cancellationToken));

    [HttpPost]
    [RequestSizeLimit(9_000_000)]
    public async Task<IActionResult> Create([FromForm] string title, [FromForm] string category,
        [FromForm] string description, [FromForm] int displayOrder, [FromForm] IFormFile photo,
        CancellationToken cancellationToken)
    {
        if (!IsValid(title, category, description, displayOrder) || photo is null || photo.Length is <= 0 or > 8_000_000 || !AllowedTypes.Contains(photo.ContentType))
            return ValidationProblem("Informe título, categoria, descrição e uma foto JPG, PNG ou WEBP de até 8 MB.");
        var storedName = await SavePhoto(photo, cancellationToken);
        var item = new PortfolioItem { Title = title.Trim(), Category = category.Trim(), Description = description.Trim(), PhotoFileName = storedName, DisplayOrder = displayOrder };
        db.PortfolioItems.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/admin/portfolio/{item.Id}", ToResponse(item));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdatePortfolioRequest request, CancellationToken cancellationToken)
    {
        if (!IsValid(request.Title, request.Category, request.Description, request.DisplayOrder))
            return ValidationProblem("Confira título, categoria, descrição e posição do projeto.");
        var item = await db.PortfolioItems.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (item is null) return NotFound();
        item.Title = request.Title.Trim(); item.Category = request.Category.Trim();
        item.Description = request.Description.Trim(); item.DisplayOrder = request.DisplayOrder;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(item));
    }

    [HttpPost("{id:guid}/photo")]
    [RequestSizeLimit(9_000_000)]
    public async Task<IActionResult> ReplacePhoto(Guid id, [FromForm] IFormFile photo, CancellationToken cancellationToken)
    {
        if (photo is null || photo.Length is <= 0 or > 8_000_000 || !AllowedTypes.Contains(photo.ContentType))
            return BadRequest(new { message = "Envie uma foto JPG, PNG ou WEBP de até 8 MB." });
        var item = await db.PortfolioItems.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (item is null) return NotFound();
        var previous = Path.Combine(environment.ContentRootPath, "Data", "uploads", "portfolio", Path.GetFileName(item.PhotoFileName));
        item.PhotoFileName = await SavePhoto(photo, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (System.IO.File.Exists(previous)) System.IO.File.Delete(previous);
        return Ok(ToResponse(item));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.PortfolioItems.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (item is null) return NotFound();
        db.PortfolioItems.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        var path = Path.Combine(environment.ContentRootPath, "Data", "uploads", "portfolio", Path.GetFileName(item.PhotoFileName));
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        return NoContent();
    }

    private async Task<string> SavePhoto(IFormFile photo, CancellationToken cancellationToken)
    {
        var extension = photo.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", _ => ".webp" };
        var name = $"{Guid.NewGuid():N}{extension}";
        var directory = Path.Combine(environment.ContentRootPath, "Data", "uploads", "portfolio");
        Directory.CreateDirectory(directory);
        await using var stream = System.IO.File.Create(Path.Combine(directory, name));
        await photo.CopyToAsync(stream, cancellationToken);
        return name;
    }

    private static bool IsValid(string title, string category, string description, int displayOrder) =>
        !string.IsNullOrWhiteSpace(title) && title.Length <= 100 &&
        !string.IsNullOrWhiteSpace(category) && category.Length <= 80 &&
        !string.IsNullOrWhiteSpace(description) && description.Length <= 1500 && displayOrder >= 0;

    private static object ToResponse(PortfolioItem item) => new { item.Id, item.Title, item.Category, item.Description,
        item.DisplayOrder, PhotoUrl = $"/api/portfolio/photos/{item.Id}" };
}
