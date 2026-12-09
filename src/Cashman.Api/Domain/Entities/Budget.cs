using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Budget : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public decimal MonthlyLimitIrr { get; set; }
    public bool Rollover { get; set; }
}
