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

public sealed class RedisStore(IConnectionMultiplexer connection, ILogger<RedisStore> log) : ICacheService, ICartStore
{
    private IDatabase Db => connection.GetDatabase();
    private static string CartKey(Guid user) => $"cart:{user:N}";

    public async Task<T?> Get<T>(string key)
    {
        var value = await Db.StringGetAsync(key);
        log.LogDebug("Cache {Result} for {Key}", value.HasValue ? "hit" : "miss", key);
        return value.HasValue ? JsonSerializer.Deserialize<T>(value.ToString()) : default;
    }
    public Task Set<T>(string key, T value, TimeSpan ttl) => Db.StringSetAsync(key, JsonSerializer.Serialize(value), ttl);
    public Task Remove(string key) => Db.KeyDeleteAsync(key);

    public async Task<CartSnapshot> Read(Guid userId)
    {
        var entries = await Db.HashGetAllAsync(CartKey(userId));
        var items = new Dictionary<Guid, int>();
        var version = Guid.Empty;
        foreach (var entry in entries)
        {
            if (entry.Name == "version") version = Guid.Parse(entry.Value.ToString());
            else items.Add(Guid.Parse(entry.Name.ToString()), (int)entry.Value);
        }
        return new(version, items);
    }

    public async Task<Guid> Update(Guid userId, Guid productId, int quantity)
    {
        var version = Guid.NewGuid();
        await Db.ScriptEvaluateAsync("""
            if ARGV[2] == '0' then redis.call('HDEL', KEYS[1], ARGV[1])
            else redis.call('HSET', KEYS[1], ARGV[1], ARGV[2]) end
            redis.call('HSET', KEYS[1], 'version', ARGV[3])
            redis.call('EXPIRE', KEYS[1], 604800)
            """, [CartKey(userId)], [productId.ToString("N"), quantity, version.ToString("N")]);
        return version;
    }

    public Task ClearIfVersion(Guid userId, Guid version) => Db.ScriptEvaluateAsync("""
        if redis.call('HGET', KEYS[1], 'version') == ARGV[1] then
            return redis.call('DEL', KEYS[1])
        end
        return 0
        """, [CartKey(userId)], [version.ToString("N")]);
}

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

    public async Task CleanupUnboundedTokens()
    {
        foreach (var endpoint in redis.GetEndPoints())
        {
            var server = redis.GetServer(endpoint);
            if (!server.IsConnected || server.IsReplica) continue;
            await foreach (var key in server.KeysAsync(Db.Database, "tokens:*"))
                await Db.ScriptEvaluateAsync("""
                    if redis.call('PTTL', KEYS[1]) == -1 then
                        return redis.call('UNLINK', KEYS[1])
                    end
                    return 0
                    """, [key]);
        }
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
