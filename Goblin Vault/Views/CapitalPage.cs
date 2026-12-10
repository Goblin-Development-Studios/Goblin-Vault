using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class AssetsPage : FinancePage
{
    protected override string SectionRoute => "assets";
    public AssetsPage() => RefreshOnLedgerChanges(this, Render);
    private void Render()
    {
        Prepare(this, L.T("Capital"));
        var body = Body();
        PhysicalAssetsView.Populate(this, body, PersonalFinances.Instance, Render);
        PageBody = Scroll(body);
    }
}

public sealed class TransfersPage : FinancePage
{
    protected override string SectionRoute => "transfers";
    public TransfersPage() => RefreshOnLedgerChanges(this, Render);
    private void Render()
    {
        Prepare(this, L.T("Capital"));
        var body = Body();
        new FundAccountsView(this, Render).PopulateTransfers(body, DateOnly.FromDateTime(DateTime.Today));
        PageBody = Scroll(body);
    }
}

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
