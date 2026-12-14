using Microsoft.AspNetCore.Authentication.Cookies;

namespace FYI.Application;

/// <summary>Cookie session configuration for the same-origin Angular client.</summary>
internal static class SessionAuthentication
{
    internal static void AddApiSessions(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<SecurityManager>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "gyi.editor";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            // The client handles sign-in and access errors itself. Return HTTP statuses without redirecting.
            options.Events.OnRedirectToLogin = context =>
                Respond(context.Response, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context =>
                Respond(context.Response, StatusCodes.Status403Forbidden);
        });
        services.AddAuthorization();
    }

    private static Task Respond(HttpResponse response, int statusCode)
    {
        response.StatusCode = statusCode;
        return Task.CompletedTask;
    }
}
