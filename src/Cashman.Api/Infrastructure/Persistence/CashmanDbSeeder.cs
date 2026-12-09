using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Persistence;

public static class CashmanDbSeeder
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CashmanDbContext>();

        await db.Database.EnsureCreatedAsync();

        if (!await db.Categories.AnyAsync())
        {
            db.Categories.AddRange(SystemCategorySeed.All);
            await db.SaveChangesAsync();
        }
    }
}
