namespace MiniShop.Domain;

public abstract class Entity
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

public sealed class Category : Entity
{
    public required string Name { get; set; }
}

public sealed class Product : Entity
{
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public Guid CategoryId { get; set; }
}
