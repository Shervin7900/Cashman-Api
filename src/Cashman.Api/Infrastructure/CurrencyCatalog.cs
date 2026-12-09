using Cashman.Api.Contracts;

namespace Cashman.Api.Infrastructure;

/// <summary>
/// Currency metadata mirrored from the Cashman design tokens. IRR is the only stored currency;
/// every other rate is "IRR per 1 unit" used for display and entry conversion.
/// </summary>
public static class CurrencyCatalog
{
    public const string BaseCurrency = "IRR";

    public static DateTime UpdatedAt { get; } = DateTime.UtcNow;

    public static IReadOnlyList<CurrencyDto> All { get; } = new[]
    {
        Create("IRR", 0, "IRR ", 1m,
            ("en", "Iranian Rial"), ("fa", "ریال ایران"), ("fr", "Rial iranien")),
        Create("USD", 2, "$", 1_042_000m,
            ("en", "US Dollar"), ("fa", "دلار آمریکا"), ("fr", "Dollar américain")),
        Create("EUR", 2, "€", 1_128_000m,
            ("en", "Euro"), ("fa", "یورو"), ("fr", "Euro")),
        Create("AED", 2, "AED ", 283_700m,
            ("en", "UAE Dirham"), ("fa", "درهم امارات"), ("fr", "Dirham des Émirats")),
        Create("TRY", 2, "₺", 30_200m,
            ("en", "Turkish Lira"), ("fa", "لیر ترکیه"), ("fr", "Livre turque"))
    };

    public static IReadOnlyList<LocaleDto> Locales { get; } = new[]
    {
        new LocaleDto("en", "English", "English", "ltr"),
        new LocaleDto("fa", "Persian", "فارسی", "rtl"),
        new LocaleDto("fr", "French", "Français", "ltr")
    };

    public static CurrencyDto? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));

    public static bool IsSupported(string? code) => Find(code) is not null;

    public static bool IsSupportedLanguage(string? language) =>
        language is not null && Locales.Any(l => string.Equals(l.Code, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>Converts an amount in <paramref name="currency"/> to IRR.</summary>
    public static decimal ToIrr(decimal amount, string currency)
    {
        var info = Find(currency) ?? throw new ArgumentException($"Unsupported currency '{currency}'.", nameof(currency));
        return Math.Round(amount * info.RateToIrr, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Converts an IRR amount to <paramref name="currency"/> for display.</summary>
    public static decimal FromIrr(decimal irr, string currency)
    {
        var info = Find(currency) ?? throw new ArgumentException($"Unsupported currency '{currency}'.", nameof(currency));
        return Math.Round(irr / info.RateToIrr, info.Decimals, MidpointRounding.AwayFromZero);
    }

    private static CurrencyDto Create(string code, int decimals, string symbol, decimal rate,
        params (string Lang, string Name)[] names) =>
        new(code, decimals, symbol, rate, names.ToDictionary(n => n.Lang, n => n.Name));
}
