using System.Security.Claims;
using System.Text.Encodings.Web;
using Google.Apis.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Creare.Api.Authentication;

public class GoogleIdTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var clientId = configuration["Authentication:GoogleClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
            return AuthenticateResult.Fail("A autenticação Google ainda não foi configurada.");

        var token = authorization["Bearer ".Length..].Trim();
        try
        {
            var payload = await GoogleJsonWebSignature.ValidateAsync(token,
                new GoogleJsonWebSignature.ValidationSettings { Audience = [clientId] });
            if (string.IsNullOrWhiteSpace(payload.Subject) || string.IsNullOrWhiteSpace(payload.Email) || !payload.EmailVerified)
                return AuthenticateResult.Fail("A conta Google não forneceu uma identidade verificada.");

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, payload.Subject),
                new(ClaimTypes.Name, payload.Name ?? payload.Email),
                new(ClaimTypes.Email, payload.Email),
            };
            var identity = new ClaimsIdentity(claims, Scheme.Name);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
        }
        catch (InvalidJwtException)
        {
            return AuthenticateResult.Fail("O token Google é inválido ou expirou.");
        }
    }
}
