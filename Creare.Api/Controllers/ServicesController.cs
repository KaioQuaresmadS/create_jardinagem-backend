using Creare.Api.Dtos;
using Creare.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Creare.Api.Controllers;

[ApiController]
[Route("api/services")]
public class ServicesController : ControllerBase
{
    [HttpGet]
    public IReadOnlyList<ServiceOption> Get() => BookingService.Catalog;
}
