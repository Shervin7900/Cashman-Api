using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class GoalContribution : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public Guid GoalId { get; set; }
    public decimal AmountIrr { get; set; }
    public DateTime OccurredAt { get; set; }
}
