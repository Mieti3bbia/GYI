using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace FYI.Application;

/// <summary>A session cookie separate from the editor/operator account. No visitor identity is requested.</summary>
internal sealed class RatingSession
{
    private const string Cookie = "gyi.ratings";
    private readonly HttpContext context;
    private readonly IDataProtector protector;
    private Guid? newId;

    internal RatingSession(HttpContext context, IDataProtectionProvider protection)
    {
        this.context = context;
        protector = protection.CreateProtector("GYI.AnonymousRatings.v1");
        ExistingId = Read(context.Request);
    }

    internal Guid? ExistingId { get; }
    internal Guid Id => ExistingId ?? (newId ??= Guid.NewGuid());

    private Guid? Read(HttpRequest request)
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

    // Called only after a successful read or vote. Deletion requires an existing cookie.
    internal void IssueIfNew()
    {
        if (newId is not { } id) return;
        context.Response.Cookies.Append(Cookie, protector.Protect(id.ToString("N")), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/api/economic-stops"
        });
    }
}
