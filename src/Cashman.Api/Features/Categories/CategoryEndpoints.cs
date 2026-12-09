using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Errors;
using BaseApi.Domain.Common;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Categories;

public sealed class ListCategoriesRequest
{
    /// <summary>expense, income or all (default).</summary>
    public string? Kind { get; set; }
}

public sealed class ListCategoriesEndpoint(CashmanDbContext db)
    : Endpoint<ListCategoriesRequest, Result<IReadOnlyList<CategoryRefDto>>>
{
    public override void Configure()
    {
        Get("/api/categories");
        Description(x => x
            .WithTags("Cashman - Categories")
            .WithSummary("Expense and income categories used by the ledger")
            .WithDescription(
                "Lists the seed categories ordered by sort order, together with slug, name, icon key, " +
                "tone and kind.\n\n" +
                "**Query parameters**\n" +
                "- `kind` - `expense`, `income` or `all` (default).\n\n" +
                "Use the `slug` when posting transactions and the `id` when creating budgets.")
            .Produces<Result<IReadOnlyList<CategoryRefDto>>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(ListCategoriesRequest req, CancellationToken ct)
    {
        var kind = string.IsNullOrWhiteSpace(req.Kind) || req.Kind.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? null
            : req.Kind.Trim().ToLowerInvariant();

        if (kind is not null && !TransactionKinds.IsValid(kind))
        {
            await Send.ResponseAsync(Result<IReadOnlyList<CategoryRefDto>>.Failure(ApiErrors.CategoryKindInvalid()), 400, ct);
            return;
        }

        var query = db.Categories.AsNoTracking();
        if (kind is not null) query = query.Where(c => c.Kind == kind);

        var categories = await query
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryRefDto(c.Id, c.Slug, c.Name, c.IconKey, c.Tone, c.Kind))
            .ToListAsync(ct);

        await Send.ResponseAsync(Result<IReadOnlyList<CategoryRefDto>>.Success(categories), 200, ct);
    }
}
