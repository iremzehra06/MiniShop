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
        await shop.Save();
    }
}
