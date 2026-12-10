using System.Globalization;
using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class PhysicalAssetsView
{
    private static string LabelFor(PhysicalAssetKind kind) => L.T(kind switch {
        PhysicalAssetKind.Cash => "Cash on hand", PhysicalAssetKind.Vehicle => "Vehicle",
        PhysicalAssetKind.Collectible => "Collectible", _ => kind.ToString() });

    public static void Populate(ContentPage owner, VerticalStackLayout body, FinanceProfileStore store, Action refresh)
    {
        var title = Info(Text(L.T("Physical assets"), 23, bold: true), L.T("Enter cash at face value and collectibles at their estimated resale value."));
        var add = Button(L.T("Add physical asset"), () => Edit(owner, store, refresh, null), true);
        add.AutomationId = "capital-add-physical-asset";
        body.Add(WithActions(title, add));
        foreach (var group in store.Profile.PhysicalAssets.GroupBy(a => a.Kind).OrderBy(g => LabelFor(g.Key)))
        {
            var section = Stack(Text(LabelFor(group.Key), 19, bold: true));
            AccountAppearance look = group.Key switch {
                PhysicalAssetKind.Cash => new("Forest", "Wallet"),
                PhysicalAssetKind.Vehicle => new("Ocean", "Car"),
                PhysicalAssetKind.Collectible => new("Violet", "Gift"),
                PhysicalAssetKind.Other => new("Slate", "Home"),
                _ => new("Amber", "Gem")
            };
            foreach (var asset in group.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = Button("", () => Edit(owner, store, refresh, asset));
                row.AutomationId = $"physical-asset-{asset.Id:N}";
                section.Add(AccountPresentation.BalanceRow(row, asset.Name, asset.Value, look));
            }
            body.Add(Card(section));
        }
    }

    internal static Task Edit(ContentPage owner, FinanceProfileStore store, Action refresh, PhysicalAsset? original)
    {
        var user = AccountData.UserId;
        var currency = L.Currency;
        var id = original?.Id ?? Guid.NewGuid();
        var form = new FinanceFormPage(L.T(original == null ? "Add physical asset" : "Edit physical asset"));
        var kinds = Enum.GetValues<PhysicalAssetKind>();
        var type = new Picker { ItemsSource = kinds.Select(LabelFor).ToArray(), SelectedIndex = (int)(original?.Kind ?? PhysicalAssetKind.Cash), AutomationId = "physical-asset-type" };
        PhysicalAssetKind Kind() => kinds[type.SelectedIndex];
        var name = Entry(L.T("Name"), original?.Name);
        var value = Entry("0.00", original is null ? "" : Amount(original.Value), true);
        var weight = Entry("0", original?.FineGrams?.ToString("G29", L.NumberCulture));
        weight.Keyboard = Keyboard.Numeric;
        var date = new DatePicker { Date = original?.ValuedOn.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today, MaximumDate = DateTime.Today, Format = L.Current.DateFormat };
        name.AutomationId = "physical-asset-name";
        value.AutomationId = "physical-asset-value";
        weight.AutomationId = "physical-asset-weight";
        var weightField = Field(L.T("Fine metal weight (g)"), weight, L.T("For spot pricing, enter the weight of pure metal in grams."));
        decimal? spot = original?.SpotPerGram;
        decimal? Grams() => decimal.TryParse(weight.Text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var grams) && grams > 0 ? grams : null;
        var spotLabel = Text("", 14, Muted);
        var quoteControls = Stack(weightField);
        var estimateControls = Stack();
        CancellationTokenSource? lookup = null;
        var fetch = Button(L.T("Use latest spot price"), async () => {
            if (PhysicalAsset.SpotId(Kind()) is not { } symbol) return;
            if (!Grams().HasValue) throw new ArgumentException(L.T("Enter a positive fine metal weight in grams."));
            lookup?.Cancel();
            using var request = new CancellationTokenSource();
            lookup = request;
            spotLabel.Text = L.T("Looking up the market price…");
            try
            {
                var prices = await InvestmentViews.Provider.History(symbol, request.Token);
                var price = await InvestmentViews.Provider.InLedgerCurrency(prices, currency, request.Token);
                if (request.IsCancellationRequested || currency != L.Currency || user != AccountData.UserId) return;
                if (price <= 0) throw new InvalidDataException();
                spot = price / PhysicalAsset.GramsPerTroyOunce;
                date.Date = prices.Valuation.Date.ToDateTime(TimeOnly.MinValue);
                UpdateFields();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception) when (!request.IsCancellationRequested) { spotLabel.Text = L.T("Spot price unavailable. Retry or enter an estimate."); }
            finally { if (lookup == request) lookup = null; }
        });
        var manual = Button(L.T("Enter an estimate"), () => {
            lookup?.Cancel(); spot = null; spotLabel.Text = ""; UpdateFields(); return Task.CompletedTask;
        });
        void ShowValue()
        {
            if (spot is not decimal price) return;
            try { value.Text = Grams() is decimal grams ? Amount(PhysicalAsset.MetalValue(grams, price)) : ""; }
            catch (OverflowException) { value.Text = ""; }
        }
        void UpdateFields()
        {
            var metal = PhysicalAsset.SpotId(Kind()) is not null;
            quoteControls.IsVisible = metal;
            estimateControls.IsVisible = metal && spot.HasValue;
            value.IsReadOnly = spot.HasValue;
            date.IsEnabled = !spot.HasValue;
            if (spot is decimal perGram) spotLabel.Text = L.F($"Price per gram · {currency} {perGram.ToString("0.00####", L.NumberCulture)} · {L.Date(DateOnly.FromDateTime(date.Date ?? DateTime.Today))}");
            ShowValue();
        }
        type.SelectedIndexChanged += (_, _) => {
            lookup?.Cancel(); spot = null; spotLabel.Text = ""; weight.Text = ""; value.Text = ""; UpdateFields();
        };
        weight.TextChanged += (_, _) => ShowValue();
        form.Disappearing += (_, _) => lookup?.Cancel();
        form.Form.Add(Field(L.T("Asset type"), type));
        form.Form.Add(Field(L.T("Name"), name));
        quoteControls.Add(fetch);
        quoteControls.Add(spotLabel);
        form.Form.Add(quoteControls);
        form.Form.Add(Field(L.F($"Value ({currency})"), value));
        estimateControls.Add(manual);
        form.Form.Add(estimateControls);
        form.Form.Add(Field(L.T("Valuation date"), date));
        UpdateFields();
        form.Finish(async () => {
            if (user != AccountData.UserId || currency != L.Currency) throw new InvalidOperationException(L.T("This asset changed. Reopen it before saving."));
            if (lookup != null) throw new InvalidOperationException(L.T("Looking up the market price…"));
            var grams = Grams();
            if (quoteControls.IsVisible && !string.IsNullOrWhiteSpace(weight.Text) && grams is null)
                throw new ArgumentException(L.T("Enter a positive fine metal weight in grams."));
            var asset = new PhysicalAsset(id, name.Text?.Trim() ?? "", Kind(), ReadMoney(value, "value"),
                DateOnly.FromDateTime(date.Date ?? DateTime.Today), quoteControls.IsVisible ? grams : null, spot);
            store.SavePhysicalAsset(asset, original);
            await owner.Navigation.PopModalAsync(); refresh();
        });
        if (original != null) form.Form.Add(Button(L.T("Delete physical asset"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Delete physical asset"), original.Name, L.T("Delete"), L.T("Cancel")) || user != AccountData.UserId) return;
            store.DeletePhysicalAsset(original);
            await owner.Navigation.PopModalAsync(); refresh();
        }));
        return owner.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
