using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;
using MiniShop.Persistence;
using StackExchange.Redis;

namespace MiniShop.API;

public static class Auth
{
    public static Guid UserId(this ClaimsPrincipal principal) => Guid.Parse(principal.FindFirstValue("sub")!);

    public static void MapAuth(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/register", Register);
        auth.MapPost("/confirm", Confirm);
        auth.MapPost("/login", Login);
        auth.MapPost("/refresh", Refresh);
        auth.MapPost("/logout", async (TokenInput input, ITokenService tokens) =>
        {
            await tokens.Consume(input.Token);
            return Results.NoContent();
        });
        auth.MapPost("/forgot", Forgot);
        auth.MapPost("/reset", Reset);
    }

    private static string Normalize(string? email) => email?.Trim().ToLowerInvariant() ?? "";

    private static async Task<IResult> Register(EmailInput input, ShopDb db,
        ITokenService tokens, IEmailService mail, IConfiguration config)
    {
        await new EmailValidator().ValidateAndThrowAsync(input);
        var email = Normalize(input.Email);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email);
        if (user is null)
        {
            user = new User { Email = email };
            db.Users.Add(user);
            await db.Save();
        }
        if (!user.IsEmailConfirmed)
            await SendLink(user, "confirm", "E-posta adresini doğrula", TimeSpan.FromHours(24), tokens, mail, config);
        return Results.Accepted();
    }

    private static async Task<IResult> Confirm(ResetInput input, ShopDb db, ITokenService tokens, IBackgroundJobClient jobs,
        IPasswordHasher<User> passwords)
    {
        if (input.Password?.Length is not (>= 10 and <= 128)) return Results.BadRequest();
        var id = await tokens.ConsumeAction(input.Token, "confirm");
        if (id is null) return Results.BadRequest();
        var user = await db.Users.FindAsync(id.Value);
        if (user is null) return Results.BadRequest();
        var hash = passwords.HashPassword(user, input.Password);
        var changed = await db.Users.Where(x => x.Id == id && !x.IsEmailConfirmed)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsEmailConfirmed, true).SetProperty(x => x.PasswordHash, hash));
        if (changed > 0) jobs.Enqueue<ShopJobs>(x => x.Welcome(id.Value));
        return Results.NoContent();
    }

    private static async Task<IResult> Login(Credentials input, ShopDb db, IPasswordHasher<User> passwords,
        ITokenService tokens, IConnectionMultiplexer redis, HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ip)));
        var attempts = await redis.GetDatabase().ScriptEvaluateAsync("""
            local count = redis.call('INCR', KEYS[1])
            if count == 1 then redis.call('EXPIRE', KEYS[1], 60) end
            return count
            """, [$"rate:login:{fingerprint}"]);
        if ((long)attempts > 15)
        {
            context.Response.Headers.RetryAfter = "60";
            return Results.StatusCode(429);
        }
        if (input.Password is null || input.Password.Length > 128 || input.Email?.Length > 254)
            return Results.Unauthorized();
        var email = Normalize(input.Email);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email);
        if (user is null || !user.IsEmailConfirmed ||
            passwords.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed)
            return Results.Unauthorized();
        return Results.Ok(await tokens.Issue(user));
    }

    private static async Task<IResult> Refresh(TokenInput input, ITokenService tokens, ShopDb db)
    {
        var refresh = await tokens.Consume(input.Token);
        if (refresh is null || refresh.ExpiresAt <= DateTimeOffset.UtcNow) return Results.Unauthorized();
        var user = await db.Users.FindAsync(refresh.UserId);
        return user is { IsEmailConfirmed: true } && user.TokenVersion == refresh.Version
            ? Results.Ok(await tokens.Issue(user)) : Results.Unauthorized();
    }

    private static async Task<IResult> Forgot(EmailInput input, ShopDb db, ITokenService tokens, IEmailService mail, IConfiguration config)
    {
        var email = Normalize(input.Email);
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email && x.IsEmailConfirmed);
        if (user is not null)
            await SendLink(user, "reset", "Şifreni sıfırla", TimeSpan.FromMinutes(30), tokens, mail, config);
        return Results.Accepted();
    }

    private static async Task<IResult> Reset(ResetInput input, ShopDb db, ITokenService tokens, IPasswordHasher<User> passwords)
    {
        if (input.Password?.Length is not (>= 10 and <= 128)) return Results.BadRequest();
        var id = await tokens.ConsumeAction(input.Token, "reset");
        if (id is null) return Results.BadRequest();
        var user = await db.Users.FindAsync(id.Value);
        if (user is null) return Results.BadRequest();
        var hash = passwords.HashPassword(user, input.Password);
        await db.Users.Where(x => x.Id == user.Id).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.PasswordHash, hash).SetProperty(x => x.TokenVersion, x => x.TokenVersion + 1));
        return Results.NoContent();
    }

    private static async Task SendLink(User user, string purpose, string title, TimeSpan lifetime,
        ITokenService tokens, IEmailService mail, IConfiguration config)
    {
        var token = await tokens.IssueAction(user.Id, purpose, lifetime);
        var url = $"{config["ClientUrl"]!.TrimEnd('/')}/auth/{purpose}?token={token}";
        await mail.Send(user.Email, title, $"<p><a href=\"{WebUtility.HtmlEncode(url)}\">{title}</a></p>");
    }
}
