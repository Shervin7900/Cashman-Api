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

namespace Cashman.Api.Features.Settings;

// ---------- Requests ----------

public sealed class UpdateSettingsRequest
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

    /// <summary>Optional quiet-hours window, max 20 characters, e.g. 22:00-07:00.</summary>
    public string? QuietHours { get; set; }
}

public sealed class ConvertCurrencyRequest
{
    /// <summary>Source currency code (IRR, USD, EUR, AED, TRY).</summary>
    public string From { get; set; } = CurrencyCatalog.BaseCurrency;

    /// <summary>Target currency code (IRR, USD, EUR, AED, TRY).</summary>
    public string To { get; set; } = "USD";

    /// <summary>Amount expressed in <see cref="From"/>.</summary>
    public decimal Amount { get; set; }
}

public sealed class UpdateSettingsValidator : Validator<UpdateSettingsRequest>
{
    public UpdateSettingsValidator()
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
        RuleFor(x => x.QuietHours).MaximumLength(20).When(x => x.QuietHours is not null);
    }
}

public sealed class ConvertCurrencyValidator : Validator<ConvertCurrencyRequest>
{
    public ConvertCurrencyValidator()
    {
        RuleFor(x => x.From).Must(CurrencyCatalog.IsSupported).WithMessage("Unsupported source currency.");
        RuleFor(x => x.To).Must(CurrencyCatalog.IsSupported).WithMessage("Unsupported target currency.");
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0);
    }
}

// ---------- Endpoints ----------

public sealed class GetSettingsEndpoint(CashmanDbContext db) : EndpointWithoutRequest<Result<SettingsDto>>
{
    public override void Configure()
    {
        Get("/api/settings");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Profile preferences, currencies and locales")
            .WithDescription(
                "Everything the settings screen needs in one call: profile preferences (name, email, " +
                "initials, home currency, secondary display, language, appearance, quiet hours), the app " +
                "version, the privacy path, the rates timestamp plus the supported currencies and locales.")
            .Produces<Result<SettingsDto>>(200)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<SettingsDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
            return;
        }

        await Send.ResponseAsync(Result<SettingsDto>.Success(SettingsProjection.From(profile)), 200, ct);
    }
}

public sealed class UpdateSettingsEndpoint(CashmanDbContext db) : Endpoint<UpdateSettingsRequest, Result<SettingsDto>>
{
    public override void Configure()
    {
        Put("/api/settings");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Update name, currency, language, appearance or quiet hours")
            .WithDescription(
                "Partially updates settings: only the fields you send change. Sending `displayName` also " +
                "refreshes the initials.\n\n" +
                "**Validation** - `homeCurrency` must be IRR, USD, EUR, AED or TRY; `language` must be " +
                "en, fa or fr; `appearance` must be system, light or dark.")
            .Accepts<UpdateSettingsRequest>("application/json")
            .Produces<Result<SettingsDto>>(200)
            .Produces<Result>(400)
            .Produces<Result>(404));
    }

    public override async Task HandleAsync(UpdateSettingsRequest req, CancellationToken ct)
    {
        var userId = HttpContext.User.GetUserId();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            await Send.ResponseAsync(Result<SettingsDto>.Failure(ApiErrors.ProfileNotFound()), 404, ct);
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
        await Send.ResponseAsync(Result<SettingsDto>.Success(SettingsProjection.From(profile), "Settings updated."), 200, ct);
    }
}

public sealed class CurrenciesEndpoint : EndpointWithoutRequest<Result<IReadOnlyList<CurrencyDto>>>
{
    public override void Configure()
    {
        Get("/api/settings/currencies");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Supported display currencies and their IRR rates")
            .WithDescription(
                "Supported display currencies (IRR, USD, EUR, AED, TRY) with code, symbol, decimals, " +
                "IRR-per-unit rate and localized names.")
            .Produces<Result<IReadOnlyList<CurrencyDto>>>(200));
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.ResponseAsync(Result<IReadOnlyList<CurrencyDto>>.Success(CurrencyCatalog.All), 200, ct);
}

public sealed class RatesEndpoint : EndpointWithoutRequest<Result<IReadOnlyList<CurrencyDto>>>
{
    public override void Configure()
    {
        Get("/api/rates");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Latest IRR reference rates")
            .WithDescription(
                "Alias of the currency catalog focused on the IRR reference rates and the timestamp they " +
                "were last updated. IRR is the base unit, so its rate is 1.")
            .Produces<Result<IReadOnlyList<CurrencyDto>>>(200));
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.ResponseAsync(Result<IReadOnlyList<CurrencyDto>>.Success(CurrencyCatalog.All), 200, ct);
}

public sealed class LocalesEndpoint : EndpointWithoutRequest<Result<IReadOnlyList<LocaleDto>>>
{
    public override void Configure()
    {
        Get("/api/settings/locales");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Languages and text direction")
            .WithDescription(
                "Available languages and text direction. `fa` is right-to-left; `en` and `fr` are " +
                "left-to-right.")
            .Produces<Result<IReadOnlyList<LocaleDto>>>(200));
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.ResponseAsync(Result<IReadOnlyList<LocaleDto>>.Success(CurrencyCatalog.Locales), 200, ct);
}

public sealed class ConvertCurrencyEndpoint : Endpoint<ConvertCurrencyRequest, Result<ConversionDto>>
{
    public override void Configure()
    {
        Post("/api/settings/convert");
        Description(x => x
            .WithTags("Cashman - Settings")
            .WithSummary("Convert between supported currencies")
            .WithDescription(
                "Converts an amount between two supported currencies through the IRR reference rates.\n\n" +
                "**Body**\n" +
                "- `from` - source currency code.\n" +
                "- `to` - target currency code.\n" +
                "- `amount` - amount in the source currency (>= 0).\n\n" +
                "**Response data** - the converted result rounded to the target decimals, the effective " +
                "rate and the rates timestamp.")
            .Accepts<ConvertCurrencyRequest>("application/json")
            .Produces<Result<ConversionDto>>(200)
            .Produces<Result>(400));
    }

    public override Task HandleAsync(ConvertCurrencyRequest req, CancellationToken ct)
    {
        var from = CurrencyCatalog.Find(req.From)!;
        var to = CurrencyCatalog.Find(req.To)!;

        var irr = req.Amount * from.RateToIrr;
        var result = Math.Round(irr / to.RateToIrr, to.Decimals, MidpointRounding.AwayFromZero);
        var rate = Math.Round(from.RateToIrr / to.RateToIrr, 6, MidpointRounding.AwayFromZero);

        var dto = new ConversionDto(from.Code, to.Code, req.Amount, result, rate, CurrencyCatalog.UpdatedAt);
        return Send.ResponseAsync(Result<ConversionDto>.Success(dto), 200, ct);
    }
}

internal static class SettingsProjection
{
    public static SettingsDto From(CashmanUserProfile profile) =>
        new(
            profile.DisplayName,
            profile.Email,
            profile.AvatarInitials,
            profile.HomeCurrency,
            profile.SecondaryDisplay,
            profile.Language,
            profile.Appearance,
            profile.QuietHours,
            "1.0.0",
            "/privacy",
            CurrencyCatalog.UpdatedAt,
            CurrencyCatalog.All,
            CurrencyCatalog.Locales);
}
