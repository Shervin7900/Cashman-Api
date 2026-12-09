using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Notification : BaseEntity
{
    public string UserId { get; set; } = string.Empty;

    /// <summary>Stable key used to avoid raising the same alert twice for the same period.</summary>
    public string Key { get; set; } = string.Empty;

    public string Type { get; set; } = "info";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string IconTone { get; set; } = "info";
    public bool IsRead { get; set; }
    public DateTime OccurredAt { get; set; }
}
