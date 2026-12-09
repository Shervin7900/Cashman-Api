using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Cashman.Api.Infrastructure.Security;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "cashman-api";
    public string Audience { get; set; } = "cashman-app";
    public string Key { get; set; } = string.Empty;
    public int ExpiryMinutes { get; set; } = 1440;
}

public sealed class JwtTokenService(IOptions<JwtOptions> options)
{
    public const string Scheme = "CashmanBearer";

    public (string Token, DateTime ExpiresAtUtc) Create(string userId, string email, string displayName)
    {
        var settings = options.Value;
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Key));
        var expires = DateTime.UtcNow.AddMinutes(settings.ExpiryMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", userId),
                new Claim("email", email),
                new Claim("name", displayName)
            ]),
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return (token, expires);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static string GetUserId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? principal.FindFirstValue("sub")
        ?? string.Empty;
}
