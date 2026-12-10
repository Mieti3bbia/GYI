using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace GYI.Application;

/// <summary>Creates short-lived signed JWTs for authenticated accounts.</summary>
public sealed class JwtTokenIssuer
{
    public const string CookieName = "gyi.auth";
    public const string Issuer = "GYI";
    public const string Audience = "GYI.Client";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private readonly SigningCredentials credentials;

    public JwtTokenIssuer(string signingKey) =>
        credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            SecurityAlgorithms.HmacSha256);

    public string Create(Guid userId, string email, string role)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim("sub", userId.ToString()),
                new Claim("email", email),
                new Claim("role", role),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ],
            notBefore: now,
            expires: now.Add(Lifetime),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
