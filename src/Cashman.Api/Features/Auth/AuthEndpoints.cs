using Cashman.Api.Contracts;
using Cashman.Api.Infrastructure;
using Cashman.Api.Infrastructure.Errors;
using Cashman.Api.Domain.Entities;
using Cashman.Api.Infrastructure.Persistence;
using Cashman.Api.Infrastructure.Security;
using Cashman.Api.Infrastructure.Services;
using BaseApi.Domain.Common;
using BaseApi.Domain.Entities;
using FastEndpoints;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Cashman.Api.Features.Auth;

// ---------- Requests ----------

public sealed class RegisterRequest
{
    /// <summary>Unique login address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>At least 8 characters with a lowercase letter and a digit.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Name shown on the dashboard; initials are derived from it.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Optional home currency (IRR, USD, EUR, AED, TRY). Defaults to IRR.</summary>
    public string? HomeCurrency { get; set; }
}

public sealed class LoginRequest
{
    /// <summary>Email used at registration.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Account password.</summary>
    public string Password { get; set; } = string.Empty;
}

public sealed class ForgotPasswordRequest
{
    /// <summary>Email to send the reset instructions to.</summary>
    public string Email { get; set; } = string.Empty;
}

public sealed class ResetPasswordRequest
{
    /// <summary>Email that requested the reset.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Reset token from the forgot-password step.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>New password (at least 8 characters).</summary>
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class ChangePasswordRequest
{
    /// <summary>Existing password for verification.</summary>
    public string CurrentPassword { get; set; } = string.Empty;

    /// <summary>New password (at least 8 characters).</summary>
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class UpdateProfileRequest
{
    /// <summary>Optional new display name (max 120 characters).</summary>
    public string? DisplayName { get; set; }

    /// <summary>Optional home currency (IRR, USD, EUR, AED, TRY).</summary>
    public string? HomeCurrency { get; set; }

    /// <summary>Show a secondary currency alongside IRR amounts.</summary>
    public bool? SecondaryDisplay { get; set; }

    /// <summary>Optional UI language: en, fa or fr.</summary>
    public string? Language { get; set; }

    /// <summary>Optional appearance: system, light or dark.</summary>
    public string? Appearance { get; set; }

    /// <summary>Optional quiet-hours window, e.g. 22:00-07:00.</summary>
    public string? QuietHours { get; set; }
}

public sealed class DeleteAccountRequest
{
    /// <summary>Must be the literal DELETE to confirm the destructive action.</summary>
    public string Confirm { get; set; } = string.Empty;

    /// <summary>Optional password; when supplied it is verified before deletion.</summary>
    public string? Password { get; set; }
}

// ---------- Validators ----------

public sealed class RegisterValidator : Validator<RegisterRequest>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8)
            .WithMessage("Use at least 8 characters.");
        RuleFor(x => x.HomeCurrency).Must(CurrencyCatalog.IsSupported)
            .When(x => !string.IsNullOrWhiteSpace(x.HomeCurrency))
            .WithMessage("Unsupported currency.");
    }
}

public sealed class LoginValidator : Validator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
    }
}

public sealed class ResetPasswordValidator : Validator<ResetPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Token).NotEmpty();
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8);
    }
}

public sealed class ChangePasswordValidator : Validator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8);
    }
}

public sealed class UpdateProfileValidator : Validator<UpdateProfileRequest>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.DisplayName).MaximumLength(120).When(x => x.DisplayName is not null);
        RuleFor(x => x.HomeCurrency).Must(CurrencyCatalog.IsSupported)
            .When(x => !string.IsNullOrWhiteSpace(x.HomeCurrency))
            .WithMessage("Unsupported currency.");
        RuleFor(x => x.Language).Must(CurrencyCatalog.IsSupportedLanguage)
            .When(x => !string.IsNullOrWhiteSpace(x.Language))
            .WithMessage("Supported languages are en, fa and fr.");
        RuleFor(x => x.Appearance).Must(v => v is "system" or "light" or "dark")
            .When(x => !string.IsNullOrWhiteSpace(x.Appearance))
            .WithMessage("Appearance must be system, light or dark.");
    }
}

// ---------- Endpoints ----------

public sealed class RegisterEndpoint(
    UserManager<ApplicationUser> users,
    CashmanDbContext db,
    JwtTokenService jwt) : Endpoint<RegisterRequest, Result<AuthResponseDto>>
{
    public override void Configure()
    {
        Post("/api/auth/register");
        AllowAnonymous();
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Create an account and return a bearer token")
            .WithDescription(
                "Creates the Identity user, the Cashman profile, three starter accounts (Cash, Card, Auto-pay) " +
                "and a welcome notification, then returns a JWT.\n\n" +
                "**Body**\n" +
                "- `email` - unique login address.\n" +
                "- `password` - at least 8 characters with a lowercase letter and a digit.\n" +
                "- `displayName` - shown on the dashboard; initials are derived from it.\n" +
                "- `homeCurrency` - optional IRR, USD, EUR, AED or TRY; defaults to IRR.\n\n" +
                "**Errors**\n" +
                "- `400` - validation failed or the password policy rejected the value (details in `errors`).")
            .Accepts<RegisterRequest>("application/json")
            .Produces<Result<AuthResponseDto>>(201)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(RegisterRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim();
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        var created = await users.CreateAsync(user, req.Password);

        if (!created.Succeeded)
        {
            var regFields = created.Errors.Select(e =>
            {
                var isDup = e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase);
                var isEmail = e.Code.Contains("Email", StringComparison.OrdinalIgnoreCase) || e.Code.Contains("UserName", StringComparison.OrdinalIgnoreCase);
                var isPassword = e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase);
                var code = isDup ? "validation.duplicate" : (isPassword ? "validation.invalid_value" : "validation.invalid_value");
                var field = isEmail ? "email" : (isPassword ? "password" : "unknown");
                return new BaseApi.Domain.Common.FieldError(field, code, e.Description);
            }).ToList();
            await Send.ResponseAsync(Result<AuthResponseDto>.Failure(ApiErrors.ValidationFailed(regFields)), 400, ct);
            return;
        }

        var profile = new CashmanUserProfile
        {
            UserId = user.Id,
            DisplayName = req.DisplayName.Trim(),
            Email = email,
            AvatarInitials = ProfileService.Initials(req.DisplayName, email),
            HomeCurrency = CurrencyCatalog.IsSupported(req.HomeCurrency) ? req.HomeCurrency!.ToUpperInvariant() : CurrencyCatalog.BaseCurrency
        };

        db.UserProfiles.Add(profile);
        db.Accounts.AddRange(
            new Account { UserId = user.Id, Name = "Cash", Institution = "Melli", Kind = "cash", IsDefault = true },
            new Account { UserId = user.Id, Name = "Card", Institution = "Melli", Kind = "card" },
            new Account { UserId = user.Id, Name = "Auto-pay", Institution = "Melli", Kind = "auto" });
        db.Notifications.Add(new Notification
        {
            UserId = user.Id,
            Key = $"welcome:{user.Id}",
            Type = "welcome",
            Title = "Welcome to Cashman",
            Body = "Add an income and your first expense to see a daily safe-to-spend number.",
            IconTone = "ok",
            OccurredAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);

        var (token, expiresAt) = jwt.Create(user.Id, email, profile.DisplayName);
        var dto = new AuthResponseDto(token, expiresAt,
            new ProfileDto(profile.Id, profile.DisplayName, profile.FirstName, profile.Email, profile.AvatarInitials,
                profile.HomeCurrency, profile.SecondaryDisplay, profile.Language, profile.Appearance, profile.QuietHours,
                profile.LastSyncedAt, new ProfileStatsDto(0, 0, 0)));

        await Send.ResponseAsync(Result<AuthResponseDto>.Success(dto, "Account created."), 201, ct);
    }
}

public sealed class LoginEndpoint(
    UserManager<ApplicationUser> users,
    ProfileService profiles,
    JwtTokenService jwt) : Endpoint<LoginRequest, Result<AuthResponseDto>>
{
    public override void Configure()
    {
        Post("/api/auth/login");
        AllowAnonymous();
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Exchange email and password for a bearer token")
            .WithDescription(
                "Validates the credentials and returns a JWT plus the full profile, so the app can enter " +
                "the dashboard with a single call. Send the token as `Authorization: Bearer <token>` on " +
                "every other endpoint.\n\n" +
                "**Errors**\n" +
                "- `401` - email or password is wrong.\n" +
                "- `409` - the identity exists but has no Cashman profile (re-register or contact support).")
            .Accepts<LoginRequest>("application/json")
            .Produces<Result<AuthResponseDto>>(200)
            .Produces<Result>(401)
            .Produces<Result>(409));
    }

    public override async Task HandleAsync(LoginRequest req, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim());
        if (user is null || !await users.CheckPasswordAsync(user, req.Password))
        {
            await Send.ResponseAsync(Result<AuthResponseDto>.Failure(ApiErrors.InvalidCredentials()), 401, ct);
            return;
        }

        var profile = await profiles.GetAsync(user.Id, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<AuthResponseDto>.Failure(ApiErrors.ProfileMissing()), 409, ct);
            return;
        }

        var (token, expiresAt) = jwt.Create(user.Id, user.Email ?? req.Email, profile.DisplayName);
        await Send.ResponseAsync(Result<AuthResponseDto>.Success(new AuthResponseDto(token, expiresAt, profile)), 200, ct);
    }
}

public sealed class ForgotPasswordEndpoint(
    UserManager<ApplicationUser> users,
    IHostEnvironment environment,
    ILogger<ForgotPasswordEndpoint> logger) : Endpoint<ForgotPasswordRequest, Result<ForgotPasswordResponseDto>>
{
    public override void Configure()
    {
        Post("/api/auth/forgot-password");
        AllowAnonymous();
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Request a password reset token")
            .WithDescription(
                "Accepts an email and always answers with the same message so accounts cannot be enumerated. " +
                "In Development the reset token is returned in `developmentToken`; in other environments it " +
                "is only delivered out-of-band.\n\n" +
                "**Next step** - send the token to `POST /api/auth/reset-password`.")
            .Accepts<ForgotPasswordRequest>("application/json")
            .Produces<Result<ForgotPasswordResponseDto>>(200));
    }

    public override async Task HandleAsync(ForgotPasswordRequest req, CancellationToken ct)
    {
        string? developmentToken = null;
        var user = await users.FindByEmailAsync(req.Email.Trim());
        if (user is not null)
        {
            developmentToken = await users.GeneratePasswordResetTokenAsync(user);
            logger.LogInformation("Password reset token generated for {Email}", user.Email);
        }

        // Never reveal whether the address exists.
        var message = "If that email exists, a reset link has been sent.";
        await Send.ResponseAsync(Result<ForgotPasswordResponseDto>.Success(
            new ForgotPasswordResponseDto(message, environment.IsDevelopment() ? developmentToken : null)), 200, ct);
    }
}

public sealed class ResetPasswordEndpoint(UserManager<ApplicationUser> users)
    : Endpoint<ResetPasswordRequest, Result<bool>>
{
    public override void Configure()
    {
        Post("/api/auth/reset-password");
        AllowAnonymous();
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Finish a password reset")
            .WithDescription(
                "Completes a password reset with the token produced by `POST /api/auth/forgot-password`.\n\n" +
                "**Body**\n" +
                "- `email` - email that requested the reset.\n" +
                "- `token` - reset token.\n" +
                "- `newPassword` - at least 8 characters.\n\n" +
                "**Errors**\n" +
                "- `400` - the token is invalid/expired or the new password fails the policy.")
            .Accepts<ResetPasswordRequest>("application/json")
            .Produces<Result<bool>>(200)
            .Produces<Result>(400));
    }

    public override async Task HandleAsync(ResetPasswordRequest req, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim());
        if (user is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.ResetTokenInvalid()), 400, ct);
            return;
        }

        var result = await users.ResetPasswordAsync(user, req.Token, req.NewPassword);
        if (!result.Succeeded)
        {
            var rpFields = result.Errors.Select(e =>
            {
                var isPassword = e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase);
                var code = e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase) ? "validation.duplicate" : "validation.invalid_value";
                var field = isPassword ? "password" : "unknown";
                return new BaseApi.Domain.Common.FieldError(field, code, e.Description);
            }).ToList();
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.ValidationFailed(rpFields)), 400, ct);
            return;
        }

        await Send.ResponseAsync(Result<bool>.Success(true, "Password updated."), 200, ct);
    }
}

public sealed class ChangePasswordEndpoint(UserManager<ApplicationUser> users)
    : Endpoint<ChangePasswordRequest, Result<bool>>
{
    public override void Configure()
    {
        Post("/api/auth/change-password");
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Change the password of the signed-in user")
            .WithDescription(
                "Changes the password of the signed-in user. The current password must be supplied.\n\n" +
                "**Errors**\n" +
                "- `400` - current password is wrong or the new one fails the policy.\n" +
                "- `404` - the user no longer exists.")
            .Accepts<ChangePasswordRequest>("application/json")
            .Produces<Result<bool>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(ChangePasswordRequest req, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(HttpContext.User.GetUserId());
        if (user is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.UserNotFound()), 404, ct);
            return;
        }

        var result = await users.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
        if (!result.Succeeded)
        {
            var cpFields = result.Errors.Select(e =>
            {
                var isMismatch = e.Code.Contains("PasswordMismatch", StringComparison.OrdinalIgnoreCase);
                var field = isMismatch ? "currentPassword" : "newPassword";
                return new BaseApi.Domain.Common.FieldError(field, "validation.invalid_value", e.Description);
            }).ToList();
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.ValidationFailed(cpFields)), 400, ct);
            return;
        }

        await Send.ResponseAsync(Result<bool>.Success(true, "Password changed."), 200, ct);
    }
}

public sealed class MeEndpoint(ProfileService profiles) : EndpointWithoutRequest<Result<ProfileDto>>
{
    public override void Configure()
    {
        Get("/api/auth/me");
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Current profile and ledger counts")
            .WithDescription(
                "Returns the signed-in profile (name, initials, email, home currency, secondary display, " +
                "language, appearance, quiet hours, last sync) together with transaction, budget and " +
                "active-goal counts.")
            .Produces<Result<ProfileDto>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var profile = await profiles.GetAsync(HttpContext.User.GetUserId(), ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<ProfileDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        await Send.ResponseAsync(Result<ProfileDto>.Success(profile), 200, ct);
    }
}

public sealed class UpdateProfileEndpoint(CashmanDbContext db, ProfileService profiles)
    : Endpoint<UpdateProfileRequest, Result<ProfileDto>>
{
    public override void Configure()
    {
        Put("/api/auth/profile");
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Update name, home currency, language or appearance")
            .WithDescription(
                "Partially updates the profile: only the fields you send change. Sending `displayName` also " +
                "refreshes the stored initials.\n\n" +
                "**Validation**\n" +
                "- `homeCurrency` - IRR, USD, EUR, AED or TRY.\n" +
                "- `language` - en, fa or fr.\n" +
                "- `appearance` - system, light or dark.\n" +
                "- `displayName` - max 120 characters.")
            .Accepts<UpdateProfileRequest>("application/json")
            .Produces<Result<ProfileDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(UpdateProfileRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<ProfileDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(req.DisplayName))
        {
            profile.DisplayName = req.DisplayName.Trim();
            profile.AvatarInitials = ProfileService.Initials(profile.DisplayName, profile.Email);
        }

        if (!string.IsNullOrWhiteSpace(req.HomeCurrency)) profile.HomeCurrency = req.HomeCurrency.ToUpperInvariant();
        if (req.SecondaryDisplay is { } secondary) profile.SecondaryDisplay = secondary;
        if (!string.IsNullOrWhiteSpace(req.Language)) profile.Language = req.Language;
        if (!string.IsNullOrWhiteSpace(req.Appearance)) profile.Appearance = req.Appearance;
        if (!string.IsNullOrWhiteSpace(req.QuietHours)) profile.QuietHours = req.QuietHours;

        await db.SaveChangesAsync(ct);

        var updated = await profiles.GetAsync(userId, ct);
        await Send.ResponseAsync(Result<ProfileDto>.Success(updated!, "Profile updated."), 200, ct);
    }
}

public sealed class DeleteAccountEndpoint(
    UserManager<ApplicationUser> users,
    CashmanDbContext db) : Endpoint<DeleteAccountRequest, Result<bool>>
{
    public override void Configure()
    {
        Delete("/api/auth/account");
        Description(x => x
            .WithTags("Cashman - Auth")
            .WithSummary("Delete the account and every Cashman record")
            .WithDescription(
                "Permanently deletes the Cashman data (transactions, budgets, goals, contributions, " +
                "notifications, accounts, profile) and then the Identity user.\n\n" +
                "**Body**\n" +
                "- `confirm` - must be the literal `DELETE`.\n" +
                "- `password` - optional; verified when supplied.\n\n" +
                "**Errors**\n" +
                "- `400` - wrong confirmation or password.\n" +
                "- `404` - the user no longer exists.")
            .Accepts<DeleteAccountRequest>("application/json")
            .Produces<Result<bool>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(DeleteAccountRequest req, CancellationToken ct)
    {
        if (!string.Equals(req.Confirm, "DELETE", StringComparison.OrdinalIgnoreCase))
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.DeleteConfirmationInvalid()), 400, ct);
            return;
        }

        var user = await users.FindByIdAsync(HttpContext.User.GetUserId());
        if (user is null)
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.UserNotFound()), 404, ct);
            return;
        }

        if (!string.IsNullOrEmpty(req.Password) && !await users.CheckPasswordAsync(user, req.Password))
        {
            await Send.ResponseAsync(Result<bool>.Failure(ApiErrors.PasswordIncorrect()), 400, ct);
            return;
        }

        var userId = user.Id;
        db.GoalContributions.RemoveRange(await db.GoalContributions.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Transactions.RemoveRange(await db.Transactions.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Budgets.RemoveRange(await db.Budgets.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Goals.RemoveRange(await db.Goals.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Notifications.RemoveRange(await db.Notifications.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Accounts.RemoveRange(await db.Accounts.Where(x => x.UserId == userId).ToListAsync(ct));
        db.UserProfiles.RemoveRange(await db.UserProfiles.Where(x => x.UserId == userId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);

        var deleted = await users.DeleteAsync(user);
        if (!deleted.Succeeded)
        {
            await Send.ResponseAsync(Result<bool>.Failure(deleted.Errors.Select(e => e.Description).ToList()), 400, ct);
            return;
        }

        await Send.ResponseAsync(Result<bool>.Success(true, "Account deleted."), 200, ct);
    }
}
