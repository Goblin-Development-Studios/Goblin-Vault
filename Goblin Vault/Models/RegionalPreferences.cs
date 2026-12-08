namespace Goblin_Vault.Models;

// Independent preferences: a language never selects a currency or a date format.
public sealed record RegionalPreferences
{
    public string Language { get; init; } = "en";
    public string Currency { get; init; } = "CHF";
    public string NumberCulture { get; init; } = "de-CH";
    public string DateFormat { get; init; } = "dd.MM.yyyy";
}
