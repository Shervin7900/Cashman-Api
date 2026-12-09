using System.Globalization;
using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Services;

public static class LedgerInsights
{
    public static async Task<(decimal Spent, decimal Income, decimal? SpentDeltaPercent)> MonthTotalsAsync(
        CashmanDbContext db, string userId, MonthWindow window, CancellationToken ct)
    {
        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.OccurredAt >= window.StartUtc && t.OccurredAt < window.EndUtc)
            .Select(t => new { t.Kind, t.AmountIrr })
            .ToListAsync(ct);

        var spent = rows.Where(r => r.Kind == TransactionKinds.Expense).Sum(r => r.AmountIrr);
        var income = rows.Where(r => r.Kind == TransactionKinds.Income).Sum(r => r.AmountIrr);

        var previous = window.Previous;
        var previousSpent = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && t.Kind == TransactionKinds.Expense
                        && t.OccurredAt >= previous.StartUtc
                        && t.OccurredAt < previous.EndUtc)
            .SumAsync(t => t.AmountIrr, ct);

        decimal? delta = previousSpent == 0
            ? null
            : Math.Round((spent - previousSpent) / previousSpent * 100, 1);

        return (spent, income, delta);
    }

    public static async Task<WeeklyInsightDto> WeeklyAsync(CashmanDbContext db, string userId, CancellationToken ct)
    {
        var (start, end) = CashmanTime.CurrentWeek();
        var previousStart = start.AddDays(-7);

        var current = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && t.Kind == TransactionKinds.Expense
                        && t.OccurredAt >= start
                        && t.OccurredAt < end)
            .Select(t => new { t.OccurredAt, t.AmountIrr })
            .ToListAsync(ct);

        var previousTotal = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && t.Kind == TransactionKinds.Expense
                        && t.OccurredAt >= previousStart
                        && t.OccurredAt < start)
            .SumAsync(t => t.AmountIrr, ct);

        var today = DateTime.UtcNow.Date;
        var days = new List<WeekDayDto>(7);
        decimal total = 0;

        for (var i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            var amount = current.Where(t => t.OccurredAt.Date == day).Sum(t => t.AmountIrr);
            total += amount;
            days.Add(new WeekDayDto(
                day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                CashmanTime.WeekdayLetter(day.DayOfWeek),
                amount,
                day == today));
        }

        decimal? delta = previousTotal == 0
            ? null
            : Math.Round((total - previousTotal) / previousTotal * 100, 1);

        return new WeeklyInsightDto(start, total, delta, days);
    }
}
