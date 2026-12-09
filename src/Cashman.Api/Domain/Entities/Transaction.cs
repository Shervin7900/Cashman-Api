using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Transaction : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public decimal AmountIrr { get; set; }
    public string Kind { get; set; } = TransactionKinds.Expense;
    public Guid CategoryId { get; set; }
    public Guid? AccountId { get; set; }
    public string? Note { get; set; }
    public DateTime OccurredAt { get; set; }
    public string EnteredCurrency { get; set; } = "IRR";
    public decimal? EnteredAmount { get; set; }

    /// <summary>IRR per one unit of <see cref="EnteredCurrency"/> at the time the expense was saved.</summary>
    public decimal? FxRate { get; set; }

    /// <summary>Client timestamp used by the offline outbox to resolve last-write-wins conflicts.</summary>
    public DateTime ClientUpdatedAt { get; set; }
}
