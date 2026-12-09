using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Goal : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal TargetIrr { get; set; }
    public decimal SavedIrr { get; set; }
    public DateTime? TargetDate { get; set; }
    public string IconKey { get; set; } = "goal";
    public bool IsArchived { get; set; }
}
