using System.Globalization;
using System.Text;
using Cashman.Api.Contracts;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using BaseApi.Domain.Common;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Profile;

public sealed class ProfileStatsEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<ProfileStatsDto>>
{
    public override void Configure()
    {
        Get("/api/profile/stats");
        Description(x => x
            .WithTags("Cashman - Profile")
            .WithSummary("Ledger counts shown on the profile and goals screens")
            .WithDescription(
                "Returns three counters for the signed-in user: all transactions, all budgets and " +
                "non-archived goals.")
            .Produces<Result<ProfileStatsDto>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var stats = new ProfileStatsDto(
            await db.Transactions.AsNoTracking().CountAsync(t => t.UserId == userId, ct),
            await db.Budgets.AsNoTracking().CountAsync(b => b.UserId == userId, ct),
            await db.Goals.AsNoTracking().CountAsync(g => g.UserId == userId && !g.IsArchived, ct));

        await Send.ResponseAsync(Result<ProfileStatsDto>.Success(stats), 200, ct);
    }
}

public sealed class AccountsEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<IReadOnlyList<AccountDto>>>
{
    public override void Configure()
    {
        Get("/api/profile/accounts");
        Description(x => x
            .WithTags("Cashman - Profile")
            .WithSummary("Accounts available to the expense form")
            .WithDescription(
                "Lists the money accounts owned by the signed-in user, default account first, then by " +
                "creation date. New registrations start with Cash, Card and Auto-pay.")
            .Produces<Result<IReadOnlyList<AccountDto>>>(200));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.IsDefault)
            .ThenBy(a => a.CreatedAt)
            .Select(a => new AccountDto(a.Id, a.Name, a.Institution, a.Kind, a.IsDefault))
            .ToListAsync(ct);

        await Send.ResponseAsync(Result<IReadOnlyList<AccountDto>>.Success(accounts), 200, ct);
    }
}

public sealed class ExportTransactionsEndpoint(CashmanDbContext db) : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/api/profile/export");
        Description(x => x
            .WithTags("Cashman - Profile")
            .WithSummary("Download every transaction as CSV")
            .WithDescription(
                "Streams all transactions of the signed-in user as a UTF-8 CSV attachment named " +
                "`cashman-transactions-<yyyyMMdd>.csv`.\n\n" +
                "**Columns** - `Date, Kind, Category, Account, Note, AmountIrr, EnteredCurrency, " +
                "EnteredAmount, FxRate`.\n\n" +
                "The response is the raw file (no JSON envelope). All other JSON endpoints return the standard Result envelope (`data`/`error`/`meta`).")
            .Produces(200, contentType: "text/csv"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();

        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);

        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.OccurredAt)
            .ToListAsync(ct);

        var csv = new StringBuilder();
        csv.AppendLine("Date,Kind,Category,Account,Note,AmountIrr,EnteredCurrency,EnteredAmount,FxRate");

        foreach (var t in rows)
        {
            categories.TryGetValue(t.CategoryId, out var category);
            string? accountName = null;
            if (t.AccountId is { } accountId && accounts.TryGetValue(accountId, out var account))
                accountName = account.Name;

            csv.Append(CultureInfo.InvariantCulture, $"{t.OccurredAt:yyyy-MM-dd},");
            csv.Append(CultureInfo.InvariantCulture, $"{t.Kind},");
            csv.Append(Quote(category?.Name ?? "Other")).Append(',');
            csv.Append(Quote(accountName)).Append(',');
            csv.Append(Quote(t.Note)).Append(',');
            csv.Append(CultureInfo.InvariantCulture, $"{t.AmountIrr},");
            csv.Append(CultureInfo.InvariantCulture, $"{t.EnteredCurrency},");
            csv.Append(CultureInfo.InvariantCulture, $"{t.EnteredAmount?.ToString(CultureInfo.InvariantCulture)},");
            csv.AppendLine(CultureInfo.InvariantCulture, $"{t.FxRate?.ToString(CultureInfo.InvariantCulture)}");
        }

        var bytes = Encoding.UTF8.GetBytes(csv.ToString());
        HttpContext.Response.ContentType = "text/csv; charset=utf-8";
        HttpContext.Response.Headers.ContentDisposition =
            $"attachment; filename=\"cashman-transactions-{DateTime.UtcNow:yyyyMMdd}.csv\"";
        await HttpContext.Response.Body.WriteAsync(bytes, ct);
    }

    private static string Quote(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
    }
}
