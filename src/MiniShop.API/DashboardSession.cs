using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using MiniShop.Domain;
using MiniShop.Persistence;

namespace MiniShop.API;

public static class DashboardSession
{
    public const string Scheme = "MiniShopDashboard";
    public const string Policy = "DashboardAdmin";

    public static void Configure(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = "MiniShop.Dashboard";
        options.Cookie.Path = "/hangfire";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = 401;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = 403;
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            if (!await IsCurrent(context.Principal, context.HttpContext)) context.RejectPrincipal();
        };
    }

    public static async Task<bool> IsCurrent(ClaimsPrincipal? claims, HttpContext context)
    {
        if (!Guid.TryParse(claims?.FindFirstValue("sub"), out var id) ||
            !int.TryParse(claims.FindFirstValue("ver"), out var version)) return false;
        return await context.RequestServices.GetRequiredService<ShopDb>().Users.AnyAsync(
            x => x.Id == id && x.TokenVersion == version && x.IsEmailConfirmed, context.RequestAborted);
    }

    public static void MapDashboardSession(this WebApplication app)
    {
        app.MapPost("/api/admin/dashboard-session", async (HttpContext context) =>
        {
            var expiresClaim = context.User.FindFirstValue("exp");
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            if (long.TryParse(expiresClaim, out var seconds))
            {
                var accessExpiry = DateTimeOffset.FromUnixTimeSeconds(seconds);
                if (accessExpiry < expires) expires = accessExpiry;
            }
            var identity = new ClaimsIdentity(context.User.Claims, Scheme, "sub", "role");
            await context.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { ExpiresUtc = expires });
            return Results.NoContent();
        }).RequireAuthorization(nameof(Role.Admin));
    }
}
