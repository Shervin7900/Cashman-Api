using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Infrastructure.Mapping;

public static class TransactionMapper
{
    public static async Task<(Dictionary<Guid, Category> Categories, Dictionary<Guid, Account> Accounts)> LoadRefsAsync(
        CashmanDbContext db, string userId, CancellationToken ct)
    {
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .ToDictionaryAsync(a => a.Id, ct);
        return (categories, accounts);
    }

    public static TransactionDto ToDto(
        Transaction transaction,
        IReadOnlyDictionary<Guid, Category> categories,
        IReadOnlyDictionary<Guid, Account> accounts)
    {
        categories.TryGetValue(transaction.CategoryId, out var category);

        AccountRefDto? account = null;
        if (transaction.AccountId is { } accountId && accounts.TryGetValue(accountId, out var found))
            account = new AccountRefDto(found.Id, found.Name, found.Institution, found.Kind);

        return new TransactionDto(
            transaction.Id,
            transaction.Kind,
            transaction.AmountIrr,
            new CategoryRefDto(
                transaction.CategoryId,
                category?.Slug ?? "other",
                category?.Name ?? "Other",
                category?.IconKey ?? "wallet",
                category?.Tone ?? "info",
                category?.Kind ?? TransactionKinds.Expense),
            account,
            transaction.Note,
            transaction.OccurredAt,
            transaction.EnteredCurrency,
            transaction.EnteredAmount,
            transaction.FxRate);
    }
}
