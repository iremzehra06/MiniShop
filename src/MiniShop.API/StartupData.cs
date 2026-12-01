using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MiniShop.Domain;
using MiniShop.Persistence;

namespace MiniShop.API;

public static class StartupData
{
    public static async Task Apply(IServiceProvider services, IConfiguration config)
    {
        var shop = services.GetRequiredService<ShopDb>();
        await shop.Database.MigrateAsync();
        var email = config["Admin:Email"]?.Trim().ToLowerInvariant();
        var password = config["Admin:Password"];
        if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(password) &&
            !await shop.Users.AnyAsync(user => user.Email == email))
        {
            var admin = new User { Email = email, Role = Role.Admin, IsEmailConfirmed = true };
            admin.PasswordHash = services.GetRequiredService<IPasswordHasher<User>>().HashPassword(admin, password);
            shop.Users.Add(admin);
        }
        if (config.GetValue<bool>("SeedDemoCatalog") && !await shop.Categories.AnyAsync())
        {
            var desk = new Category { Name = "Masaüstü" };
            var travel = new Category { Name = "Seyahat" };
            shop.Categories.AddRange(desk, travel);
            shop.Products.AddRange(
                new Product { Name = "Çizgisiz Defter", Price = 195, Stock = 24, CategoryId = desk.Id },
                new Product { Name = "Seramik Kupa", Price = 320, Stock = 16, CategoryId = desk.Id },
                new Product { Name = "Çelik Termos", Price = 690, Stock = 12, CategoryId = travel.Id },
                new Product { Name = "Kanvas Çanta", Price = 430, Stock = 18, CategoryId = travel.Id });
        }
        await shop.Save();
    }
}
