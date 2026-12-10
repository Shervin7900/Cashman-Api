using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using Cashman.Api.Infrastructure.Services;
using BaseApi.Domain.Common;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Budgets;

// ---------- Requests ----------

public sealed class BudgetOverviewRequest
{
    /// <summary>Month year in UTC; defaults to the current year.</summary>
    public int? Year { get; set; }

    /// <summary>Month number 1-12 in UTC; defaults to the current month.</summary>
    public int? Month { get; set; }
}

public sealed class SaveBudgetRequest
{
    /// <summary>Expense category id from GET /api/budgets/categories. Send this or categorySlug.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Expense category slug, used when categoryId is omitted.</summary>
    public string? CategorySlug { get; set; }

    /// <summary>Monthly limit in IRR; must be greater than zero.</summary>
    public decimal MonthlyLimitIrr { get; set; }

    /// <summary>Carry unspent budget into the next month.</summary>
    public bool Rollover { get; set; }
}

public sealed class UpdateBudgetRequest
{
    /// <summary>Id of the budget to update (also available as the route parameter).</summary>
    public Guid Id { get; set; }

    /// <summary>New monthly limit in IRR; must be greater than zero.</summary>
    public decimal MonthlyLimitIrr { get; set; }

    /// <summary>Carry unspent budget into the next month.</summary>
    public bool Rollover { get; set; }
}

public sealed class DeleteBudgetRequest
{
    /// <summary>Id of the budget to delete (also available as the route parameter).</summary>
    public Guid Id { get; set; }
}

public sealed class SaveBudgetValidator : Validator<SaveBudgetRequest>
{
    public SaveBudgetValidator()
    {
        RuleFor(x => x.MonthlyLimitIrr).GreaterThan(0).WithMessage("Monthly limit must be greater than zero.");
        RuleFor(x => x).Must(x => x.CategoryId is not null || !string.IsNullOrWhiteSpace(x.CategorySlug))
            .WithMessage("Send categoryId or categorySlug.");
    }
}

public sealed class UpdateBudgetValidator : Validator<UpdateBudgetRequest>
{
    public UpdateBudgetValidator()
    {
        RuleFor(x => x.MonthlyLimitIrr).GreaterThan(0).WithMessage("Monthly limit must be greater than zero.");
    }
}

// ---------- Endpoints ----------

public sealed class BudgetOverviewEndpoint(BudgetService budgets)
    : Endpoint<BudgetOverviewRequest, Result<BudgetOverviewDto>>
{
    public override void Configure()
    {
        Get("/api/budgets/overview");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Monthly budget usage, status and per-day allowance")
            .WithDescription(
                "Budget usage for a month.\n\n" +
                "**Query parameters** - `year` / `month` in UTC; defaults to the current month.\n\n" +
                "**Response data** - totals across budgets, overall status (`onTrack` below 80%, " +
                "`nearLimit` from 80%, `over` from 100%), days left, per-day allowance and one item " +
                "per budget with limit, spent, remaining, percent and status.")
            .Produces<Result<BudgetOverviewDto>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(BudgetOverviewRequest req, CancellationToken ct)
    {
        if (!MonthWindow.TryCreate(req.Year, req.Month, out var window, out var error))
        {
            await Send.ResponseAsync(Result<BudgetOverviewDto>.Failure(ApiErrors.InvalidMonth(error!)), 400, ct);
            return;
        }

        var userId = HttpContext.User.GetUserId();
        var overview = await budgets.GetOverviewAsync(userId, window, ct);
        await Send.ResponseAsync(Result<BudgetOverviewDto>.Success(overview), 200, ct);
    }
}

public sealed class ListBudgetsEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<IReadOnlyList<BudgetDto>>>
{
    public override void Configure()
    {
        Get("/api/budgets");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Every budget with its category")
            .WithDescription(
                "Lists all budgets of the signed-in user, oldest first, each with its category " +
                "(id, slug, name, icon, limit and rollover flag).")
            .Produces<Result<IReadOnlyList<BudgetDto>>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var rows = await db.Budgets.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderBy(b => b.CreatedAt)
            .ToListAsync(ct);

        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);

        var result = rows
            .Where(b => categories.ContainsKey(b.CategoryId))
            .Select(b => BudgetService.ToDto(b, categories[b.CategoryId]))
            .ToList();

        await Send.ResponseAsync(Result<IReadOnlyList<BudgetDto>>.Success(result), 200, ct);
    }
}

public sealed class BudgetCategoriesEndpoint(CashmanDbContext db)
    : EndpointWithoutRequest<Result<IReadOnlyList<CategoryRefDto>>>
{
    public override void Configure()
    {
        Get("/api/budgets/categories");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Expense categories that can receive a budget")
            .WithDescription(
                "Expense-only categories ordered for the budget wizard. Income categories are excluded " +
                "because budgets only track spending.")
            .Produces<Result<IReadOnlyList<CategoryRefDto>>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.Kind == TransactionKinds.Expense)
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryRefDto(c.Id, c.Slug, c.Name, c.IconKey, c.Tone, c.Kind))
            .ToListAsync(ct);

        await Send.ResponseAsync(Result<IReadOnlyList<CategoryRefDto>>.Success(categories), 200, ct);
    }
}

public sealed class CreateBudgetEndpoint(CashmanDbContext db) : Endpoint<SaveBudgetRequest, Result<BudgetDto>>
{
    public override void Configure()
    {
        Post("/api/budgets");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Create a monthly budget for a category")
            .WithDescription(
                "Creates a monthly budget for exactly one expense category.\n\n" +
                "**Body**\n" +
                "- `categoryId` or `categorySlug` - the expense category.\n" +
                "- `monthlyLimitIrr` - limit in IRR (> 0).\n" +
                "- `rollover` - carry unspent budget into the next month.\n\n" +
                "**Errors**\n" +
                "- `404` - unknown category.\n" +
                "- `400` - the category is an income category.\n" +
                "- `409` - the category already has a budget (one budget per category).")
            .Accepts<SaveBudgetRequest>("application/json")
            .Produces<Result<BudgetDto>>(201)
            .Produces<Result>(400)
            .Produces<Result>(404)
            .Produces<Result>(409));
    }

    public override async Task HandleAsync(SaveBudgetRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();

        Category? category;
        if (req.CategoryId is { } categoryId)
        {
            category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        }
        else
        {
            var slug = req.CategorySlug!.Trim().ToLowerInvariant();
            category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        }

        if (category is null)
        {
            await Send.ResponseAsync(Result<BudgetDto>.Failure(ApiErrors.BudgetCategoryNotFound()), 404, ct);
            return;
        }

        if (category.Kind != TransactionKinds.Expense)
        {
            await Send.ResponseAsync(Result<BudgetDto>.Failure(ApiErrors.BudgetCategoryKindInvalid()), 400, ct);
            return;
        }

        var exists = await db.Budgets.AnyAsync(b => b.UserId == userId && b.CategoryId == category.Id, ct);
        if (exists)
        {
            await Send.ResponseAsync(Result<BudgetDto>.Failure(ApiErrors.BudgetDuplicateCategory(category.Name, category.Id)), 409, ct);
            return;
        }

        var budget = new Budget
        {
            UserId = userId,
            CategoryId = category.Id,
            MonthlyLimitIrr = req.MonthlyLimitIrr,
            Rollover = req.Rollover
        };

        db.Budgets.Add(budget);
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<BudgetDto>.Success(BudgetService.ToDto(budget, category), "Budget created."), 201, ct);
    }
}

public sealed class UpdateBudgetEndpoint(CashmanDbContext db) : Endpoint<UpdateBudgetRequest, Result<BudgetDto>>
{
    public override void Configure()
    {
        Put("/api/budgets/{id}");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Change a budget limit or rollover flag")
            .WithDescription(
                "Replaces the limit and rollover flag of one of your budgets.\n\n" +
                "**Errors**\n" +
                "- `400` - limit is not greater than zero.\n" +
                "- `404` - the budget does not belong to you.")
            .Accepts<UpdateBudgetRequest>("application/json")
            .Produces<Result<BudgetDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(UpdateBudgetRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var budget = await db.Budgets.FirstOrDefaultAsync(b => b.Id == req.Id && b.UserId == userId, ct);
        if (budget is null)
        {
            await Send.ResponseAsync(Result<BudgetDto>.Failure(ApiErrors.BudgetNotFound()), 404, ct);
            return;
        }

        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == budget.CategoryId, ct);
        if (category is null)
        {
            await Send.ResponseAsync(Result<BudgetDto>.Failure(ApiErrors.BudgetCategoryNotFound()), 404, ct);
            return;
        }

        budget.MonthlyLimitIrr = req.MonthlyLimitIrr;
        budget.Rollover = req.Rollover;
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<BudgetDto>.Success(BudgetService.ToDto(budget, category), "Budget updated."), 200, ct);
    }
}

public sealed class DeleteBudgetEndpoint(CashmanDbContext db) : Endpoint<DeleteBudgetRequest, Result<bool>>
{
    public override void Configure()
    {
        Delete("/api/budgets/{id}");
        Description(x => x
            .WithTags("Cashman - Budgets")
            .WithSummary("Delete a budget")
            .WithDescription(
                "Deletes one of your budgets by route id. Transactions are untouched.\n\n" +
                "**Errors** - `404` `budget.not_found` when the budget does not belong to you.")
            .Produces<Result<bool>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(DeleteBudgetRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var budget = await db.Budgets.FirstOrDefaultAsync(b => b.Id == req.Id && b.UserId == userId, ct);
        if (budget is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.BudgetNotFound()), 404, ct);
            return;
        }

        db.Budgets.Remove(budget);
        await db.SaveChangesAsync(ct);
        await Send.ResponseAsync(Result<bool>.Success(true, "Budget deleted."), 200, ct);
    }
}
