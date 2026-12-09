using BaseApi.Domain.Common;

namespace Cashman.Api.Domain.Entities;

public class CashmanUserProfile : BaseEntity
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string AvatarInitials { get; set; } = string.Empty;
    public string HomeCurrency { get; set; } = "IRR";
    public bool SecondaryDisplay { get; set; } = true;
    public string Language { get; set; } = "en";
    public string Appearance { get; set; } = "system";
    public string QuietHours { get; set; } = "22:00-07:00";
    public DateTime? LastSyncedAt { get; set; }

    public string FirstName
    {
        get
        {
            var name = DisplayName.Trim();
            var space = name.IndexOf(' ');
            return space > 0 ? name[..space] : name;
        }
    }
}
