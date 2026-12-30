using Microsoft.AspNetCore.Mvc;

namespace Creare.Api.Controllers;

// Confirma que a API está respondendo enquanto os módulos de negócio são construídos.
[ApiController]
[Route("api/health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { status = "ok", servico = "Creare API" });
}
