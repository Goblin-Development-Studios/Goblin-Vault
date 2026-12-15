using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class PayingAccountField : VerticalStackLayout
{
    private readonly Picker _picker = new() { AutomationId = "expense-paying-account" };
    private readonly List<Guid?> _ids = [null];
    private readonly Guid? _original;

    public PayingAccountField(Guid? original, Entry? merchant = null, string label = "Paid from")
    {
        _original = original;
        var profile = PersonalFinances.Instance.Profile;
        var names = new List<string> { profile.MainAccount?.Name ?? L.T("Main bank account") };
        foreach (var account in profile.FundAccounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            _ids.Add(account.Id);
            names.Add(account.Name);
        }
        if (!_ids.Contains(original)) { _ids.Add(original); names.Add(L.T("Previous account")); }
        _picker.ItemsSource = names;
        _picker.SelectedIndex = _ids.IndexOf(original);
        Add(Field(L.T(label), _picker));
        AccountPresentation.ColorPicker(_picker,_ids,profile);
        if (merchant is null || _ids.Count == 1) return;
        var memory = new PayingAccountSuggestions(profile, FinanceWorkspaceService.Instance.Transactions);
        var use = FinanceUi.Button("");
        use.AutomationId = "use-suggested-account";
        use.HorizontalOptions = LayoutOptions.Start;
        void Suggest()
        {
            var suggestion = memory.For(merchant.Text);
            var index = _ids.IndexOf(suggestion);
            use.IsVisible = suggestion.HasValue && index > 0 && index != _picker.SelectedIndex;
            if (use.IsVisible) use.Text = L.F($"Use {names[index]} again");
        }
        use.Clicked += (_, _) => {
            if (memory.For(merchant.Text) is Guid id) _picker.SelectedIndex = _ids.IndexOf(id);
        };
        _picker.SelectedIndexChanged += (_, _) => Suggest();
        merchant.TextChanged += (_, _) => Suggest();
        Add(use);
        Suggest();
    }

    public Guid? Read()
    {
        var account = _ids[_picker.SelectedIndex];
        if (account is Guid id && id != _original && !PersonalFinances.Instance.Profile.FundAccounts.Any(a => a.Id == id))
            throw new InvalidOperationException(L.T("Choose an account."));
        return account;
    }
}
