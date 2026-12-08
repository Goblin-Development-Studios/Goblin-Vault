using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class CapitalPage : FinancePage
{
    private readonly InvestmentViews _marketPrices = new();
    protected override string SectionRoute => "capital";
    public CapitalPage() { Prepare(this, L.T("Capital")); RefreshOnLedgerChanges(this, Render); }
    private void Render()
    {
        Prepare(this, L.T("Capital"));
        var body = Body();
        new FundAccountsView(this, Render).Populate(body, DateOnly.FromDateTime(DateTime.Today), _marketPrices);
        PageBody = Scroll(body);
    }
}
