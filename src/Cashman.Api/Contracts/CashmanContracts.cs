namespace Cashman.Api.Contracts;

// ---------- Shared ----------

public sealed record CategoryRefDto(Guid Id, string Slug, string Name, string IconKey, string Tone, string Kind);

public sealed record AccountRefDto(Guid Id, string Name, string Institution, string Kind);

public sealed record LocaleDto(string Code, string Name, string NativeName, string Direction);

public sealed record CurrencyDto(string Code, int Decimals, string Symbol, decimal RateToIrr, IReadOnlyDictionary<string, string> Names);

// ---------- Auth / profile ----------

public sealed record ProfileStatsDto(int Transactions, int Budgets, int Goals);

public sealed record ProfileDto(
    Guid Id,
    string DisplayName,
    string FirstName,
    string Email,
    string AvatarInitials,
    string HomeCurrency,
    bool SecondaryDisplay,
    string Language,
    string Appearance,
    string QuietHours,
    DateTime? LastSyncedAt,
    ProfileStatsDto Stats);

public sealed record AuthResponseDto(string Token, DateTime ExpiresAtUtc, ProfileDto Profile);

public sealed record ForgotPasswordResponseDto(string Message, string? DevelopmentToken);

// ---------- Transactions ----------

public sealed record TransactionDto(
    Guid Id,
    string Kind,
    decimal AmountIrr,
    CategoryRefDto Category,
    AccountRefDto? Account,
    string? Note,
    DateTime OccurredAt,
    string EnteredCurrency,
    decimal? EnteredAmount,
    decimal? FxRate);

public sealed record TransactionDayGroupDto(string Date, string Label, decimal TotalIrr, IReadOnlyList<TransactionDto> Items);

public sealed record TransactionListDto(
    int Year,
    int Month,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    decimal TotalSpentIrr,
    decimal TotalIncomeIrr,
    decimal? SpentDeltaPercent,
    IReadOnlyList<TransactionDayGroupDto> Groups);

public sealed record TransactionSummaryDto(
    int Year,
    int Month,
    decimal SpentIrr,
    decimal IncomeIrr,
    decimal NetIrr,
    decimal? SpentDeltaPercent,
    int TransactionCount,
    int DaysInMonth,
    int DaysLeft,
    decimal DailyAllowanceIrr);

public sealed record WeekDayDto(string Date, string Label, decimal AmountIrr, bool IsToday);

public sealed record WeeklyInsightDto(DateTime WeekStart, decimal SpentIrr, decimal? DeltaPercent, IReadOnlyList<WeekDayDto> Days);

// ---------- Budgets ----------

public sealed record BudgetItemDto(
    Guid Id,
    Guid CategoryId,
    string CategorySlug,
    string CategoryName,
    string IconKey,
    decimal LimitIrr,
    decimal SpentIrr,
    decimal RemainingIrr,
    decimal PercentUsed,
    string Status,
    string StatusLabel,
    bool Rollover);

public sealed record BudgetOverviewDto(
    int Year,
    int Month,
    decimal TotalLimitIrr,
    decimal TotalSpentIrr,
    decimal TotalRemainingIrr,
    decimal PercentUsed,
    string Status,
    string StatusLabel,
    int DaysLeft,
    decimal PerDayLeftIrr,
    DateTime ResetsOn,
    IReadOnlyList<BudgetItemDto> Categories);

public sealed record BudgetDto(
    Guid Id,
    Guid CategoryId,
    string CategorySlug,
    string CategoryName,
    string IconKey,
    decimal MonthlyLimitIrr,
    bool Rollover);

// ---------- Goals ----------

public sealed record GoalDto(
    Guid Id,
    string Name,
    decimal TargetIrr,
    decimal SavedIrr,
    decimal RemainingIrr,
    decimal Percent,
    DateTime? TargetDate,
    string IconKey,
    bool IsReached,
    bool IsArchived);

// ---------- Notifications ----------

public sealed record NotificationDto(
    Guid Id,
    string Type,
    string Title,
    string Body,
    string IconTone,
    bool IsRead,
    DateTime OccurredAt,
    string RelativeTime);

public sealed record NotificationGroupDto(string Label, IReadOnlyList<NotificationDto> Items);

public sealed record NotificationListDto(string Scope, int UnreadCount, IReadOnlyList<NotificationGroupDto> Groups);

public sealed record NotificationReadDto(Guid Id, bool IsRead, int UnreadCount);

// ---------- Dashboard ----------

public sealed record DashboardOwnerDto(string DisplayName, string FirstName, string Initials, string HomeCurrency, string Language);

public sealed record DashboardMonthDto(int Year, int Month, int DaysInMonth, int DaysLeft);

public sealed record SafeToSpendDto(decimal AmountIrr, decimal DailyAllowanceIrr, decimal PercentOfBudget, string Status, string StatusLabel);

public sealed record DashboardStatsDto(decimal SpentIrr, decimal? SpentDeltaPercent, decimal SavedIrr, decimal SavedDeltaIrr);

public sealed record DashboardSyncDto(DateTime? LastSyncedAt, bool OfflineFirst);

public sealed record DashboardDto(
    DashboardOwnerDto Owner,
    DashboardMonthDto Month,
    SafeToSpendDto SafeToSpend,
    DashboardStatsDto Stats,
    IReadOnlyList<BudgetItemDto> Budgets,
    IReadOnlyList<TransactionDto> RecentTransactions,
    WeeklyInsightDto Week,
    int UnreadNotifications,
    DashboardSyncDto Sync);

// ---------- Settings ----------

public sealed record SettingsDto(
    string DisplayName,
    string Email,
    string AvatarInitials,
    string HomeCurrency,
    bool SecondaryDisplay,
    string Language,
    string Appearance,
    string QuietHours,
    string Version,
    string Privacy,
    DateTime RatesUpdatedAt,
    IReadOnlyList<CurrencyDto> Currencies,
    IReadOnlyList<LocaleDto> Locales);

public sealed record ConversionDto(string From, string To, decimal Amount, decimal Result, decimal Rate, DateTime UpdatedAt);

// ---------- Accounts ----------

public sealed record AccountDto(Guid Id, string Name, string Institution, string Kind, bool IsDefault);

// ---------- Sync ----------

public sealed class SyncTransactionItem
{
    /// <summary>Client-generated id; also the server row id (upsert key).</summary>
    public Guid Id { get; set; }

    /// <summary>expense or income.</summary>
    public string Kind { get; set; } = "expense";

    /// <summary>Amount in IRR. Preferred; falls back to enteredAmount/enteredCurrency.</summary>
    public decimal AmountIrr { get; set; }

    /// <summary>Category slug; defaults to other (expense) or salary (income).</summary>
    public string CategorySlug { get; set; } = "other";

    /// <summary>Optional account id.</summary>
    public Guid? AccountId { get; set; }

    /// <summary>Optional note.</summary>
    public string? Note { get; set; }

    /// <summary>When the money moved; defaults to now (UTC) for new rows.</summary>
    public DateTime? OccurredAt { get; set; }

    /// <summary>Last client edit stamp; decides last-write-wins precedence.</summary>
    public DateTime? ClientUpdatedAt { get; set; }

    /// <summary>Currency the user typed; defaults to the profile home currency.</summary>
    public string? EnteredCurrency { get; set; }

    /// <summary>Amount in enteredCurrency; converted to IRR when AmountIrr is zero.</summary>
    public decimal? EnteredAmount { get; set; }

    /// <summary>Optional exchange rate kept for display.</summary>
    public decimal? FxRate { get; set; }
}

public sealed record SyncPushResultDto(
    IReadOnlyList<Guid> Applied,
    IReadOnlyList<Guid> Skipped,
    DateTime ServerTime,
    DateTime? LastSyncedAt);

public sealed record SyncPullDto(
    DateTime ServerTime,
    DateTime? LastSyncedAt,
    IReadOnlyList<TransactionDto> Transactions,
    IReadOnlyList<BudgetDto> Budgets,
    IReadOnlyList<GoalDto> Goals,
    SettingsDto Settings);
