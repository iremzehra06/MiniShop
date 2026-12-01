namespace MiniShop.Domain;

public enum Role { Customer, Admin }
public abstract class Entity
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

public sealed class User : Entity
{
    public required string Email { get; init; }
    public string PasswordHash { get; set; } = "";
    public Role Role { get; init; }
    public bool IsEmailConfirmed { get; set; }
    public int TokenVersion { get; set; }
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
