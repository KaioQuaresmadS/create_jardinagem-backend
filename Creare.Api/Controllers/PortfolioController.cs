using Creare.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Controllers;

[ApiController]
[Route("api/portfolio")]
public class PortfolioController(CreareDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var items = await db.PortfolioItems.AsNoTracking().OrderBy(item => item.DisplayOrder).ThenBy(item => item.CreatedAtUtc)
            .Select(item => new { item.Id, item.Title, item.Category, item.Description, item.DisplayOrder,
                PhotoUrl = $"/api/portfolio/photos/{item.Id}" })
            .ToListAsync(cancellationToken);
        return Ok(items);
    }

    [HttpGet("photos/{id:guid}")]
    public async Task<IActionResult> Photo(Guid id, CancellationToken cancellationToken)
    {
        var storedName = await db.PortfolioItems.AsNoTracking().Where(item => item.Id == id)
            .Select(item => item.PhotoFileName).SingleOrDefaultAsync(cancellationToken);
        if (storedName is null) return NotFound();
        var name = Path.GetFileName(storedName);
        var path = Path.Combine(environment.ContentRootPath, "Data", "uploads", "portfolio", name);
        if (!System.IO.File.Exists(path)) return NotFound();
        var contentType = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp", _ => "application/octet-stream"
        };
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(path, contentType);
    }
}
