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
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Transactions;

// ---------- Requests ----------

public sealed class ListTransactionsRequest
{
    /// <summary>Month year in UTC; defaults to the current year.</summary>
    public int? Year { get; set; }

    /// <summary>Month number 1-12 in UTC; defaults to the current month.</summary>
    public int? Month { get; set; }

    /// <summary>all (default), expense or income.</summary>
    public string? Kind { get; set; }

    /// <summary>1-based page number over the filtered transactions.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Page size, clamped to 1-100 (default 50).</summary>
    public int PageSize { get; set; } = 50;

    /// <summary>Matches the note or the category name.</summary>
    public string? Search { get; set; }
}

public sealed class MonthRequest
{
    /// <summary>Month year in UTC; defaults to the current year.</summary>
    public int? Year { get; set; }

    /// <summary>Month number 1-12 in UTC; defaults to the current month.</summary>
    public int? Month { get; set; }
}

public class SaveTransactionRequest
{
    /// <summary>expense (default) or income.</summary>
    public string Kind { get; set; } = TransactionKinds.Expense;

    /// <summary>Amount in <see cref="Currency"/>; IRR when no currency is sent.</summary>
    public decimal Amount { get; set; }

    /// <summary>Display currency: IRR (default), USD, EUR, AED or TRY. The ledger always stores IRR.</summary>
    public string? Currency { get; set; }

    /// <summary>Category slug from GET /api/categories; defaults to other (expense) or salary (income).</summary>
    public string? CategorySlug { get; set; }

    /// <summary>Optional account id from GET /api/profile/accounts.</summary>
    public Guid? AccountId { get; set; }

    /// <summary>Free-text note, max 80 characters.</summary>
    public string? Note { get; set; }

    /// <summary>When the money moved; defaults to now (UTC).</summary>
    public DateTime? OccurredAt { get; set; }

    /// <summary>Client edit stamp used for last-write-wins sync; defaults to now (UTC).</summary>
    public DateTime? ClientUpdatedAt { get; set; }
}

public sealed class UpdateTransactionRequest : SaveTransactionRequest
{
    /// <summary>Id of the transaction to replace (also available as the route parameter).</summary>
    public Guid Id { get; set; }
}

public sealed class DeleteTransactionRequest
{
    /// <summary>Id of the transaction to delete (also available as the route parameter).</summary>
    public Guid Id { get; set; }
}

public sealed class SaveTransactionValidator : Validator<SaveTransactionRequest>
{
    public SaveTransactionValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("Amount must be greater than zero.");
        RuleFor(x => x.Kind).Must(TransactionKinds.IsValid).WithMessage("Kind must be expense or income.");
        RuleFor(x => x.Currency).Must(CurrencyCatalog.IsSupported)
            .When(x => !string.IsNullOrWhiteSpace(x.Currency))
            .WithMessage("Unsupported currency.");
        RuleFor(x => x.CategorySlug).MaximumLength(40).When(x => x.CategorySlug is not null);
        RuleFor(x => x.Note).MaximumLength(80).When(x => x.Note is not null);
    }
}

// ---------- Shared command helpers ----------

internal static class TransactionCommands
{
    public static async Task<(Category? Category, string? Error)> ResolveCategoryAsync(
        CashmanDbContext db, string kind, string? slug, CancellationToken ct)
    {
        var target = string.IsNullOrWhiteSpace(slug)
            ? (kind == TransactionKinds.Income ? "salary" : "other")
            : slug.Trim().ToLowerInvariant();

        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == target, ct);
        if (category is null) return (null, $"Unknown category '{target}'.");
        if (category.Kind != kind) return (null, $"'{category.Name}' is a {category.Kind} category.");
        return (category, null);
    }

    public static (string Currency, decimal AmountIrr, decimal EnteredAmount, decimal? FxRate) ResolveAmount(
        decimal amount, string? currency, string homeCurrency)
    {
        var code = string.IsNullOrWhiteSpace(currency) ? homeCurrency : currency.Trim().ToUpperInvariant();
        var info = CurrencyCatalog.Find(code) ?? CurrencyCatalog.Find(CurrencyCatalog.BaseCurrency)!;
        return (info.Code, CurrencyCatalog.ToIrr(amount, info.Code), amount, info.RateToIrr == 1 ? null : info.RateToIrr);
    }

    public static string? CleanNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();
}

// ---------- Endpoints ----------

public sealed class ListTransactionsEndpoint(CashmanDbContext db)
    : Endpoint<ListTransactionsRequest, Result<TransactionListDto>>
{
    public override void Configure()
    {
        Get("/api/transactions");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Month ledger grouped by day")
            .WithDescription(
                "Returns one month of the ledger grouped by day, newest first. Day labels use the " +
                "`Today - 12 Nov` style.\n\n" +
                "**Query parameters**\n" +
                "- `year` / `month` - target month in UTC; defaults to the current month.\n" +
                "- `kind` - `all` (default), `expense` or `income`.\n" +
                "- `page` / `pageSize` - paging over individual transactions; `pageSize` is clamped to 1-100.\n" +
                "- `search` - case-insensitive match on the note or the category name.\n\n" +
                "**Response data** - paging metadata, month totals with the previous-month delta, and day " +
                "groups holding the mapped transactions.")
            .Produces<Result<TransactionListDto>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(ListTransactionsRequest req, CancellationToken ct)
    {
        if (!MonthWindow.TryCreate(req.Year, req.Month, out var window, out var error))
        {
            await Send.ResponseAsync(Result<TransactionListDto>.Failure(ApiErrors.InvalidMonth(error!)), 400, ct);
            return;
        }

        var kind = string.IsNullOrWhiteSpace(req.Kind) || req.Kind.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? null
            : req.Kind.Trim().ToLowerInvariant();

        if (kind is not null && !TransactionKinds.IsValid(kind))
        {
            await Send.ResponseAsync(Result<TransactionListDto>.Failure(ApiErrors.TransactionKindInvalid()), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var (categories, accounts) = await TransactionMapper.LoadRefsAsync(db, userId, ct);

        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.OccurredAt >= window.StartUtc && t.OccurredAt < window.EndUtc)
            .OrderByDescending(t => t.OccurredAt)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        if (kind is not null) rows = rows.Where(t => t.Kind == kind).ToList();

        if (!string.IsNullOrWhiteSpace(req.Search))
        {
            var term = req.Search.Trim();
            rows = rows.Where(t =>
                    (t.Note?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (categories.TryGetValue(t.CategoryId, out var c)
                        && c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var (spent, income, delta) = await LedgerInsights.MonthTotalsAsync(db, userId, window, ct);

        var page = Math.Max(1, req.Page);
        var pageSize = Math.Clamp(req.PageSize, 1, 100);
        var totalCount = rows.Count;
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var pageItems = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var groups = pageItems
            .GroupBy(t => t.OccurredAt.Date)
            .OrderByDescending(g => g.Key)
            .Select(g => new TransactionDayGroupDto(
                g.Key.ToString("yyyy-MM-dd"),
                CashmanTime.DayGroupLabel(g.Key),
                g.Sum(t => t.AmountIrr),
                g.Select(t => TransactionMapper.ToDto(t, categories, accounts)).ToList()))
            .ToList();

        var result = new TransactionListDto(
            window.Year, window.Month, page, pageSize, totalCount, totalPages,
            spent, income, delta, groups);

        await Send.ResponseAsync(Result<TransactionListDto>.Success(result), 200, ct);
    }
}

public sealed class TransactionSummaryEndpoint(CashmanDbContext db)
    : Endpoint<MonthRequest, Result<TransactionSummaryDto>>
{
    public override void Configure()
    {
        Get("/api/transactions/summary");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Month totals, deltas and daily allowance")
            .WithDescription(
                "Month totals for the summary cards: spent, income, net, previous-month spend delta, " +
                "transaction count, days in month/left and the implied daily allowance " +
                "(`(income - spent) / days left`, floored at zero).\n\n" +
                "**Query parameters** - `year` / `month` in UTC; defaults to the current month.")
            .Produces<Result<TransactionSummaryDto>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(MonthRequest req, CancellationToken ct)
    {
        if (!MonthWindow.TryCreate(req.Year, req.Month, out var window, out var error))
        {
            await Send.ResponseAsync(Result<TransactionSummaryDto>.Failure(ApiErrors.InvalidMonth(error!)), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var (spent, income, delta) = await LedgerInsights.MonthTotalsAsync(db, userId, window, ct);
        var count = await db.Transactions.AsNoTracking()
            .CountAsync(t => t.UserId == userId && t.OccurredAt >= window.StartUtc && t.OccurredAt < window.EndUtc, ct);

        var dailyAllowance = window.DaysLeft > 0
            ? Math.Round(Math.Max(0, income - spent) / window.DaysLeft, 0)
            : 0;

        var result = new TransactionSummaryDto(
            window.Year, window.Month, spent, income, income - spent, delta,
            count, window.DaysInMonth, window.DaysLeft, dailyAllowance);

        await Send.ResponseAsync(Result<TransactionSummaryDto>.Success(result), 200, ct);
    }
}

public sealed class WeeklyInsightEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<WeeklyInsightDto>>
{
    public override void Configure()
    {
        Get("/api/transactions/insights/weekly");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Spend per day for the current week")
            .WithDescription(
                "Monday-start week insight: total spend, delta versus the previous week, and seven day " +
                "buckets (`date`, `label`, `amountIrr`, `isToday`) for the weekly chart.")
            .Produces<Result<WeeklyInsightDto>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var insight = await LedgerInsights.WeeklyAsync(db, userId, ct);
        await Send.ResponseAsync(Result<WeeklyInsightDto>.Success(insight), 200, ct);
    }
}

public sealed class CreateTransactionEndpoint(CashmanDbContext db, NotificationService notifications)
    : Endpoint<SaveTransactionRequest, Result<TransactionDto>>
{
    public override void Configure()
    {
        Post("/api/transactions");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Record an expense or income")
            .WithDescription(
                "Records an expense or income and returns the mapped transaction.\n\n" +
                "**Body**\n" +
                "- `kind` - `expense` (default) or `income`.\n" +
                "- `amount` - amount in `currency`; IRR when no currency is sent.\n" +
                "- `currency` - optional display currency (IRR, USD, EUR, AED, TRY). The ledger always " +
                "stores IRR and keeps the entered amount and rate.\n" +
                "- `categorySlug` - from `GET /api/categories`; defaults to `other` for expenses and " +
                "`salary` for income, and must match the kind.\n" +
                "- `accountId`, `note` (max 80 chars), `occurredAt`, `clientUpdatedAt` - optional.\n\n" +
                "**Side effects** - expense saves re-evaluate the category budget and may raise a " +
                "near-limit or over-budget notification.")
            .Accepts<SaveTransactionRequest>("application/json")
            .Produces<Result<TransactionDto>>(201)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(SaveTransactionRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<TransactionDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var kind = req.Kind.Trim().ToLowerInvariant();
        var (category, error) = await TransactionCommands.ResolveCategoryAsync(db, kind, req.CategorySlug, ct);
        if (category is null)
        {
            var err = error?.Contains("Unknown category", StringComparison.OrdinalIgnoreCase) == true ? ApiErrors.CategoryUnknown(req.CategorySlug ?? string.Empty) : error?.Contains("is a", StringComparison.OrdinalIgnoreCase) == true ? ApiErrors.CategoryKindMismatchFromMessage(error!, req.CategorySlug ?? string.Empty) : ApiErrors.FromLegacy(error ?? "Invalid category.", 400);
            await Send.ResponseAsync(Result<TransactionDto>.Failure(err), 400, ct);
            return;
        }

        var money = TransactionCommands.ResolveAmount(req.Amount, req.Currency, profile.HomeCurrency);
        var now = DateTime.UtcNow;

        var transaction = new Transaction
        {
            UserId = userId,
            Kind = kind,
            CategoryId = category.Id,
            AccountId = req.AccountId,
            Note = TransactionCommands.CleanNote(req.Note),
            OccurredAt = req.OccurredAt ?? now,
            EnteredCurrency = money.Currency,
            EnteredAmount = money.EnteredAmount,
            FxRate = money.FxRate,
            AmountIrr = money.AmountIrr,
            ClientUpdatedAt = req.ClientUpdatedAt ?? now
        };

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync(ct);

        if (kind == TransactionKinds.Expense)
        {
            await notifications.EvaluateBudgetAsync(
                userId, category.Id, new MonthWindow(transaction.OccurredAt.Year, transaction.OccurredAt.Month), ct);
            await db.SaveChangesAsync(ct);
        }

        var (categories, accounts) = await TransactionMapper.LoadRefsAsync(db, userId, ct);
        var dto = TransactionMapper.ToDto(transaction, categories, accounts);
        await Send.ResponseAsync(Result<TransactionDto>.Success(dto, "Transaction saved."), 201, ct);
    }
}

public sealed class UpdateTransactionEndpoint(CashmanDbContext db, NotificationService notifications)
    : Endpoint<UpdateTransactionRequest, Result<TransactionDto>>
{
    public override void Configure()
    {
        Put("/api/transactions/{id}");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Edit a transaction")
            .WithDescription(
                "Replaces every editable field of one of your transactions (same body as create) and " +
                "re-evaluates the category budget for expenses. `clientUpdatedAt` defaults to the server " +
                "time.\n\n" +
                "**Errors**\n" +
                "- `400` - unknown/mismatched category or unsupported currency.\n" +
                "- `404` - the transaction does not belong to you.")
            .Accepts<UpdateTransactionRequest>("application/json")
            .Produces<Result<TransactionDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(UpdateTransactionRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<TransactionDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var transaction = await db.Transactions.FirstOrDefaultAsync(t => t.Id == req.Id && t.UserId == userId, ct);
        if (transaction is null)
        {
            await Send.ResponseAsync(Result<TransactionDto>.Failure(ApiErrors.TransactionNotFound()), 404, ct);
            return;
        }

        var kind = req.Kind.Trim().ToLowerInvariant();
        var (category, error) = await TransactionCommands.ResolveCategoryAsync(db, kind, req.CategorySlug, ct);
        if (category is null)
        {
            var err = error?.Contains("Unknown category", StringComparison.OrdinalIgnoreCase) == true ? ApiErrors.CategoryUnknown(req.CategorySlug ?? string.Empty) : error?.Contains("is a", StringComparison.OrdinalIgnoreCase) == true ? ApiErrors.CategoryKindMismatchFromMessage(error!, req.CategorySlug ?? string.Empty) : ApiErrors.FromLegacy(error ?? "Invalid category.", 400);
            await Send.ResponseAsync(Result<TransactionDto>.Failure(err), 400, ct);
            return;
        }

        var money = TransactionCommands.ResolveAmount(req.Amount, req.Currency, profile.HomeCurrency);

        transaction.Kind = kind;
        transaction.CategoryId = category.Id;
        transaction.AccountId = req.AccountId;
        transaction.Note = TransactionCommands.CleanNote(req.Note);
        transaction.OccurredAt = req.OccurredAt ?? transaction.OccurredAt;
        transaction.EnteredCurrency = money.Currency;
        transaction.EnteredAmount = money.EnteredAmount;
        transaction.FxRate = money.FxRate;
        transaction.AmountIrr = money.AmountIrr;
        transaction.ClientUpdatedAt = req.ClientUpdatedAt ?? DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        if (kind == TransactionKinds.Expense)
        {
            await notifications.EvaluateBudgetAsync(
                userId, category.Id, new MonthWindow(transaction.OccurredAt.Year, transaction.OccurredAt.Month), ct);
            await db.SaveChangesAsync(ct);
        }

        var (categories, accounts) = await TransactionMapper.LoadRefsAsync(db, userId, ct);
        var dto = TransactionMapper.ToDto(transaction, categories, accounts);
        await Send.ResponseAsync(Result<TransactionDto>.Success(dto, "Transaction updated."), 200, ct);
    }
}

public sealed class DeleteTransactionEndpoint(CashmanDbContext db)
    : Endpoint<DeleteTransactionRequest, Result<bool>>
{
    public override void Configure()
    {
        Delete("/api/transactions/{id}");
        Description(x => x
            .WithTags("Cashman - Transactions")
            .WithSummary("Delete a transaction")
            .WithDescription(
                "Deletes one of your transactions by route id. Budget notifications already raised are " +
                "left intact.\n\n" +
                "**Errors** - `404` `transaction.not_found` when the transaction does not belong to you.")
            .Produces<Result<bool>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(DeleteTransactionRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var transaction = await db.Transactions.FirstOrDefaultAsync(t => t.Id == req.Id && t.UserId == userId, ct);
        if (transaction is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.TransactionNotFound()), 404, ct);
            return;
        }

        db.Transactions.Remove(transaction);
        await db.SaveChangesAsync(ct);
        await Send.ResponseAsync(Result<bool>.Success(true, "Transaction deleted."), 200, ct);
    }
}
