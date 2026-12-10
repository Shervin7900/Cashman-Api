using Cashman.Api.Contracts;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using Cashman.Api.Infrastructure.Services;
using BaseApi.Domain.Common;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Goals;

// ---------- Requests ----------

public sealed class ListGoalsRequest
{
    /// <summary>Also return archived goals; false by default.</summary>
    public bool IncludeArchived { get; set; }
}

public sealed class CreateGoalRequest
{
    /// <summary>Goal name, max 80 characters.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Target amount in IRR (> 0).</summary>
    public decimal TargetIrr { get; set; }

    /// <summary>Optional opening balance in IRR; also recorded as the first contribution.</summary>
    public decimal? SavedIrr { get; set; }

    /// <summary>Optional target date (UTC).</summary>
    public DateTime? TargetDate { get; set; }

    /// <summary>Optional icon key, e.g. goal, travel, house; defaults to goal.</summary>
    public string? IconKey { get; set; }
}

public sealed class UpdateGoalRequest
{
    /// <summary>Id of the goal to update (also available as the route parameter).</summary>
    public Guid Id { get; set; }

    /// <summary>Optional new name, max 80 characters.</summary>
    public string? Name { get; set; }

    /// <summary>Optional new target amount in IRR (> 0).</summary>
    public decimal? TargetIrr { get; set; }

    /// <summary>Optional new target date (UTC).</summary>
    public DateTime? TargetDate { get; set; }

    /// <summary>Optional icon key, max 30 characters.</summary>
    public string? IconKey { get; set; }

    /// <summary>Archive or restore the goal.</summary>
    public bool? IsArchived { get; set; }
}

public sealed class DeleteGoalRequest
{
    /// <summary>Id of the goal to delete (also available as the route parameter).</summary>
    public Guid Id { get; set; }
}

public sealed class ContributeGoalRequest
{
    /// <summary>Id of the goal receiving the money (also available as the route parameter).</summary>
    public Guid Id { get; set; }

    /// <summary>Amount in <see cref="Currency"/>; defaults to the profile home currency.</summary>
    public decimal Amount { get; set; }

    /// <summary>Optional display currency (IRR, USD, EUR, AED, TRY).</summary>
    public string? Currency { get; set; }

    /// <summary>When the contribution happened; defaults to now (UTC).</summary>
    public DateTime? OccurredAt { get; set; }
}

public sealed class CreateGoalValidator : Validator<CreateGoalRequest>
{
    public CreateGoalValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.TargetIrr).GreaterThan(0).WithMessage("Target must be greater than zero.");
        RuleFor(x => x.SavedIrr).GreaterThanOrEqualTo(0).When(x => x.SavedIrr is not null);
        RuleFor(x => x.IconKey).MaximumLength(30).When(x => x.IconKey is not null);
    }
}

public sealed class UpdateGoalValidator : Validator<UpdateGoalRequest>
{
    public UpdateGoalValidator()
    {
        RuleFor(x => x.Name).MaximumLength(80).When(x => x.Name is not null);
        RuleFor(x => x.TargetIrr).GreaterThan(0).When(x => x.TargetIrr is not null);
        RuleFor(x => x.IconKey).MaximumLength(30).When(x => x.IconKey is not null);
    }
}

public sealed class ContributeGoalValidator : Validator<ContributeGoalRequest>
{
    public ContributeGoalValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("Amount must be greater than zero.");
        RuleFor(x => x.Currency).Must(CurrencyCatalog.IsSupported)
            .When(x => !string.IsNullOrWhiteSpace(x.Currency))
            .WithMessage("Unsupported currency.");
    }
}

// ---------- Mapping ----------

internal static class GoalService
{
    public static GoalDto ToDto(Goal goal)
    {
        var percent = goal.TargetIrr <= 0
            ? 0
            : Math.Round(goal.SavedIrr / goal.TargetIrr * 100, 1);

        return new GoalDto(
            goal.Id,
            goal.Name,
            goal.TargetIrr,
            goal.SavedIrr,
            Math.Max(0, goal.TargetIrr - goal.SavedIrr),
            percent,
            goal.TargetDate,
            goal.IconKey,
            goal.TargetIrr > 0 && goal.SavedIrr >= goal.TargetIrr,
            goal.IsArchived);
    }
}

// ---------- Endpoints ----------

public sealed class ListGoalsEndpoint(CashmanDbContext db) : Endpoint<ListGoalsRequest, Result<IReadOnlyList<GoalDto>>>
{
    public override void Configure()
    {
        Get("/api/goals");
        Description(x => x
            .WithTags("Cashman - Goals")
            .WithSummary("Savings goals with progress")
            .WithDescription(
                "Lists goals with progress (`percent`, `remainingIrr`, `isReached`), active first, then " +
                "soonest target date.\n\n" +
                "**Query parameters** - `includeArchived=true` also returns archived goals.")
            .Produces<Result<IReadOnlyList<GoalDto>>>(200));
    }

    public override async Task HandleAsync(ListGoalsRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var query = db.Goals.AsNoTracking().Where(g => g.UserId == userId);
        if (!req.IncludeArchived) query = query.Where(g => !g.IsArchived);

        var goals = await query
            .OrderBy(g => g.IsArchived)
            .ThenBy(g => g.TargetDate == null)
            .ThenBy(g => g.TargetDate)
            .ThenBy(g => g.CreatedAt)
            .ToListAsync(ct);

        await Send.ResponseAsync(Result<IReadOnlyList<GoalDto>>.Success(goals.Select(GoalService.ToDto).ToList()), 200, ct);
    }
}

public sealed class CreateGoalEndpoint(CashmanDbContext db) : Endpoint<CreateGoalRequest, Result<GoalDto>>
{
    public override void Configure()
    {
        Post("/api/goals");
        Description(x => x
            .WithTags("Cashman - Goals")
            .WithSummary("Create a savings goal")
            .WithDescription(
                "Creates a savings goal.\n\n" +
                "**Body**\n" +
                "- `name` - max 80 characters.\n" +
                "- `targetIrr` - target amount in IRR (> 0).\n" +
                "- `savedIrr` - optional opening balance; also recorded as a contribution.\n" +
                "- `targetDate` - optional target date (UTC).\n" +
                "- `iconKey` - optional icon, defaults to `goal`.")
            .Accepts<CreateGoalRequest>("application/json")
            .Produces<Result<GoalDto>>(201)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(CreateGoalRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var now = DateTime.UtcNow;
        var saved = req.SavedIrr ?? 0;

        var goal = new Goal
        {
            UserId = userId,
            Name = req.Name.Trim(),
            TargetIrr = req.TargetIrr,
            SavedIrr = saved,
            TargetDate = req.TargetDate,
            IconKey = string.IsNullOrWhiteSpace(req.IconKey) ? "goal" : req.IconKey.Trim()
        };

        db.Goals.Add(goal);

        if (saved > 0)
        {
            db.GoalContributions.Add(new GoalContribution
            {
                UserId = userId,
                GoalId = goal.Id,
                AmountIrr = saved,
                OccurredAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await Send.ResponseAsync(Result<GoalDto>.Success(GoalService.ToDto(goal), "Goal created."), 201, ct);
    }
}

public sealed class UpdateGoalEndpoint(CashmanDbContext db, NotificationService notifications)
    : Endpoint<UpdateGoalRequest, Result<GoalDto>>
{
    public override void Configure()
    {
        Put("/api/goals/{id}");
        Description(x => x
            .WithTags("Cashman - Goals")
            .WithSummary("Rename, retarget or archive a goal")
            .WithDescription(
                "Partially updates a goal: only the fields you send change (`name`, `targetIrr`, " +
                "`targetDate`, `iconKey`, `isArchived`). Reaching the target raises a `goal_reached` " +
                "notification once.\n\n" +
                "**Errors**\n" +
                "- `400` - a supplied value fails validation.\n" +
                "- `404` - the goal does not belong to you.")
            .Accepts<UpdateGoalRequest>("application/json")
            .Produces<Result<GoalDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(UpdateGoalRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var goal = await db.Goals.FirstOrDefaultAsync(g => g.Id == req.Id && g.UserId == userId, ct);
        if (goal is null)
        {
            await Send.ResponseAsync(Result<GoalDto>.Failure(ApiErrors.GoalNotFound()), 404, ct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(req.Name)) goal.Name = req.Name.Trim();
        if (req.TargetIrr is { } target) goal.TargetIrr = target;
        if (req.TargetDate is { } targetDate) goal.TargetDate = targetDate;
        if (!string.IsNullOrWhiteSpace(req.IconKey)) goal.IconKey = req.IconKey.Trim();
        if (req.IsArchived is { } archived) goal.IsArchived = archived;

        await db.SaveChangesAsync(ct);
        await notifications.EvaluateGoalAsync(userId, goal, ct);
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<GoalDto>.Success(GoalService.ToDto(goal), "Goal updated."), 200, ct);
    }
}

public sealed class DeleteGoalEndpoint(CashmanDbContext db) : Endpoint<DeleteGoalRequest, Result<bool>>
{
    public override void Configure()
    {
        Delete("/api/goals/{id}");
        Description(x => x
            .WithTags("Cashman - Goals")
            .WithSummary("Delete a goal and its contributions")
            .WithDescription(
                "Deletes one of your goals together with its contribution history.\n\n" +
                "**Errors** - `404` `goal.not_found` when the goal does not belong to you.")
            .Produces<Result<bool>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(DeleteGoalRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var goal = await db.Goals.FirstOrDefaultAsync(g => g.Id == req.Id && g.UserId == userId, ct);
        if (goal is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.GoalNotFound()), 404, ct);
            return;
        }

        db.GoalContributions.RemoveRange(await db.GoalContributions
            .Where(c => c.GoalId == goal.Id && c.UserId == userId)
            .ToListAsync(ct));
        db.Goals.Remove(goal);
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<bool>.Success(true, "Goal deleted."), 200, ct);
    }
}

public sealed class ContributeGoalEndpoint(CashmanDbContext db, NotificationService notifications)
    : Endpoint<ContributeGoalRequest, Result<GoalDto>>
{
    public override void Configure()
    {
        Post("/api/goals/{id}/contributions");
        Description(x => x
            .WithTags("Cashman - Goals")
            .WithSummary("Add money to a goal")
            .WithDescription(
                "Adds money to a goal.\n\n" +
                "**Body**\n" +
                "- `amount` - in `currency` (profile home currency when omitted).\n" +
                "- `currency` - optional display currency; converted to IRR with the reference rates.\n" +
                "- `occurredAt` - optional; defaults to now (UTC).\n\n" +
                "The amount is added to the saved total, stored as a contribution and the goal is " +
                "re-checked for the reached notification.")
            .Accepts<ContributeGoalRequest>("application/json")
            .Produces<Result<GoalDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(ContributeGoalRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<GoalDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        var goal = await db.Goals.FirstOrDefaultAsync(g => g.Id == req.Id && g.UserId == userId, ct);
        if (goal is null)
        {
            await Send.ResponseAsync(Result<GoalDto>.Failure(ApiErrors.GoalNotFound()), 404, ct);
            return;
        }

        var code = string.IsNullOrWhiteSpace(req.Currency) ? profile.HomeCurrency : req.Currency.Trim().ToUpperInvariant();
        var amountIrr = CurrencyCatalog.ToIrr(req.Amount, code);

        goal.SavedIrr += amountIrr;
        db.GoalContributions.Add(new GoalContribution
        {
            UserId = userId,
            GoalId = goal.Id,
            AmountIrr = amountIrr,
            OccurredAt = req.OccurredAt ?? DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);
        await notifications.EvaluateGoalAsync(userId, goal, ct);
        await db.SaveChangesAsync(ct);

        await Send.ResponseAsync(Result<GoalDto>.Success(GoalService.ToDto(goal), "Contribution saved."), 200, ct);
    }
}
