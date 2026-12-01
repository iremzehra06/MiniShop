using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using MiniShop.API;
using MiniShop.Application;
using MiniShop.Persistence;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog((_, logger) => logger.WriteTo.Console());
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ShopExceptionHandler>();
builder.Services.AddDbContext<ShopDb>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("Shop")));
builder.Services.AddScoped<IUnitOfWork>(services => services.GetRequiredService<ShopDb>());
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<CatalogService>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseSerilogRequestLogging();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapShop();
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<ShopDb>().Database.MigrateAsync();
await app.RunAsync();

public partial class Program;

    public sealed class ShopExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
        {
            var (status, detail) = exception switch
            {
                ValidationException => (400, exception.Message),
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
