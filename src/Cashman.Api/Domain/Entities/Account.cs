using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class Account : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Institution { get; set; } = string.Empty;
    public string Kind { get; set; } = "cash";
    public bool IsDefault { get; set; }
}
