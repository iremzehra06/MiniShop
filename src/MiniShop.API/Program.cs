using RabbitMQ.Client;
using System.Text.Json.Serialization;
using FluentValidation;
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
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<IOrderConsumer>(sp => sp.GetRequiredService<OrderService>());
builder.Services.AddSingleton(new ConnectionFactory { Uri = new Uri(config["RabbitMQ:Uri"]!) });
builder.Services.AddSingleton<OrdersBus>();
builder.Services.AddSingleton<IEventBus>(sp => sp.GetRequiredService<OrdersBus>());
builder.Services.AddHostedService<OrderWorker>();
builder.Services.AddHostedService<OrderDispatcher>();
builder.Services.AddDbContext<ShopDb>(options => options.UseNpgsql(db));
builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<ShopDb>());
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(config.GetConnectionString("Redis")!));
builder.Services.AddSingleton<RedisStore>();
builder.Services.AddSingleton<ICacheService>(sp => sp.GetRequiredService<RedisStore>());
builder.Services.AddSingleton<ICartStore>(sp => sp.GetRequiredService<RedisStore>());
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddSingleton(new MailSettings(config["Mail:Host"]!, config.GetValue<int>("Mail:Port"), config["Mail:From"]!,
    config.GetValue<bool>("Mail:StartTls"), config["Mail:User"], config["Mail:Password"]));
builder.Services.AddSingleton<IEmailService, MailService>();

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
            var claims = context.Principal;
            if (!Guid.TryParse(claims?.FindFirst("sub")?.Value, out var id) ||
                !int.TryParse(claims.FindFirst("ver")?.Value, out var version) ||
                !await context.HttpContext.RequestServices.GetRequiredService<ShopDb>().Users.AnyAsync(
                    x => x.Id == id && x.TokenVersion == version && x.IsEmailConfirmed, context.HttpContext.RequestAborted))
                context.Fail("Invalid account or token version.");
        }
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("Admin", policy => policy.RequireRole(nameof(MiniShop.Domain.Role.Admin)));

var app = builder.Build();
app.UseExceptionHandler();
app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapAuth();
app.MapShop();
await using (var scope = app.Services.CreateAsyncScope())
{
    var services = scope.ServiceProvider;
    await StartupData.Apply(services, config);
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
}
