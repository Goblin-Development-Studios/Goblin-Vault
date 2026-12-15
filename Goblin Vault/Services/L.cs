using System.Globalization;
using System.Text.Json;
using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public static class L
{
    public static readonly string[] Languages = ["en", "de", "it"];
    public static readonly string[] NumberCultures = ["de-CH", "de-DE", "en-US", "en-GB", "it-IT", "es-AR", "fr-FR"];
    public static readonly string[] DateFormats = ["dd.MM.yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd"];
    public static readonly string[] Currencies = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(c => new RegionInfo(c.Name).ISOCurrencySymbol).Distinct().Order().ToArray();
    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = Languages.Where(l => l != "en")
        .ToDictionary(l => l, ReadCatalog);

    private static Dictionary<string, string> ReadCatalog(string language)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"Goblin_Vault.Localization.{language}.json")
            ?? throw new InvalidDataException($"Missing translation catalog for {language}.");
        using var catalog = JsonDocument.Parse(stream);
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in catalog.RootElement.EnumerateObject())
            strings[entry.Name] = entry.Value.GetString() ?? throw new InvalidDataException($"Missing translation for {entry.Name}.");
        return strings;
    }
    public static RegionalPreferences Current { get; private set; } = new();
    public static CultureInfo LanguageCulture => CultureInfo.GetCultureInfo(Current.Language);
    public static CultureInfo NumberCulture => CultureInfo.GetCultureInfo(Current.NumberCulture);
    public static string Currency => Current.Currency;
    public static event EventHandler? Changed;
    public static IReadOnlyDictionary<string, string> Catalog(string language) => Catalogs[language];

    public static void Validate(RegionalPreferences? preferences)
    {
        if (preferences is null || !Languages.Contains(preferences.Language) || !Currencies.Contains(preferences.Currency)
            || !NumberCultures.Contains(preferences.NumberCulture) || !DateFormats.Contains(preferences.DateFormat))
            throw new ArgumentException(T("Choose a supported language, currency, number format and date format."));
    }
    public static void Apply(RegionalPreferences preferences)
    {
        Validate(preferences);
        if (Current == preferences) return;
        Current = preferences;
        Changed?.Invoke(null, EventArgs.Empty);
    }
    // English text is the stable resource key; user-entered names are never translated.
    public static string T(string key) => Current.Language != "en" && Catalogs[Current.Language].TryGetValue(key, out var value) ? value : key;
    public static string F(FormattableString text) => string.Format(LanguageCulture, T(text.Format), text.GetArguments());
    public static string Number(decimal amount, RegionalPreferences? preferences = null) => amount.ToString("N2", CultureInfo.GetCultureInfo((preferences ?? Current).NumberCulture));
    public static string Money(decimal amount, RegionalPreferences? preferences = null) => $"{(preferences ?? Current).Currency} {Number(amount, preferences)}";
    public static string Input(decimal amount) => amount.ToString("0.00", NumberCulture);
    public static string Date(DateOnly date, RegionalPreferences? preferences = null) => date.ToString((preferences ?? Current).DateFormat, CultureInfo.InvariantCulture);
    public static string Month(DateOnly date, string format = "MMMM yyyy") => date.ToString(format, LanguageCulture);

    public static bool TryMoney(string? text, out decimal amount)
    {
        var format = NumberCulture.NumberFormat;
        var value = (text ?? "").Trim().Replace(Currency, "", StringComparison.OrdinalIgnoreCase)
            .Replace("’", "").Replace("'", "").Replace(" ", "").Replace("\u00a0", "").Replace("\u202f", "");
        var decimalSeparator = format.NumberDecimalSeparator;
        var groupSeparator = format.NumberGroupSeparator;
        amount = 0;
        if (groupSeparator is "." or "," && value.Contains(groupSeparator))
        {
            var integerPart = value.Split(decimalSeparator)[0].TrimStart('+', '-');
            var groups = integerPart.Split(groupSeparator);
            if (groups.Length > 1 && groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3 && g.All(char.IsAsciiDigit)))
                value = value.Replace(groupSeparator, "");
            else if (value.Contains(decimalSeparator)) return false;
        }
        if (value.Contains(',') && value.Contains('.')) return false;
        return decimal.TryParse(value.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out amount) && decimal.Round(amount, 2) == amount;
    }
}
