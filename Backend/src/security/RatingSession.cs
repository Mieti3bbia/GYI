using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace FYI.Application;

/// <summary>A session cookie separate from the editor/operator account. No visitor identity is requested.</summary>
internal sealed class RatingSession(IDataProtectionProvider protection)
{
    private const string Cookie = "gyi.ratings";
    private readonly IDataProtector protector = protection.CreateProtector("GYI.AnonymousRatings.v1");

    internal Guid? Read(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(Cookie, out var value)) return null;
        try
        {
            return Guid.ParseExact(protector.Unprotect(value), "N");
        }
        catch (CryptographicException)
        {
            // A cookie from another instance or an invalid value cannot claim any existing vote.
            return null;
        }
    }

    internal void Issue(HttpContext context, Guid session) =>
        context.Response.Cookies.Append(Cookie, protector.Protect(session.ToString("N")), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/api/economic-stops"
        });
}
