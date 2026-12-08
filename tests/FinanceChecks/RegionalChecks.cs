using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Goblin_Vault.Models;
using Goblin_Vault.Services;

internal static class RegionalChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var previous = L.Current;
        var originalCulture = CultureInfo.CurrentCulture;
        var path = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "goblin-region-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try
        {
            var mixed = new RegionalPreferences { Language = "en", Currency = "ARS", NumberCulture = "de-DE", DateFormat = "dd.MM.yyyy" };
            L.Apply(mixed);
            check(L.T("Expenses") == "Expenses" && L.Money(1234.56m) == "ARS 1.234,56"
                && L.Date(new(2026, 10, 13)) == "13.10.2026" && L.Month(new(2026, 10, 13)) == "October 2026",
                "English, Argentine pesos, European date and German number format coexist");
            check(L.TryMoney("ARS 1.234,56", out var amount) && amount == 1234.56m, "localized money input accepts selected separators and currency");
            check(!L.TryMoney("1,234", out _) && !L.TryMoney("1.23.4,56", out _), "regional parser rejects sub-cent and malformed grouped inputs");
            L.Apply(mixed with { Language = "it", NumberCulture = "en-US", DateFormat = "MM/dd/yyyy" });
            check(L.T("Expenses") == "Spese" && L.Money(1234.56m) == "ARS 1,234.56" && L.Date(new(2026, 10, 13)) == "10/13/2026",
                "Italian language does not force currency, number separators or dates");
            check(L.TryMoney("1,234.56", out amount) && amount == 1234.56m && L.TryMoney("12,50", out amount) && amount == 12.5m,
                "US grouping and alternate two-digit decimal entry are parsed safely");
            L.Apply(mixed with { Language = "de", NumberCulture = "de-CH", DateFormat = "yyyy-MM-dd" });
            check(L.T("Income") == "Einkommen" && L.Date(new(2026, 10, 13)) == "2026-10-13" && L.TryMoney("ARS 1’234.56", out amount) && amount == 1234.56m,
                "German language, Swiss separators and ISO dates coexist");
            foreach (var culture in L.NumberCultures)
            {
                L.Apply(mixed with { NumberCulture = culture });
                check(L.TryMoney(L.Input(1234.56m), out amount) && amount == 1234.56m
                    && L.TryMoney(L.Money(1234.56m), out amount) && amount == 1234.56m, "editable and displayed amounts round-trip in " + culture);
            }
            var de = L.Catalog("de"); var it = L.Catalog("it");
            check(de.Count >= 350 && de.Keys.Order().SequenceEqual(it.Keys.Order()), "German and Italian catalogs cover the same complete message set");
            string Slots(string text) => string.Join(',', Regex.Matches(text, @"\{(\d+)(?::[^}]+)?\}").Select(m => m.Value).Order());
            check(de.All(p => Slots(p.Key) == Slots(p.Value)) && it.All(p => Slots(p.Key) == Slots(p.Value)), "every translation preserves all interpolation placeholders and formats");
            foreach (var text in de.Values.Concat(it.Values)) _ = System.Text.CompositeFormat.Parse(text);
            check(true, "every localized template is a valid .NET composite format");
            L.Apply(mixed with { Language = "it" });
            check(L.F($"Due {"13.10.2026"} · {"ARS 20,00"} saved of {"ARS 100,00"}") == "Scadenza 13.10.2026 · ARS 20,00 risparmiati su ARS 100,00", "dynamic localized sentences retain supplied date and money formats");
            var legacy = JsonSerializer.Deserialize<FinanceProfile>("{\"DisplayName\":\"Legacy\"}")!;
            check(legacy.Region == new RegionalPreferences(), "existing profiles without preferences retain default CHF and migrate safely");
            var store = new FinanceProfileStore(Path.Combine(path, "profile.json"), new() { Categories = [new() { Name = "Income" }] });
            store.SaveRegion(mixed);
            store.SaveItem(null, RecurringItemKind.Income, new(2026, 1, 1), "Income", 1000);
            store.SaveItem(store.Profile.Items.Single().Id, RecurringItemKind.Income, new(2026, 10, 1), "Income", 1200);
            var before = JsonSerializer.Serialize(store.Profile.Items);
            var blocked = false;
            try { store.SaveRegion(mixed with { Currency = mixed.Currency == "CHF" ? "EUR" : "CHF" }); }
            catch (InvalidOperationException) { blocked = true; }
            check(blocked, "a populated ledger cannot relabel historical money");
            check(before == JsonSerializer.Serialize(store.Profile.Items) && store.ForMonth(new(2026, 9, 1)).Income == 1000, "currency preference never converts amounts or rewrites history");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");
            var reloaded = new FinanceProfileStore(Path.Combine(path, "profile.json"), new());
            check(reloaded.Profile.Region == mixed && reloaded.ForMonth(new(2026, 10, 1)).Income == 1200, "all regional choices survive restart regardless of device culture");
            var snapshot = File.ReadAllText(Path.Combine(path, "profile.json"));
            try { store.SaveRegion(mixed with { Language = "invalid" }); } catch (ArgumentException) { }
            check(snapshot == File.ReadAllText(Path.Combine(path, "profile.json")), "invalid regional settings cannot alter the saved profile");
            L.Apply(mixed with { Language = "de" });
            var report = YearReport.Build(store, new(), [], 2026);
            check(report.Single(r => r.Label == "Income").DisplayLabel == "Income"
                && report.Single(r => r.Label == "Total income").DisplayLabel == "Gesamteinkommen", "year report translates built-in labels while preserving user-entered names");
            var remote = new FakeProfileRemote();
            var sync = new ProfileSyncEngine(store, Path.Combine(path, "sync.json"));
            check(await sync.SyncAsync("regional-account", remote) && remote.Profile!.Region == mixed, "regional preferences are included in Firebase profile sync payload");
            remote.Profile = remote.Profile! with { Region = mixed with { Language = "it", Currency = "EUR", DateFormat = "yyyy-MM-dd" } }; remote.Version++;
            check(await sync.SyncAsync("regional-account", remote) && store.Profile.Region == remote.Profile.Region
                && store.ForMonth(new(2026, 9, 1)).Income == 1000, "another device's preferences download without changing historical amounts");
        }
        finally { L.Apply(previous); CultureInfo.CurrentCulture = originalCulture; Directory.Delete(path, true); }
    }
}
