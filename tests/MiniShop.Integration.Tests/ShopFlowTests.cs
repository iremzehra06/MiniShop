using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace MiniShop.Integration.Tests;

public class ShopFlowTests
{
    [Fact]
    public async Task CustomerCanVerifyRefreshAndOrder()
    {
        await using var db = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await using var redis = new RedisBuilder("redis:7-alpine").Build();
        await using var rabbit = new RabbitMqBuilder("rabbitmq:4-management-alpine").Build();
        await using var mail = new ContainerBuilder("axllent/mailpit:v1").WithPortBinding(1025, true)
            .WithPortBinding(8025, true).WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(8025)).Build();
        await Task.WhenAll(db.StartAsync(), redis.StartAsync(), rabbit.StartAsync(), mail.StartAsync());
        var config = new Dictionary<string, string>
        {
            ["ConnectionStrings__Shop"] = db.GetConnectionString(),
            ["ConnectionStrings__Redis"] = redis.GetConnectionString(),
            ["RabbitMQ__Uri"] = rabbit.GetConnectionString(),
            ["Mail__Host"] = mail.Hostname,
            ["Mail__Port"] = mail.GetMappedPublicPort(1025).ToString(),
            ["Jwt__Key"] = "minishop-integration-test-signing-key",
            ["SeedDemoCatalog"] = "true",
            ["Admin__Email"] = "admin@minishop.test",
            ["Admin__Password"] = "Integration-Admin-312"
        };
        var original = config.ToDictionary(x => x.Key, x => Environment.GetEnvironmentVariable(x.Key));
        foreach (var (key, value) in config) Environment.SetEnvironmentVariable(key, value);

        try
        {
            await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                builder.UseSolutionRelativeContentRoot("src/MiniShop.API", "MiniShop.slnx"));
            using var client = app.CreateClient();
            using var inbox = new HttpClient { BaseAddress = new Uri($"http://{mail.Hostname}:{mail.GetMappedPublicPort(8025)}") };
            const string email = "customer@minishop.test";
            const string password = "Integration-Customer-42";

            (await client.GetAsync("/health")).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/cart")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/hangfire")).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/auth/register", new { email })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode);

            var token = await Eventually(async () =>
            {
                var listing = await inbox.GetFromJsonAsync<JsonElement>("/api/v1/messages");
                if (listing.GetProperty("messages").GetArrayLength() == 0) return null;
                var id = listing.GetProperty("messages")[0].GetProperty("ID").GetString();
                var message = await inbox.GetFromJsonAsync<JsonElement>($"/api/v1/message/{id}");
                var match = Regex.Match(message.GetProperty("HTML").GetString() ?? "", "token=([A-F0-9]{64})");
                return match.Success ? match.Groups[1].Value : null;
            });
            (await client.PostAsJsonAsync("/api/auth/confirm", new { token, password })).EnsureSuccessStatusCode();
            var session = await Read(await client.PostAsJsonAsync("/api/auth/login", new { email, password }));
            var refresh = session.GetProperty("refreshToken").GetString();
            session = await Read(await client.PostAsJsonAsync("/api/auth/refresh", new { token = refresh }));
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await client.PostAsJsonAsync("/api/auth/refresh", new { token = refresh })).StatusCode);

            var currentAccess = session.GetProperty("accessToken").GetString()!;
            var handler = new JwtSecurityTokenHandler();
            var claims = handler.ReadJwtToken(currentAccess).Claims.Where(x => x.Type is "sub" or "ver" or "role");
            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt__Key"]));
            var expired = handler.WriteToken(new JwtSecurityToken("MiniShop", "MiniShop.Client", claims,
                expires: DateTime.UtcNow.AddMinutes(-1),
                signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expired);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/cart")).StatusCode);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", currentAccess);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/hangfire")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/categories", new { name = "Admin only" })).StatusCode);
            var product = (await client.GetFromJsonAsync<JsonElement>("/api/products"))[0];
            var productId = product.GetProperty("id").GetString();
            (await client.PutAsJsonAsync($"/api/cart/{productId}", new { quantity = 1 })).EnsureSuccessStatusCode();
            var order = await Read(await client.PostAsJsonAsync("/api/orders", new { }));
            Assert.Equal("Pending", order.GetProperty("status").GetString());

            await Eventually(async () =>
            {
                var cart = await client.GetFromJsonAsync<JsonElement>("/api/cart");
                var current = await client.GetFromJsonAsync<JsonElement>($"/api/products/{productId}");
                var orders = await client.GetFromJsonAsync<JsonElement>("/api/orders");
                var messages = await inbox.GetFromJsonAsync<JsonElement>("/api/v1/messages");
                return !cart.EnumerateObject().Any()
                    && current.GetProperty("stock").GetInt32() == product.GetProperty("stock").GetInt32() - 1
                    && orders[0].GetProperty("stockProcessed").GetBoolean()
                    && messages.GetProperty("messages").EnumerateArray().Any(x => x.GetProperty("Subject").GetString() == "Siparişin alındı")
                    ? "processed" : null;
            });
            var rotated = session.GetProperty("refreshToken").GetString();
            (await client.PostAsJsonAsync("/api/auth/logout", new { token = rotated })).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await client.PostAsJsonAsync("/api/auth/refresh", new { token = rotated })).StatusCode);
        }
        finally
        {
            foreach (var (key, value) in original) Environment.SetEnvironmentVariable(key, value);
        }
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using (response)
        {
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static async Task<string> Eventually(Func<Task<string?>> check)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (!timeout.IsCancellationRequested)
        {
            if (await check() is { } value) return value;
            await Task.Delay(500);
        }
        throw new TimeoutException("Beklenen entegrasyon sonucu oluşmadı.");
    }
}
