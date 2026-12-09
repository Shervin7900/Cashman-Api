using Cashman.Api.Domain;
using Cashman.Api.Domain.Entities;
using BaseApi.Infrastructure.Persistence;
using Duende.IdentityServer.EntityFramework.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cashman.Api.Infrastructure.Persistence;

/// <summary>
/// Cashman's bounded context. It extends the BaseApi context so identity, IdentityServer
/// stores and Cashman tables live in the same database and share one model.
/// </summary>
public class CashmanDbContext : ApplicationDbContext
{
    public CashmanDbContext(
        DbContextOptions<ApplicationDbContext> options,
        IOptions<ConfigurationStoreOptions> configurationStoreOptions,
        IOptions<OperationalStoreOptions> operationalStoreOptions)
        : base(options, configurationStoreOptions, operationalStoreOptions)
    {
    }

    public DbSet<CashmanUserProfile> UserProfiles => Set<CashmanUserProfile>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<GoalContribution> GoalContributions => Set<GoalContribution>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<CashmanUserProfile>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.AvatarInitials).HasMaxLength(4);
            e.Property(x => x.HomeCurrency).HasMaxLength(3);
            e.Property(x => x.Language).HasMaxLength(5);
            e.Property(x => x.Appearance).HasMaxLength(10);
            e.Property(x => x.QuietHours).HasMaxLength(20);
        });

        builder.Entity<Category>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.IconKey).HasMaxLength(30);
            e.Property(x => x.Tone).HasMaxLength(10);
            e.HasData(SystemCategorySeed.All);
        });

        builder.Entity<Account>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Name }).IsUnique();
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Institution).HasMaxLength(60);
            e.Property(x => x.Kind).HasMaxLength(10);
        });

        builder.Entity<Transaction>(e =>
        {
            e.Property(x => x.AmountIrr).HasPrecision(18, 0);
            e.Property(x => x.EnteredAmount).HasPrecision(18, 2);
            e.Property(x => x.FxRate).HasPrecision(18, 4);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Note).HasMaxLength(80);
            e.Property(x => x.EnteredCurrency).HasMaxLength(3);
            e.HasIndex(x => new { x.UserId, x.OccurredAt });
            e.HasIndex(x => new { x.UserId, x.CategoryId });
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Budget>(e =>
        {
            e.Property(x => x.MonthlyLimitIrr).HasPrecision(18, 0);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.CategoryId }).IsUnique();
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Goal>(e =>
        {
            e.Property(x => x.TargetIrr).HasPrecision(18, 0);
            e.Property(x => x.SavedIrr).HasPrecision(18, 0);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.IconKey).HasMaxLength(30);
            e.HasIndex(x => x.UserId);
        });

        builder.Entity<GoalContribution>(e =>
        {
            e.Property(x => x.AmountIrr).HasPrecision(18, 0);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.OccurredAt });
            e.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Notification>(e =>
        {
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Key).HasMaxLength(120);
            e.Property(x => x.Type).HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(140);
            e.Property(x => x.Body).HasMaxLength(400);
            e.Property(x => x.IconTone).HasMaxLength(10);
            e.HasIndex(x => new { x.UserId, x.Key }).IsUnique();
            e.HasIndex(x => new { x.UserId, x.OccurredAt });
        });
    }
}

public static class SystemCategorySeed
{
    private static readonly DateTime SeedTimestamp = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static Category[] All { get; } =
    [
        Build(SystemCategories.Groceries, "groceries", "Groceries", "expense", "cart", "ok", 1),
        Build(SystemCategories.Dining, "dining", "Dining out", "expense", "wallet", "warn", 2),
        Build(SystemCategories.Transport, "transport", "Transport", "expense", "car", "ok", 3),
        Build(SystemCategories.Subscriptions, "subscriptions", "Subscriptions", "expense", "music", "danger", 4),
        Build(SystemCategories.Bills, "bills", "Bills", "expense", "receipt", "warn", 5),
        Build(SystemCategories.Shopping, "shopping", "Shopping", "expense", "bag", "warn", 6),
        Build(SystemCategories.Fun, "fun", "Fun", "expense", "smile", "info", 7),
        Build(SystemCategories.Housing, "housing", "Housing", "expense", "home", "info", 8),
        Build(SystemCategories.Other, "other", "Other", "expense", "wallet", "info", 9),
        Build(SystemCategories.Salary, "salary", "Salary", "income", "in", "ok", 10)
    ];

    public static Category[] Expense { get; } = All.Where(c => c.Kind == "expense").ToArray();

    private static Category Build(Guid id, string slug, string name, string kind, string icon, string tone, int order) => new()
    {
        Id = id,
        Slug = slug,
        Name = name,
        Kind = kind,
        IconKey = icon,
        Tone = tone,
        IsSystem = true,
        SortOrder = order,
        CreatedAt = SeedTimestamp
    };
}
