using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Category : BaseEntity
{
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = TransactionKinds.Expense;
    public string IconKey { get; set; } = "wallet";
    public string Tone { get; set; } = "ok";
    public bool IsSystem { get; set; } = true;
    public int SortOrder { get; set; }
}

public static class TransactionKinds
{
    public const string Expense = "expense";
    public const string Income = "income";

    public static bool IsValid(string? value) =>
        value is Expense or Income;
}
