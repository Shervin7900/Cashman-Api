using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Features.Goals;
using Cashman.Api.Features.Settings;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Mapping;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using Cashman.Api.Infrastructure.Services;
using BaseApi.Domain.Common;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Sync;

// ---------- Requests ----------

public sealed class SyncPushRequest
{
    public List<SyncTransactionItem> Items { get; set; } = new();
}

public sealed class SyncPullRequest
{
    /// <summary>Only return records touched at or after this UTC timestamp.</summary>
    public DateTime? Since { get; set; }
}

// ---------- Endpoints ----------

public sealed class SyncPushEndpoint(CashmanDbContext db, NotificationService notifications)
    : Endpoint<SyncPushRequest, Result<SyncPushResultDto>>
{
    public override void Configure()
    {
        Post("/api/sync/push");
        Description(x => x
            .WithTags("Cashman - Sync")
            .WithSummary("Flush the offline outbox (last-write-wins by clientUpdatedAt)")
            .WithDescription(
                "Applies the transactions queued while offline.\n\n" +
                "**Body** - `items`: array of transactions, each with `id`, `kind`, `amountIrr` (or " +
                "`enteredAmount` + `enteredCurrency`), `categorySlug`, optional `accountId`, `note`, " +
                "`occurredAt` and `clientUpdatedAt`.\n\n" +
                "**Rules**\n" +
                "- Last-write-wins: an existing row is updated only when the incoming `clientUpdatedAt` is " +
                "newer; otherwise the id is returned in `skipped`.\n" +
                "- Invalid kinds, unknown categories, kind/category mismatches and non-positive amounts " +
                "are also skipped.\n" +
                "- Applied expense items re-evaluate budgets.\n\n" +
                "**Response data** - `applied` and `skipped` id lists, server time and the stamped " +
                "`lastSyncedAt`.")
            .Accepts<SyncPushRequest>("application/json")
            .Produces<Result<SyncPushResultDto>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(SyncPushRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<SyncPushResultDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var applied = new List<Guid>();
        var skipped = new List<Guid>();
        var touchedCategories = new HashSet<Guid>();

        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Slug, ct);
        var ids = req.Items.Select(i => i.Id).ToList();
        var existing = ids.Count == 0
            ? new Dictionary<Guid, Transaction>()
            : await db.Transactions.Where(t => t.UserId == userId && ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);

        var now = DateTime.UtcNow;

        foreach (var item in req.Items)
        {
            var kind = (item.Kind ?? string.Empty).Trim().ToLowerInvariant();
            if (!TransactionKinds.IsValid(kind))
            {
                skipped.Add(item.Id);
                continue;
            }

            var defaultSlug = kind == TransactionKinds.Income ? "salary" : "other";
            var slug = string.IsNullOrWhiteSpace(item.CategorySlug) ? defaultSlug : item.CategorySlug.Trim().ToLowerInvariant();
            if (!categories.TryGetValue(slug, out var category) || category.Kind != kind)
            {
                skipped.Add(item.Id);
                continue;
            }

            var currency = string.IsNullOrWhiteSpace(item.EnteredCurrency)
                ? profile.HomeCurrency
                : item.EnteredCurrency.Trim().ToUpperInvariant();
            if (!CurrencyCatalog.IsSupported(currency)) currency = CurrencyCatalog.BaseCurrency;

            var amountIrr = item.AmountIrr;
            if (amountIrr <= 0 && item.EnteredAmount is > 0)
                amountIrr = CurrencyCatalog.ToIrr(item.EnteredAmount.Value, currency);
            if (amountIrr <= 0)
            {
                skipped.Add(item.Id);
                continue;
            }

            var stamp = item.ClientUpdatedAt ?? now;

            existing.TryGetValue(item.Id, out var row);
            if (row is not null && row.ClientUpdatedAt > stamp)
            {
                skipped.Add(item.Id);
                continue;
            }

            if (row is null)
            {
                row = new Transaction { Id = item.Id, UserId = userId };
                db.Transactions.Add(row);
            }

            row.Kind = kind;
            row.CategoryId = category.Id;
            row.AccountId = item.AccountId;
            row.Note = string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim();
            row.OccurredAt = item.OccurredAt ?? (row.OccurredAt == default ? now : row.OccurredAt);
            row.AmountIrr = amountIrr;
            row.EnteredCurrency = currency;
            row.EnteredAmount = item.EnteredAmount;
            row.FxRate = item.FxRate;
            row.ClientUpdatedAt = stamp;
            applied.Add(item.Id);

            if (kind == TransactionKinds.Expense) touchedCategories.Add(category.Id);
        }

        profile.LastSyncedAt = now;
        await db.SaveChangesAsync(ct);

        foreach (var categoryId in touchedCategories)
        {
            var window = MonthWindow.Current();
            await notifications.EvaluateBudgetAsync(userId, categoryId, window, ct);
        }

        await db.SaveChangesAsync(ct);

        var result = new SyncPushResultDto(applied, skipped, now, profile.LastSyncedAt);
        await Send.ResponseAsync(Result<SyncPushResultDto>.Success(result, $"{applied.Count} applied, {skipped.Count} skipped."), 200, ct);
    }
}

public sealed class SyncPullEndpoint(CashmanDbContext db) : Endpoint<SyncPullRequest, Result<SyncPullDto>>
{
    public override void Configure()
    {
        Get("/api/sync/pull");
        Description(x => x
            .WithTags("Cashman - Sync")
            .WithSummary("Fetch server changes since the last sync")
            .WithDescription(
                "Fetches server changes for the device cache.\n\n" +
                "**Query parameters** - `since` (ISO 8601 UTC): transactions are limited to " +
                "`clientUpdatedAt >= since`, budgets and goals to their last modification. Omit it for " +
                "a full pull.\n\n" +
                "**Response data** - up to 500 mapped transactions, budgets, goals, the current settings " +
                "snapshot, server time and the stamped `lastSyncedAt`.")
            .Produces<Result<SyncPullDto>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(SyncPullRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<SyncPullDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var since = req.Since;
        var now = DateTime.UtcNow;
        var (categories, accounts) = await TransactionMapper.LoadRefsAsync(db, userId, ct);

        var transactionQuery = db.Transactions.AsNoTracking().Where(t => t.UserId == userId);
        if (since is { } tSince) transactionQuery = transactionQuery.Where(t => t.ClientUpdatedAt >= tSince);

        var transactions = await transactionQuery
            .OrderByDescending(t => t.OccurredAt)
            .Take(500)
            .ToListAsync(ct);

        var budgetQuery = db.Budgets.AsNoTracking().Where(b => b.UserId == userId);
        if (since is { } bSince)
            budgetQuery = budgetQuery.Where(b => (b.LastModifiedAt ?? b.CreatedAt) >= bSince);

        var budgets = await budgetQuery.OrderBy(b => b.CreatedAt).ToListAsync(ct);

        var goalQuery = db.Goals.AsNoTracking().Where(g => g.UserId == userId);
        if (since is { } gSince)
            goalQuery = goalQuery.Where(g => (g.LastModifiedAt ?? g.CreatedAt) >= gSince);

        var goals = await goalQuery.OrderBy(g => g.CreatedAt).ToListAsync(ct);

        profile.LastSyncedAt = now;
        await db.SaveChangesAsync(ct);

        var result = new SyncPullDto(
            now,
            profile.LastSyncedAt,
            transactions.Select(t => TransactionMapper.ToDto(t, categories, accounts)).ToList(),
            budgets.Where(b => categories.ContainsKey(b.CategoryId))
                .Select(b => BudgetService.ToDto(b, categories[b.CategoryId]))
                .ToList(),
            goals.Select(GoalService.ToDto).ToList(),
            SettingsProjection.From(profile));

        await Send.ResponseAsync(Result<SyncPullDto>.Success(result), 200, ct);
    }
}
