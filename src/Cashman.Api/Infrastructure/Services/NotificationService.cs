using System.Globalization;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Services;

public sealed class NotificationService(CashmanDbContext db)
{
    public async Task AddOnceAsync(
        string userId,
        string key,
        string type,
        string title,
        string body,
        string tone,
        DateTime occurredAt,
        CancellationToken ct)
    {
        var exists = await db.Notifications.AnyAsync(n => n.UserId == userId && n.Key == key, ct);
        if (exists) return;

        db.Notifications.Add(new Notification
        {
            UserId = userId,
            Key = key,
            Type = type,
            Title = title,
            Body = body,
            IconTone = tone,
            OccurredAt = occurredAt
        });
    }

    public async Task EvaluateBudgetAsync(string userId, Guid categoryId, MonthWindow window, CancellationToken ct)
    {
        var budget = await db.Budgets.AsNoTracking()
            .FirstOrDefaultAsync(b => b.UserId == userId && b.CategoryId == categoryId, ct);
        if (budget is null || budget.MonthlyLimitIrr <= 0) return;

        var category = await db.Categories.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null) return;

        var spent = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId
                        && t.CategoryId == categoryId
                        && t.Kind == TransactionKinds.Expense
                        && t.OccurredAt >= window.StartUtc
                        && t.OccurredAt < window.EndUtc)
            .SumAsync(t => t.AmountIrr, ct);

        var percent = spent / budget.MonthlyLimitIrr * 100;
        if (percent < 80) return;

        var period = $"{window.Year}-{window.Month:00}";
        var monthName = window.StartUtc.ToString("MMMM", CultureInfo.InvariantCulture);

        if (percent >= 100)
        {
            var over = spent - budget.MonthlyLimitIrr;
            await AddOnceAsync(
                userId,
                $"budget_over:{categoryId}:{period}",
                "budget_over",
                $"{category.Name} is over budget",
                $"Spent {Money(spent)} of {Money(budget.MonthlyLimitIrr)} IRR in {monthName} — over by {Money(over)}.",
                "warn",
                DateTime.UtcNow,
                ct);
            return;
        }

        var left = budget.MonthlyLimitIrr - spent;
        await AddOnceAsync(
            userId,
            $"budget_warning:{categoryId}:{period}",
            "budget_warning",
            $"{category.Name} is at {Math.Floor(percent):0}%",
            $"{Money(left)} IRR left with {window.DaysLeft} days to go. Want to adjust the limit?",
            "warn",
            DateTime.UtcNow,
            ct);
    }

    public async Task EvaluateGoalAsync(string userId, Goal goal, CancellationToken ct)
    {
        if (goal.TargetIrr <= 0 || goal.SavedIrr < goal.TargetIrr) return;

        await AddOnceAsync(
            userId,
            $"goal_reached:{goal.Id}",
            "goal_reached",
            $"Goal reached · {goal.Name}",
            $"You saved {Money(goal.SavedIrr)} IRR. That is the full target — nice pace.",
            "ok",
            DateTime.UtcNow,
            ct);
    }

    public static string Money(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
