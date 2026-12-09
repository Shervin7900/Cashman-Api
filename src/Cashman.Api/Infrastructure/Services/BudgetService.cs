using Cashman.Api.Contracts;
using Cashman.Api.Domain;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Services;

public sealed class BudgetService(CashmanDbContext db)
{
    public async Task<IReadOnlyDictionary<Guid, decimal>> GetSpentByCategoryAsync(
        string userId, MonthWindow window, CancellationToken ct)
    {
        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && t.Kind == TransactionKinds.Expense
                        && t.OccurredAt >= window.StartUtc
                        && t.OccurredAt < window.EndUtc)
            .GroupBy(t => t.CategoryId)
            .Select(g => new { CategoryId = g.Key, Total = g.Sum(t => t.AmountIrr) })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.CategoryId, r => r.Total);
    }

    public async Task<BudgetOverviewDto> GetOverviewAsync(string userId, MonthWindow window, CancellationToken ct)
    {
        var budgets = await db.Budgets.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderBy(b => b.CreatedAt)
            .ToListAsync(ct);

        var categories = await db.Categories.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, ct);

        var spentByCategory = await GetSpentByCategoryAsync(userId, window, ct);

        var items = new List<BudgetItemDto>(budgets.Count);
        foreach (var budget in budgets)
        {
            if (!categories.TryGetValue(budget.CategoryId, out var category)) continue;

            spentByCategory.TryGetValue(budget.CategoryId, out var spent);
            var remaining = budget.MonthlyLimitIrr - spent;
            var (status, label) = BudgetStatus.For(spent, budget.MonthlyLimitIrr);

            items.Add(new BudgetItemDto(
                budget.Id,
                budget.CategoryId,
                category.Slug,
                category.Name,
                category.IconKey,
                budget.MonthlyLimitIrr,
                spent,
                remaining,
                BudgetStatus.Percent(spent, budget.MonthlyLimitIrr),
                status,
                label,
                budget.Rollover));
        }

        var totalLimit = items.Sum(i => i.LimitIrr);
        var totalSpent = items.Sum(i => i.SpentIrr);
        var totalRemaining = totalLimit - totalSpent;
        var percentUsed = BudgetStatus.Percent(totalSpent, totalLimit);
        var totalStatus = BudgetStatus.For(totalSpent, totalLimit);
        var daysLeft = window.DaysLeft;

        return new BudgetOverviewDto(
            window.Year,
            window.Month,
            totalLimit,
            totalSpent,
            totalRemaining,
            percentUsed,
            totalStatus.Status,
            totalStatus.Label,
            daysLeft,
            daysLeft > 0 ? Math.Round(Math.Max(0, totalRemaining) / daysLeft, 0) : 0,
            window.EndUtc,
            items);
    }

    public static BudgetDto ToDto(Budget budget, Category category) =>
        new(budget.Id, budget.CategoryId, category.Slug, category.Name, category.IconKey, budget.MonthlyLimitIrr, budget.Rollover);
}
