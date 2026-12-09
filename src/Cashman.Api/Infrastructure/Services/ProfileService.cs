using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Services;

public sealed class ProfileService(CashmanDbContext db)
{
    public async Task<ProfileDto?> GetAsync(string userId, CancellationToken ct)
    {
        var profile = await db.UserProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null) return null;

        var transactions = await db.Transactions.AsNoTracking().CountAsync(t => t.UserId == userId, ct);
        var budgets = await db.Budgets.AsNoTracking().CountAsync(b => b.UserId == userId, ct);
        var goals = await db.Goals.AsNoTracking().CountAsync(g => g.UserId == userId && !g.IsArchived, ct);

        return Map(profile, transactions, budgets, goals);
    }

    public static ProfileDto Map(CashmanUserProfile profile, int transactions, int budgets, int goals) =>
        new(
            profile.Id,
            profile.DisplayName,
            profile.FirstName,
            profile.Email,
            profile.AvatarInitials,
            profile.HomeCurrency,
            profile.SecondaryDisplay,
            profile.Language,
            profile.Appearance,
            profile.QuietHours,
            profile.LastSyncedAt,
            new ProfileStatsDto(transactions, budgets, goals));

    public static string Initials(string displayName, string email)
    {
        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2) return $"{parts[0][0]}{parts[1][0]}".ToUpperInvariant();
        if (parts.Length == 1 && parts[0].Length >= 2) return parts[0][..2].ToUpperInvariant();
        var local = email.Split('@')[0];
        return local.Length >= 2 ? local[..2].ToUpperInvariant() : local.ToUpperInvariant();
    }
}
