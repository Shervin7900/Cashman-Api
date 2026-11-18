using Aram.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aram.Api.Infrastructure.Persistence;

public static class AramDbSeeder
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AramDbContext>();

        await db.Database.EnsureCreatedAsync();

        if (!await db.Categories.AnyAsync())
        {
            db.Categories.AddRange(SystemCategorySeed.All);
            await db.SaveChangesAsync();
        }
    }
}
