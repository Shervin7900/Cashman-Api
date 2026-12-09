using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Mapping;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using Cashman.Api.Infrastructure.Services;
using BaseApi.Domain.Common;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Dashboard;

public sealed class DashboardRequest
{
    /// <summary>Month year in UTC; defaults to the current year.</summary>
    public int? Year { get; set; }

    /// <summary>Month number 1-12 in UTC; defaults to the current month.</summary>
    public int? Month { get; set; }
}

public sealed class DashboardEndpoint(CashmanDbContext db, BudgetService budgets)
    : Endpoint<DashboardRequest, Result<DashboardDto>>
{
    public override void Configure()
    {
        Get("/api/dashboard");
        Description(x => x
            .WithTags("Cashman - Dashboard")
            .WithSummary("Owner, month, safe-to-spend, budgets and recent activity")
            .WithDescription(
                "Composes the whole home screen for one month.\n\n" +
                "**Query parameters** - `year` / `month` in UTC; defaults to the current month.\n\n" +
                "**Response data**\n" +
                "- `owner` - name, first name, initials, home currency and language.\n" +
                "- `month` - year, month, days in month and days left.\n" +
                "- `safeToSpend` - the smaller of remaining budget and (income - spent), with a " +
                "per-day allowance, percent and status.\n" +
                "- `stats` - spent with previous-month delta, saved this month with delta.\n" +
                "- `budgets` - per-category budget items.\n" +
                "- `recent` - the five latest transactions.\n" +
                "- `weekly` - the weekly insight; plus `unreadNotifications` and `sync`.")
            .Produces<Result<DashboardDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(DashboardRequest req, CancellationToken ct)
    {
        if (!MonthWindow.TryCreate(req.Year, req.Month, out var window, out var error))
        {
            await Send.ResponseAsync(Result<DashboardDto>.Failure(error!), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<DashboardDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var overview = await budgets.GetOverviewAsync(userId, window, ct);
        var (spent, income, spentDelta) = await LedgerInsights.MonthTotalsAsync(db, userId, window, ct);

        var previous = window.Previous;
        var saved = await db.GoalContributions.AsNoTracking()
            .Where(c => c.UserId == userId && c.OccurredAt >= window.StartUtc && c.OccurredAt < window.EndUtc)
            .SumAsync(c => c.AmountIrr, ct);
        var savedPrevious = await db.GoalContributions.AsNoTracking()
            .Where(c => c.UserId == userId && c.OccurredAt >= previous.StartUtc && c.OccurredAt < previous.EndUtc)
            .SumAsync(c => c.AmountIrr, ct);

        decimal safeToSpend;
        string status;
        string statusLabel;
        decimal percentOfBudget;

        if (overview.TotalLimitIrr > 0)
        {
            safeToSpend = Math.Min(Math.Max(0, overview.TotalRemainingIrr), Math.Max(0, income - spent));
            (status, statusLabel) = BudgetStatus.For(spent, overview.TotalLimitIrr);
            percentOfBudget = BudgetStatus.Percent(safeToSpend, overview.TotalLimitIrr);
        }
        else
        {
            safeToSpend = Math.Max(0, income - spent);
            (status, statusLabel) = BudgetStatus.For(0, 0);
            percentOfBudget = 0;
        }

        var dailyAllowance = window.DaysLeft > 0
            ? Math.Round(safeToSpend / window.DaysLeft, 0)
            : 0;

        var (categories, accounts) = await TransactionMapper.LoadRefsAsync(db, userId, ct);
        var recent = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.OccurredAt)
            .ThenByDescending(t => t.CreatedAt)
            .Take(5)
            .ToListAsync(ct);

        var week = await LedgerInsights.WeeklyAsync(db, userId, ct);
        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == userId && !n.IsRead, ct);

        var result = new DashboardDto(
            new DashboardOwnerDto(profile.DisplayName, profile.FirstName, profile.AvatarInitials, profile.HomeCurrency, profile.Language),
            new DashboardMonthDto(window.Year, window.Month, window.DaysInMonth, window.DaysLeft),
            new SafeToSpendDto(safeToSpend, dailyAllowance, percentOfBudget, status, statusLabel),
            new DashboardStatsDto(spent, spentDelta, saved, saved - savedPrevious),
            overview.Categories,
            recent.Select(t => TransactionMapper.ToDto(t, categories, accounts)).ToList(),
            week,
            unread,
            new DashboardSyncDto(profile.LastSyncedAt, true));

        await Send.ResponseAsync(Result<DashboardDto>.Success(result), 200, ct);
    }
}
