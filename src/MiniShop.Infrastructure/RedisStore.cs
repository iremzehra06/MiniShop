using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Application;
using MiniShop.Domain;
using StackExchange.Redis;

namespace MiniShop.Infrastructure;

public sealed record JwtSettings(string Issuer, string Audience, string Key)
{
    public SymmetricSecurityKey SigningKey => new(Encoding.UTF8.GetBytes(Key));
}

public sealed class TokenService(IConnectionMultiplexer redis, JwtSettings settings) : ITokenService
{
    private IDatabase Db => redis.GetDatabase();
    private static string RandomToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Key(string purpose, string token) =>
        $"tokens:{purpose}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))}";

    public async Task<TokenPair> Issue(User user)
    {
        var claims = new[] {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim("role", user.Role.ToString()),
            new Claim("ver", user.TokenVersion.ToString())
        };
        var access = new JwtSecurityToken(settings.Issuer, settings.Audience, claims,
            expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(settings.SigningKey, SecurityAlgorithms.HmacSha256));
        var token = RandomToken();
        var ttl = TimeSpan.FromDays(7);
        var refresh = new RefreshToken(user.Id, user.TokenVersion, DateTimeOffset.UtcNow.Add(ttl));
        await Db.StringSetAsync(Key("refresh", token), JsonSerializer.Serialize(refresh), ttl);
        return new(new JwtSecurityTokenHandler().WriteToken(access), token, user.Role);
    }

    public async Task<RefreshToken?> Consume(string token)
    {
        if (token?.Length != 64) return null;
        var value = await Db.StringGetDeleteAsync(Key("refresh", token));
        return value.HasValue ? JsonSerializer.Deserialize<RefreshToken>(value.ToString()) : null;
    }

    public async Task<string> IssueAction(Guid userId, string purpose, TimeSpan expiry)
    {
        var token = RandomToken();
        await Db.StringSetAsync(Key(purpose, token), userId.ToString(), expiry);
        return token;
    }

    public async Task<Guid?> ConsumeAction(string token, string purpose)
    {
        if (token?.Length != 64) return null;
        var value = await Db.StringGetDeleteAsync(Key(purpose, token));
        return Guid.TryParse(value.ToString(), out var id) ? id : null;
    }
}
