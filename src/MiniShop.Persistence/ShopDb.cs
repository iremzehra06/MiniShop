using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Persistence;

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options), IUnitOfWork
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>().HasIndex(x => x.Email).IsUnique();
        model.Entity<User>().Property(x => x.Email).HasMaxLength(254);
        model.Entity<Category>().Property(x => x.Name).HasMaxLength(120);
        model.Entity<Product>().Property(x => x.Name).HasMaxLength(160);
        model.Entity<Product>().Property(x => x.Price).HasPrecision(12, 2);
        model.Entity<Product>().Property(x => x.Stock).IsConcurrencyToken();
        model.Entity<Product>().HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }

    public Task Save() => SaveChangesAsync();
}

public sealed class Repository<T>(ShopDb db) : IRepository<T> where T : Entity
{
    public async Task<T?> Find(Guid id) => await db.Set<T>().FindAsync(id);
    public Task<List<T>> List() => db.Set<T>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
    public void Add(T entity) => db.Set<T>().Add(entity);
    public void Remove(T entity) => db.Set<T>().Remove(entity);
}
