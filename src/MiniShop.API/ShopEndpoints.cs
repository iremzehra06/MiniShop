using FluentValidation;
using Hangfire;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.API;

public static class ShopEndpoints
{
    public static void MapShop(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        var products = api.MapGroup("/products");
        products.MapGet("/", (CatalogService catalog) => catalog.Products());
        products.MapGet("/{id:guid}", async (Guid id, IRepository<Product> repo) => Found(await repo.Find(id)));
        products.MapPost("/", async (ProductInput input, CatalogService catalog) =>
        {
            var product = await catalog.WriteProduct(null, input);
            return Results.Created($"/api/products/{product!.Id}", product);
        }).RequireAuthorization("Admin");
        products.MapPut("/{id:guid}", async (Guid id, ProductInput input, CatalogService catalog) =>
            Found(await catalog.WriteProduct(id, input))).RequireAuthorization("Admin");
        products.MapDelete("/{id:guid}", async (Guid id, IRepository<Product> repo, CatalogService catalog) =>
            Deleted(await catalog.Delete(id, repo))).RequireAuthorization("Admin");

        var categories = api.MapGroup("/categories");
        categories.MapGet("/", (CatalogService catalog) => catalog.Categories());
        categories.MapGet("/{id:guid}", async (Guid id, IRepository<Category> repo) => Found(await repo.Find(id)));
        categories.MapPost("/", async (CategoryInput input, CatalogService catalog) =>
        {
            var category = await catalog.WriteCategory(null, input);
            return Results.Created($"/api/categories/{category!.Id}", category);
        }).RequireAuthorization("Admin");
        categories.MapPut("/{id:guid}", async (Guid id, CategoryInput input, CatalogService catalog) =>
            Found(await catalog.WriteCategory(id, input))).RequireAuthorization("Admin");
        categories.MapDelete("/{id:guid}", async (Guid id, IRepository<Category> repo, CatalogService catalog) =>
            Deleted(await catalog.Delete(id, repo))).RequireAuthorization("Admin");

        var cart = api.MapGroup("/cart").RequireAuthorization();
        cart.MapGet("/", async (HttpContext context, ICartStore store) => (await store.Read(context.User.UserId())).Items);
        cart.MapPut("/{id:guid}", async (Guid id, CartInput input, HttpContext context,
            IRepository<Product> repo, ICartStore store, IBackgroundJobClient jobs) =>
        {
            if (input.Quantity < 0 || input.Quantity > 1000)
                throw new ValidationException("Miktar 0 ile 1000 arasında olmalı.");
            if (input.Quantity > 0 && await repo.Find(id) is not { } product)
                return Results.NotFound();
            var userId = context.User.UserId();
            var version = await store.Update(userId, id, input.Quantity);
            jobs.Schedule<ShopJobs>(x => x.Remind(userId, version), TimeSpan.FromHours(24));
            return Results.NoContent();
        });
        cart.MapDelete("/{id:guid}", async (Guid id, HttpContext context, ICartStore store, IBackgroundJobClient jobs) =>
        {
            var userId = context.User.UserId();
            var version = await store.Update(userId, id, 0);
            jobs.Schedule<ShopJobs>(x => x.Remind(userId, version), TimeSpan.FromHours(24));
            return Results.NoContent();
        });

        var orders = api.MapGroup("/orders").RequireAuthorization();
        orders.MapGet("/", (HttpContext context, OrderService service) => service.List(context.User.UserId()));
        orders.MapPost("/", async (HttpContext context, OrderService service, IBackgroundJobClient jobs) =>
        {
            var order = await service.Checkout(context.User.UserId());
            jobs.Enqueue<ShopJobs>(x => x.DispatchOrder(order.Id));
            return Results.Accepted(value: order);
        });
        orders.MapGet("/all", (OrderService service) => service.List(null)).RequireAuthorization("Admin");
        orders.MapPut("/{id:guid}/status", async (Guid id, OrderStatusInput input, OrderService service) =>
            Found(await service.UpdateStatus(id, input.Status))).RequireAuthorization("Admin");
    }

    private static IResult Found<T>(T? value) => value is null ? Results.NotFound() : Results.Ok(value);
    private static IResult Deleted(bool deleted) => deleted ? Results.NoContent() : Results.NotFound();
}
