using System.Text.Json.Serialization;
using FluentValidation;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MiniShop.API;
using MiniShop.Application;
using MiniShop.Domain;
using MiniShop.Infrastructure;
using MiniShop.Persistence;
using RabbitMQ.Client;
using Scalar.AspNetCore;
using Serilog;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var db = config.GetConnectionString("Shop")!;
var jwt = new JwtSettings("MiniShop", "MiniShop.Client", config["Jwt:Key"] ?? "");
if (System.Text.Encoding.UTF8.GetByteCount(jwt.Key) < 32)
    throw new InvalidOperationException("Jwt:Key must have at least 32 bytes.");

builder.Host.UseSerilog((context, logger) => logger.ReadFrom.Configuration(context.Configuration).WriteTo.Console());
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ShopExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddOpenApi();
builder.Services.AddDbContext<ShopDb>(options => options.UseNpgsql(db));
builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<ShopDb>());
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<ShopJobs>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<IOrderConsumer>(sp => sp.GetRequiredService<OrderService>());
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(config.GetConnectionString("Redis")!));
builder.Services.AddSingleton<RedisStore>();
builder.Services.AddSingleton<ICacheService>(sp => sp.GetRequiredService<RedisStore>());
builder.Services.AddSingleton<ICartStore>(sp => sp.GetRequiredService<RedisStore>());
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<ITokenService>(sp => sp.GetRequiredService<TokenService>());
builder.Services.AddSingleton(new MailSettings(config["Mail:Host"]!, config.GetValue<int>("Mail:Port"), config["Mail:From"]!,
    config.GetValue<bool>("Mail:StartTls"), config["Mail:User"], config["Mail:Password"]));
builder.Services.AddSingleton<IEmailService, MailService>();
builder.Services.AddSingleton(new ConnectionFactory { Uri = new Uri(config["RabbitMQ:Uri"]!), AutomaticRecoveryEnabled = true });
builder.Services.AddSingleton<OrdersBus>();
builder.Services.AddSingleton<IEventBus>(sp => sp.GetRequiredService<OrdersBus>());
builder.Services.AddHostedService<OrderWorker>();
builder.Services.AddHangfire(options => options.UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(db)));
builder.Services.AddHangfireServer();
builder.Services.AddHealthChecks().AddCheck<ShopHealth>("dependencies");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer,
        ValidateAudience = true, ValidAudience = jwt.Audience,
        ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
        ValidateIssuerSigningKey = true, IssuerSigningKey = jwt.SigningKey,
        RoleClaimType = "role", NameClaimType = "sub"
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            if (!await DashboardSession.IsCurrent(context.Principal, context.HttpContext))
                context.Fail("Invalid account or token version.");
        }
    };
}).AddCookie(DashboardSession.Scheme, DashboardSession.Configure);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", policy => policy.RequireRole(nameof(MiniShop.Domain.Role.Admin)))
    .AddPolicy(DashboardSession.Policy, policy => policy.AddAuthenticationSchemes(
        JwtBearerDefaults.AuthenticationScheme, DashboardSession.Scheme).RequireRole(nameof(MiniShop.Domain.Role.Admin)));

var app = builder.Build();
app.UseExceptionHandler();
app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapHealthChecks("/health");
app.MapAuth();
app.MapShop();
app.MapDashboardSession();
app.MapHangfireDashboard("/hangfire", new DashboardOptions { Authorization = [], AppPath = "/admin" })
    .RequireAuthorization(DashboardSession.Policy);

await using (var scope = app.Services.CreateAsyncScope())
{
    var services = scope.ServiceProvider;
    await StartupData.Apply(services, config);
    var jobs = services.GetRequiredService<IRecurringJobManager>();
    jobs.AddOrUpdate<ShopJobs>("daily-sales", x => x.DailyReport(), Cron.Daily(0, 0),
        new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul") });
    jobs.AddOrUpdate<ShopJobs>("order-publish", x => x.DispatchOrders(), Cron.Minutely());
    jobs.AddOrUpdate<ShopJobs>("token-cleanup", x => x.CleanupTokens(), Cron.Hourly());
}
await app.RunAsync();

public partial class Program;

namespace MiniShop.API
{
    public sealed class ShopExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
        {
            var (status, detail) = exception switch
            {
                ValidationException => (400, exception.Message),
                ShopConflict => (409, exception.Message),
                DbUpdateException => (409, "Kayıt değişikliği mevcut verilerle çakışıyor."),
                _ => (500, "İstek işlenirken hata oluştu.")
            };
            context.Response.StatusCode = status;
            return await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = { Status = status, Detail = detail }
            });
        }
    }
    public sealed class ShopHealth(IServiceScopeFactory scopes, IConnectionMultiplexer redis, ConnectionFactory rabbit)
        : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
    {
        public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
            Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken)
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ShopDb>();
            if (!await database.Database.CanConnectAsync(cancellationToken))
                return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("PostgreSQL");
            await redis.GetDatabase().PingAsync().WaitAsync(cancellationToken);
            await using var connection = await rabbit.CreateConnectionAsync(cancellationToken);
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy();
        }
    }
}
