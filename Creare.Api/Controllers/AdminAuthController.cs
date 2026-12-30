using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Creare.Api.Controllers;

public record AdminLoginRequest(string Username, string Password);

[ApiController]
[Route("api/admin/auth")]
public class AdminAuthController(IConfiguration configuration) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("AdminLogin")]
    [HttpPost("login")]
    public async Task<IActionResult> Login(AdminLoginRequest request)
    {
        var configuredUsername = configuration["Admin:Username"] ?? "Admin";
        var configuredPassword = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(configuredPassword) ||
            !FixedEquals(request.Username, configuredUsername) ||
            !FixedEquals(request.Password, configuredPassword))
            return Unauthorized(new { message = "Usuário ou senha inválidos." });

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "creare-admin"),
            new Claim(ClaimTypes.Name, "Admin"),
            new Claim(ClaimTypes.Role, "Admin")
        };
        var identity = new ClaimsIdentity(claims, "AdminCookie");
        await HttpContext.SignInAsync("AdminCookie", new ClaimsPrincipal(identity));
        return Ok(new { name = "Admin", role = "Admin" });
    }

    [Authorize(Policy = "AdminOnly")]
    [HttpGet("me")]
    public IActionResult Me() => Ok(new { name = User.Identity?.Name, role = "Admin" });

    [Authorize(Policy = "AdminOnly")]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("AdminCookie");
        return NoContent();
    }

    private static bool FixedEquals(string candidate, string expected)
    {
        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(candidate ?? string.Empty));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(candidateHash, expectedHash);
    }
}
