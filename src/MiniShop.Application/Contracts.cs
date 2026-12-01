using FluentValidation;
using MiniShop.Domain;

namespace MiniShop.Application;

public interface IRepository<T> where T : Entity
{
    Task<T?> Find(Guid id);
    Task<List<T>> List();
    void Add(T entity);
    void Remove(T entity);
}
public interface IUnitOfWork
{
    Task Save();
}
public interface ICacheService
{
    Task<T?> Get<T>(string key);
    Task Set<T>(string key, T value, TimeSpan ttl);
    Task Remove(string key);
}
public record CartSnapshot(Guid Version, Dictionary<Guid, int> Items);
public interface ICartStore
{
    Task<CartSnapshot> Read(Guid userId);
    Task<Guid> Update(Guid userId, Guid productId, int quantity);
    Task ClearIfVersion(Guid userId, Guid version);
}
public interface IEmailService
{
    Task Send(string email, string subject, string html);
}
public interface IEventBus
{
    Task Publish(OrderCreatedEvent message, CancellationToken cancellationToken = default);
}
public record TokenPair(string AccessToken, string RefreshToken, Role Role);
public record RefreshToken(Guid UserId, int Version, DateTimeOffset ExpiresAt);
public interface ITokenService
{
    Task<TokenPair> Issue(User user);
    Task<RefreshToken?> Consume(string token);
    Task<string> IssueAction(Guid userId, string purpose, TimeSpan expiry);
    Task<Guid?> ConsumeAction(string token, string purpose);
}
public interface IOrderConsumer
{
    Task Handle(string operation, OrderCreatedEvent message);
}

public record CategoryInput(string Name);
public record ProductInput(string Name, decimal Price, int Stock, Guid CategoryId);
public record Credentials(string Email, string Password);
public record CartInput(int Quantity);
public record TokenInput(string Token);
public record ResetInput(string Token, string Password);
public record EmailInput(string Email);
public record OrderStatusInput(OrderStatus Status);

public sealed class CategoryValidator : AbstractValidator<CategoryInput>
{
    public CategoryValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
}
public sealed class ProductValidator : AbstractValidator<ProductInput>
{
    public ProductValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160);
        RuleFor(x => x.Price).GreaterThan(0).LessThanOrEqualTo(9999999999m).PrecisionScale(12, 2, true);
        RuleFor(x => x.Stock).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CategoryId).NotEmpty();
    }
}
public sealed class EmailValidator : AbstractValidator<EmailInput>
{
    public EmailValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
    }
}

public sealed class CatalogService(
    IRepository<Category> categories, IRepository<Product> products,
    IUnitOfWork unit, ICacheService cache)
{
    public const string ProductListKey = "catalog:products";
    public Task<List<Category>> Categories() => categories.List();

    public async Task<List<Product>> Products()
    {
        var cached = await cache.Get<List<Product>>(ProductListKey);
        if (cached is not null) return cached;
        var data = await products.List();
        await cache.Set(ProductListKey, data, TimeSpan.FromMinutes(2));
        return data;
    }

    public async Task<Category?> WriteCategory(Guid? id, CategoryInput input)
    {
        await new CategoryValidator().ValidateAndThrowAsync(input);
        var category = id is { } key ? await categories.Find(key) : new Category { Name = input.Name.Trim() };
        if (category is null) return null;
        category.Name = input.Name.Trim();
        if (id is null) categories.Add(category);
        await unit.Save();
        return category;
    }

    public async Task<Product?> WriteProduct(Guid? id, ProductInput input)
    {
        await new ProductValidator().ValidateAndThrowAsync(input);
        if (await categories.Find(input.CategoryId) is null)
            throw new ValidationException("Kategori bulunamadı.");
        var product = id is { } key ? await products.Find(key) : new Product { Name = input.Name.Trim() };
        if (product is null) return null;
        product.Name = input.Name.Trim();
        product.Price = input.Price;
        product.Stock = input.Stock;
        product.CategoryId = input.CategoryId;
        if (id is null) products.Add(product);
        await unit.Save();
        await cache.Remove(ProductListKey);
        return product;
    }

    public async Task<bool> Delete<T>(Guid id, IRepository<T> repository) where T : Entity
    {
        var entity = await repository.Find(id);
        if (entity is null) return false;
        repository.Remove(entity);
        await unit.Save();
        if (entity is Product) await cache.Remove(ProductListKey);
        return true;
    }
}
