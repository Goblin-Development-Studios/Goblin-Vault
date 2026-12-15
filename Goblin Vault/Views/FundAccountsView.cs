using Goblin_Vault.Models;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class FundAccountsView(ContentPage page, Action refresh)
{
    private readonly FinanceProfileStore _store = PersonalFinances.Instance;
    private FinanceProfile Profile => _store.Profile;

    public void Populate(VerticalStackLayout body, DateOnly today, InvestmentViews marketPrices)
    {
        var transactions = FinanceWorkspaceService.Instance.Transactions;
        var mainBalance = MainAccountStatement.Build(Profile, transactions, PaymentPlanService.Instance.Book,
            SavingsGoalService.Instance.Movements, today)?.Balance ?? 0;
        var accounts = new List<(Guid? Id, string Name, AccountAppearance Look, CapitalCategory Category, decimal Balance)>();
        if (Profile.MainAccount is { } main)
            accounts.Add((null, main.Name, AccountPresentation.Look(Profile,null),
                CapitalCategory.Resolve(Profile, main.CategoryId, CapitalCategory.Everyday), mainBalance));
        foreach (var a in Profile.FundAccounts)
            accounts.Add((a.Id, a.Name, AccountPresentation.Look(Profile,a.Id),
                CapitalCategory.Resolve(Profile, a.CategoryId, a.Investment ? CapitalCategory.Investments : a.Spending ? CapitalCategory.Everyday : CapitalCategory.Savings),
                FundBalances.Value(Profile, a, today, transactions, PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements)));
        var community = Community.Current;
        for (int i = 0; i < accounts.Count; i++)
        {
            var a = accounts[i];
            if (community.Owned(a.Id) is { } shared) accounts[i] = a with { Balance=a.Balance + shared.Adjustment };
        }
        var joined = community.Joined.ToArray();
        var joinedLooks = AccountPresentation.JoinedLooks(Profile,joined);
        var entries = accounts.Select(a => new PieEntry(a.Name, a.Balance, () => OpenAccount(a.Id), AccountPresentation.CategoryName(a.Category),
                AccountPresentation.Tint(a.Look), AccountPresentation.Shared(a.Id)))
            .Concat(joined.Where(r => r.Statement.Currency == L.Currency).Select(r => new PieEntry(r.Statement.Name,r.Statement.Balance,
                () => SharingView.Open(page,null,r.Link.Id),L.T("Shared accounts"),AccountPresentation.Tint(joinedLooks[r.Link.Id]),true)))
            .Concat(Profile.PhysicalAssets.Select(a => new PieEntry(a.Name, a.Value, () => PhysicalAssetsView.Edit(page, _store, refresh, a), L.T("Physical assets"))))
            .OrderByDescending(e => e.Amount).ThenBy(e => e.Name).ToArray();
        var totalValue = Text(L.Money(entries.Sum(e => e.Amount)), 36, Colors.White, true);
        totalValue.AutomationId = "capital-total-value";
        var summary = Stack(totalValue);
        var overdrafts = -entries.Where(e => e.Amount < 0).Sum(e => e.Amount);
        if (overdrafts > 0)
            summary.Add(Text(L.F($"{L.Money(entries.Where(e => e.Amount > 0).Sum(e => e.Amount))} in positive balances and assets − {L.Money(overdrafts)} in overdrafts"), 14, Colors.White));
        var caption = Info(Text(L.T("Total capital"), 16, Brass, true), L.T("Includes your account balances, investment holdings and the latest saved value of your physical assets."), "capital-total-info");
        body.Add(BalanceCard(marketPrices.TotalCapitalHeader(caption, refresh), summary));
        var chart = SpendingPie.ChartAmounts(entries, L.T("Capital breakdown"), L.T("No positive balances to chart yet."), showTotal: false,
            note: entries.Any(e => e.Amount < 0) ? L.T("The pie shows positive balances. Overdrafts reduce total capital.") : null);
        chart.AutomationId = "capital-breakdown";
        body.Add(chart);
        var manage = Text(L.T("Accounts"), 23, bold: true);
        SemanticProperties.SetHeadingLevel(manage, SemanticHeadingLevel.Level2);
        var addAccount = Button(L.T("Add account"), () => EditAccount(null), true);
        addAccount.AutomationId = "capital-add-account";
        body.Add(WithActions(manage, ActionGrid(addAccount, Button(L.T("Account categories"), ManageCategories)), 620, 416));
        foreach (var group in accounts.GroupBy(a => a.Category).OrderBy(g => AccountPresentation.CategoryName(g.Key)))
        {
            var section = Stack(Text(AccountPresentation.CategoryName(group.Key), 19, bold: true));
            foreach (var account in group.OrderBy(a => a.Name))
            {
                var button = Button("", () => OpenAccount(account.Id));
                button.AutomationId = account.Id is Guid id ? $"capital-account-{id:N}" : "capital-main-account";
                if (FundBalances.IsSpending(Profile, account.Id)) button.StyleId = "guide-everyday-account";
                else if (Profile.FundAccounts.Any(f => f.Id == account.Id && f.Investment)) button.StyleId = "guide-investment-account";
                section.Add(AccountPresentation.BalanceRow(button, account.Name, account.Balance, account.Look,AccountPresentation.Shared(account.Id)));
            }
            body.Add(Card(section));
        }
        if (joined.Length > 0)
        {
            var shared = Stack(Info(Text(L.T("Shared accounts"),19,bold:true),
                L.T("Total capital includes the full balance of each shared account in your display currency. Other currencies are listed separately.")));
            foreach (var room in joined)
            {
                var row = Button("",() => SharingView.Open(page,null,room.Link.Id));
                row.AutomationId = "joined-" + room.Link.Id;
                shared.Add(AccountPresentation.BalanceRow(row,room.Statement.Name,room.Statement.Balance,joinedLooks[room.Link.Id],
                    shared:true,currency:room.Statement.Currency));
            }
            body.Add(Card(shared));
        }
    }

    internal void PopulateTransfers(VerticalStackLayout body, DateOnly today)
    {
        if (Profile.FundAccounts.Count == 0)
            body.Add(Text(L.T("Add a second account to transfer money between accounts."), 15, Muted));
        else body.Add(WithActions(Text(L.T("Transfers"), 23, bold: true), Button(L.T("New transfer"), () => EditTransfer(null), true)));
        if (Profile.FundTransfers.Count == 0) return;
        var ordered = Profile.FundTransfers.OrderByDescending(t => t.First).ToList();
        var active = ordered.Where(t => !t.InArchive(today)).ToList();
        foreach (var t in active) body.Add(TransferRow(t));
        var archived = ordered.Where(t => t.InArchive(today)).ToList();
        AddArchive(body, archived.Count, list => {
            foreach (var t in archived) list.Add(TransferRow(t));
        });

        View TransferRow(FundTransfer t)
        {
            var period = t.Pattern is not null ? ScheduleEditor.Describe(t.Pattern) : t.Monthly ? L.T("Monthly") : L.T("Once");
            var heading = AccountPresentation.Names(Profile,[t.From,t.To]," → ",17,true);
            var row = Stack(heading, Text($"{L.Money(t.Amount)} · {period}", 18),
                Text(L.Date(t.First) + (t.Until is DateOnly end ? " – " + L.Date(end) : ""), 14, Muted));
            if (t.ArchivedOn is DateOnly stop) row.Add(Text(L.F($"Archived on {L.Date(stop)}"), 14, Muted));
            var owner = AccountData.UserId;
            var delete = Button(L.T("Delete transfer"), async () => {
                if (!await page.DisplayAlertAsync(L.T("Delete transfer"), L.T("Remove this transfer and all its occurrences from the balances?"), L.T("Delete"), L.T("Cancel"))) return;
                if (owner != AccountData.UserId || !_store.Profile.FundTransfers.Contains(t))
                    throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
                _store.DeleteTransfer(t.Id);
                refresh();
            });
            delete.TextColor = Color.FromArgb("#973B35");
            delete.ImageSource = AppIcons.Source(AppIcons.Delete, delete.TextColor);
            row.Spacing = 4;
            return Card(t.ArchivedOn != null ? WithActions(row, delete)
                : WithActions(row, ActionGrid(Button(L.T("Edit transfer"), () => EditTransfer(t)), delete), 685, 376));
        }
    }

    private async Task OpenAccount(Guid? id)
    {
        var detail = new VaultPage();
        var portfolio = new InvestmentViews();
        void Render()
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var body = Body();
            var fund = Profile.FundAccounts.SingleOrDefault(a => a.Id == id);
            var main = id is null ? Profile.MainAccount : null;
            if (main is null && fund is null)
            {
                Prepare(detail, L.T("Capital")); body.Add(Text(L.T("This account has been removed.")));
                detail.SetSurface(Scroll(body)); return;
            }
            var name = main?.Name ?? fund!.Name;
            var look = AccountPresentation.Look(Profile,id);
            detail.Title = name;
            if (fund?.Investment == true)
            {
                portfolio.ForAccount(detail, body, fund, Render);
                body.Add(SharingView.Control(detail,id));
                body.Add(Button(L.T("Edit account"), () => EditAccount(fund, detail)));
                detail.SetSurface(Scroll(body)); return;
            }
            var caption = Text(L.T("Current balance"), 17, bold: true);
            var header = new Grid { ColumnDefinitions = { new(36), new(GridLength.Star) }, ColumnSpacing = 8 };
            header.Add(new Image { Source = AccountPresentation.Icon(look), WidthRequest = 30, HeightRequest = 30 });
            caption.VerticalOptions = LayoutOptions.Center;
            header.Add(AccountPresentation.WithGroup(caption,AccountPresentation.Tint(look),AccountPresentation.Shared(id)), 1);
            var content = Stack(header);
            var statement = main is null ? null : MainAccountStatement.Build(Profile, FinanceWorkspaceService.Instance.Transactions,
                PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements, today);
            decimal? balance = main is not null
                ? statement?.Balance
                : FundBalances.Value(Profile, fund!, today, FinanceWorkspaceService.Instance.Transactions, PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements);
            if (balance is decimal amount)
            {
                var adjustment = Community.Current.Owned(id)?.Adjustment ?? 0;
                var value = Text(L.Money(amount + adjustment), 32, AccountPresentation.Tint(look), true);
                value.AutomationId = "capital-current-balance";
                var openActivity = new TapGestureRecognizer();
                openActivity.Tapped += async (_, _) => await AccountStatementView.Open(detail, id);
                value.GestureRecognizers.Add(openActivity);
                content.Add(value);
                content.Add(Text(L.F($"As of {L.Date(today)}"), 14, Muted));
                if (statement != null)
                {
                    var details = Stack();
                    details.Add(Text(L.Month(today), 15, bold: true));
                    void LineItem(string label, decimal signed)
                    {
                        var line = Text($"{L.T(label)}    {L.Money(signed)}", 15);
                        details.Add(label == "Deposits received" ? IncomeVisibility.Protect(line, $"{L.T(label)}    {IncomeVisibility.Mask}") : line);
                    }
                    LineItem("Balance brought forward", statement.CarriedIn);
                    LineItem("Deposits received", statement.Income);
                    LineItem("Paid expenses", -statement.Spending);
                    LineItem("Net transfer effect", -statement.NetTransfersOut);
                    if (adjustment != 0) LineItem("Shared entries",adjustment);
                    details.IsVisible = false;
                    var toggle = Button(L.T("Show calculation"));
                    toggle.Clicked += (_, _) => {
                        details.IsVisible = !details.IsVisible;
                        toggle.Text = L.T(details.IsVisible ? "Hide calculation" : "Show calculation");
                    };
                    content.Add(toggle); content.Add(details);
                }
            }
            else content.Add(Text(L.F($"Tracking starts on {L.Date(main!.OpeningDate)}"), 14, Muted));
            body.Add(Card(content));
            body.Add(Button(L.T("Account activity"), () => AccountStatementView.Open(detail, id)));
            body.Add(SharingView.Control(detail,id));
            if (main is not null || fund?.Spending == true) BudgetViews.ForAccount(detail, body, id, Render);
            body.Add(Button(L.T(main is null ? "Edit account" : "Edit main account"),
                () => main is not null ? EditMainAccount(detail) : EditAccount(fund, detail)));
            detail.SetSurface(Scroll(body));
        }
        FinancePage.RefreshOnLedgerChanges(detail, Render);
        await page.Navigation.PushModalAsync(new NavigationPage(detail));
    }

    private async Task ManageCategories()
    {
        var form = new FinanceFormPage(L.T("Account categories"));
        void Render()
        {
            form.Form.Clear();
            form.Form.Add(Button(L.T("New account category"), async () => {
                if (await AccountPresentation.NameCategory(form) is not null) Render();
            }, true));
            if (Profile.MainAccount is { } main)
                AddAssignment(main.Name, main.CategoryId, CapitalCategory.Everyday, group => {
                    if (Profile.MainAccount == main) _store.SetMainAccount(main with { CategoryId = group });
                });
            foreach (var fund in Profile.FundAccounts.OrderBy(a => a.Name))
                AddAssignment(fund.Name, fund.CategoryId, fund.Investment ? CapitalCategory.Investments :
                    fund.Spending ? CapitalCategory.Everyday : CapitalCategory.Savings, group => {
                        if (Profile.FundAccounts.SingleOrDefault(a => a.Id == fund.Id) == fund)
                            _store.SaveFund(fund with { CategoryId = group });
                    });

            void AddAssignment(string name, Guid? group, CapitalCategory fallback, Action<Guid?> assign)
            {
                var current = CapitalCategory.Resolve(Profile, group, fallback);
                var row = Button("", async () => {
                    var options = CapitalCategory.BuiltIn.Concat(Profile.AccountCategories.OrderBy(c => c.Name)).ToArray();
                    var choice = await form.DisplayActionSheetAsync(name, L.T("Cancel"), null,
                        options.Select(AccountPresentation.CategoryName).ToArray());
                    if (options.FirstOrDefault(c => AccountPresentation.CategoryName(c) == choice) is { } selected)
                    {
                        assign(selected.Id == fallback.Id ? null : selected.Id);
                        Render();
                    }
                });
                row.Text = name + " · " + AccountPresentation.CategoryName(current);
                form.Form.Add(row);
            }
            foreach (var c in Profile.AccountCategories.OrderBy(c => c.Name))
            {
                form.Form.Add(Card(Text(c.Name, 17, bold: true), Actions(Button(L.T("Rename"), async () => {
                    if (await AccountPresentation.NameCategory(form, c) is not null) Render();
                }), Button(L.T("Remove"), async () => {
                    if (!await form.DisplayAlertAsync(c.Name, L.T("Return these accounts to their default categories?"), L.T("Remove"), L.T("Cancel"))) return;
                    _store.DeleteAccountCategory(c.Id); Render();
                }))));
            }
        }
        Render(); RefreshWithAccount(form, Render);
        await page.Navigation.PushModalAsync(new NavigationPage(form));
    }

    private static DatePicker DateInput(DateOnly date) => new() { Date = date.ToDateTime(TimeOnly.MinValue), Format = L.Current.DateFormat, TextColor = Ink };
    private static DateOnly ReadDate(DatePicker picker) => DateOnly.FromDateTime(picker.Date ?? DateTime.Today);
    private async Task Close() { await page.Navigation.PopModalAsync(); refresh(); }

    private Task EditMainAccount(Page owner) =>
        owner.Navigation.PushModalAsync(new NavigationPage(new MainBankAccountPage(_store, Close)));

    private async Task EditAccount(FundAccount? account, Page? owner = null)
    {
        owner ??= page;
        var user = AccountData.UserId;
        var ledgerCurrency = L.Currency;
        var form = new FinanceFormPage(L.T(account is null ? "Add account" : "Edit account"));
        var name = Entry(L.T("Name"), account?.Name);
        string[] kinds = ["Savings account", "Investment account", "Everyday account"];
        var kind = new Picker { ItemsSource = kinds.Select(L.T).ToArray(), SelectedIndex = account?.Spending == true ? 2 : account?.Investment == true ? 1 : 0 };
        var opening = Entry("0.00", Amount(account?.OpeningBalance ?? 0), true);
        opening.Keyboard = Keyboard.Text;
        var chosenLook = account == null ? null : AccountPresentation.Look(Profile,account.Id);
        var chosenCategory = account?.CategoryId;
        int currentKind = kind.SelectedIndex;
        AccountAppearance DefaultLook(int index) => AccountPresentation.Suggest(Profile, AccountPresentation.Default(index >= 2, index == 1));
        CapitalCategory DefaultGroup(int index) => index >= 2 ? CapitalCategory.Everyday : index == 1 ? CapitalCategory.Investments : CapitalCategory.Savings;
        if (chosenCategory == DefaultGroup(currentKind).Id) chosenCategory = null;
        var style = new AccountAppearanceEditor(name, chosenLook ?? DefaultLook(currentKind));
        form.Form.Add(Field(L.T("Account type"), kind));
        form.Form.Add(Field(L.T("Name"), name));
        form.Form.Add(style.View);
        var openingField = Field(L.T("Bank balance"), opening);
        var today = DateOnly.FromDateTime(DateTime.Today);
        decimal CurrentCash() => account is null ? 0 : FundBalances.Breakdown(Profile, account, today,
            FinanceWorkspaceService.Instance.Transactions, PaymentPlanService.Instance.Book, SavingsGoalService.Instance.Movements).Cash;
        var initialCash = CurrentCash();
        var cash = Entry("0.00", Amount(initialCash), true);
        cash.AutomationId = "investment-cash";
        var draftAccountId = account?.Id ?? Guid.NewGuid();
        var openingHoldings = new List<HoldingDraft>();
        var cashField = Stack(Field(L.F($"Cash in this account ({L.Currency})"), cash, L.T("Enter the cash shown by your broker. Add the investments you already own as holdings.")));
        form.Form.Add(cashField);
        if (account is null)
        {
            var positions = Stack();
            var openingValue = Text("", 17, Green, true);
            void ShowOpening()
            {
                positions.Clear();
                foreach (var draft in openingHoldings)
                {
                    var holding = draft.Holding;
                    positions.Add(Card(Text(holding.Name, 16, bold: true),
                        Text(L.F($"{holding.Units.ToString("G29", L.NumberCulture)} units · {L.Money(holding.Units * holding.UnitValue)}")),
                        Actions(Button(L.T("Edit"), () => Stage(draft)), Button(L.T("Remove"), () => {
                            openingHoldings.Remove(draft); ShowOpening(); return Task.CompletedTask;
                        }))));
                }
                ShowValue();
            }
            void ShowValue()
            {
                openingValue.IsVisible = L.TryMoney(cash.Text, out var amount);
                openingValue.Text = L.F($"Opening account value · {L.Money(amount + openingHoldings.Sum(d => decimal.Round(d.Holding.Units * d.Holding.UnitValue, 2)))}");
            }
            Task Stage(HoldingDraft? previous) => InvestmentViews.OpeningHolding(form, draftAccountId, previous, draft => {
                if (previous is null) openingHoldings.Add(draft);
                else openingHoldings[openingHoldings.IndexOf(previous)] = draft;
                ShowOpening();
            });
            cashField.Add(Text(L.T("Opening holdings"), 17, bold: true));
            cashField.Add(positions);
            cashField.Add(Button(L.T("Add opening holding"), () => Stage(null)));
            cashField.Add(openingValue);
            cash.TextChanged += (_, _) => ShowValue(); ShowOpening();
        }
        var monthly = Entry("0.00", Amount(0), true);
        var first = DateInput(DateOnly.FromDateTime(DateTime.Today));
        var openingDate = DateInput(account?.ClosingDate ?? today);
        openingDate.MaximumDate = DateTime.Today;
        if (account is null) openingDate.Date = null;
        var timing = new Picker();
        var dateField = Field(L.T("Statement balance date"), openingDate);
        var timingField = Field(L.T("When was this balance taken?"), timing,
            L.T("For a closing balance, enter the bank statement balance after all activity on that date. Only later dates change that balance. Confirm salary on Home using its actual bank date."));
        var foreign = new ForeignStatementFields(openingField, account?.StatementCurrency);
        var bankFields = Stack(timingField, dateField, foreign.View);
        var standing = Stack(Field(L.T("Monthly transfer from everyday spending (optional)"), monthly),
            Field(L.T("First transfer date"), first));
        void UpdateFields()
        {
            standing.IsVisible = account is null;
            cashField.IsVisible = kinds[kind.SelectedIndex] == "Investment account";
            bankFields.IsVisible = !cashField.IsVisible;
            timing.ItemsSource = new[] { L.T("Before all recorded activity"), L.T("End of day") };
            timing.SelectedIndex = account != null && account.ClosingDate == null ? 0 : 1;
            dateField.IsVisible = timing.SelectedIndex == 1;
        }
        timing.SelectedIndexChanged += (_, _) => dateField.IsVisible = timing.SelectedIndex == 1;
        kind.SelectedIndexChanged += (_, _) => {
            if (kind.SelectedIndex < 0) return;
            style.ChangeTypeDefaults(DefaultLook(currentKind), DefaultLook(kind.SelectedIndex));
            currentKind = kind.SelectedIndex;
            UpdateFields();
        }; UpdateFields();
        form.Form.Add(bankFields); form.Form.Add(standing);
        form.Finish(async () => {
            if (AccountData.UserId != user || ledgerCurrency != L.Currency)
                throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
            if (!cashField.IsVisible && openingHoldings.Count > 0)
                throw new ArgumentException(L.T("Choose an investment account or remove its opening holdings."));
            var original = cashField.IsVisible ? null : foreign.Read();
            decimal balance = original?.Converted ?? 0;
            if (original == null && !L.TryMoney(cashField.IsVisible ? cash.Text : opening.Text, out balance)) throw new ArgumentException(L.T("Check the opening balance."));
            if (bankFields.IsVisible && dateField.IsVisible && !openingDate.Date.HasValue)
                throw new ArgumentException(L.T("Choose the date of the bank balance you entered."));
            if (account is not null && Profile.FundAccounts.SingleOrDefault(a => a.Id == account.Id) != account)
                throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
            if (cashField.IsVisible && account is not null)
            {
                if (initialCash != CurrentCash()) throw new InvalidOperationException(L.T("This account changed. Reopen it before saving."));
                balance = account.OpeningBalance + balance - initialCash;
            }
            var fund = new FundAccount(draftAccountId, name.Text?.Trim() ?? "", balance, kind.SelectedIndex == 1) {
                Spending = kinds[kind.SelectedIndex] == "Everyday account", Appearance = style.Look, CategoryId = chosenCategory, StatementCurrency = original,
                ClosingDate = cashField.IsVisible ? account?.ClosingDate : timing.SelectedIndex == 1 ? ReadDate(openingDate) : null };
            var amount = string.IsNullOrWhiteSpace(monthly.Text) ? 0 : ReadMoney(monthly, "transfer");
            FundTransfer? transfer = amount == 0 ? null : new(Guid.NewGuid(), null, fund.Id, amount, ReadDate(first), true, null);
            // Today's broker cash already includes any deposits posted by this schedule.
            if (fund.Investment && transfer != null)
                fund = fund with { OpeningBalance = fund.OpeningBalance - amount * transfer.CountThrough(today) };
            _store.SaveFund(fund, transfer, openingHoldings.Select(d => d.Holding).ToArray());
            foreach (var draft in openingHoldings) InvestmentViews.SaveHistory(draft);
            await Close();
        });
        if (account is not null) form.Form.Add(Button(L.T("Delete account"), async () => {
            if (Community.Current.HasSharingLink(account.Id))
                throw new InvalidOperationException(L.T("Stop sharing this account before deleting it."));
            if (!await form.DisplayAlertAsync(L.T("Delete account"), account.Name, L.T("Delete"), L.T("Cancel"))) return;
            if (FinanceWorkspaceService.Instance.Transactions.Any(t => t.AccountId == account.Id) || RecurringExpenseStore.Current.Plans.Any(p => p.AccountId == account.Id)
                || PaymentPlanService.Instance.Book.Plans.Any(p => p.AccountId == account.Id || p.Reserve?.AccountId == account.Id || p.SetAsides.Any(s => s.From == account.Id || s.To == account.Id))
                || SavingsGoalService.Instance.Movements.Any(m => m.FromAccount == account.Id || m.ToAccount == account.Id)
                || PaymentPlanService.Instance.Book.History.Any(h => h.AccountId == account.Id || h.Reserve?.AccountId == account.Id))
                throw new ArgumentException(L.T("This account is used by expenses."));
            _store.DeleteFund(account.Id); await Close();
        }));
        await owner.Navigation.PushModalAsync(new NavigationPage(form));
    }

    private async Task EditTransfer(FundTransfer? transfer)
    {
        var form = new FinanceFormPage(L.T(transfer is null ? "New transfer" : "Edit transfer"));
        Guid?[] ids = new Guid?[] { null }.Concat(Profile.FundAccounts.Select(a => (Guid?)a.Id)).ToArray();
        Picker Choose(Guid? id)
        {
            var picker = new Picker { ItemsSource = ids.Select(key => AccountPresentation.Name(Profile,key)).ToArray(), SelectedIndex = Array.IndexOf(ids, id) };
            AccountPresentation.ColorPicker(picker,ids,Profile);
            return picker;
        }
        var from = Choose(transfer?.From); var to = Choose(transfer is null ? ids[1] : transfer.To);
        var money = Entry("0.00", transfer is null ? "" : Amount(transfer.Amount), true);
        var first = DateInput(transfer?.First ?? DateOnly.FromDateTime(DateTime.Today));
        var repeat = new Picker { ItemsSource = new[] { L.T("Once"), L.T("Monthly"), L.T("Custom…") },
            SelectedIndex = transfer?.Pattern is not null ? 2 : transfer?.Monthly == false ? 0 : 1 };
        var custom = new ScheduleEditor(transfer?.Pattern, ReadDate(first));
        first.DateSelected += (_,_) => custom.FollowStart(ReadDate(first));
        var limited = new Switch { IsToggled = transfer?.Until is not null };
        var until = DateInput(transfer?.Until ?? ReadDate(first));
        var endToggle = Field(L.T("Set an end date"), limited);
        var endDate = Field(L.T("Last transfer on or before"), until);
        void Dates() { custom.IsVisible = repeat.SelectedIndex == 2; endToggle.IsVisible = repeat.SelectedIndex > 0; endDate.IsVisible = endToggle.IsVisible && limited.IsToggled; }
        repeat.SelectedIndexChanged += (_, _) => Dates(); limited.Toggled += (_, _) => Dates(); Dates();
        form.Form.Add(Field(L.T("From account"), from)); form.Form.Add(Field(L.T("To account"), to));
        form.Form.Add(Field(L.F($"Amount ({L.Currency})"), money)); form.Form.Add(Field(L.T("First transfer date"), first));
        form.Form.Add(Field(L.T("Repeat"), repeat)); form.Form.Add(custom); form.Form.Add(endToggle); form.Form.Add(endDate);
        if (transfer is not null && transfer.Monthly)
            form.Form.Add(Text(L.T("Edits apply to the whole schedule. To change future payments only, end this schedule and add a new one."), 13, Muted));
        form.Finish(async () => {
            _store.SaveTransfer(new(transfer?.Id ?? Guid.NewGuid(), ids[from.SelectedIndex], ids[to.SelectedIndex], ReadMoney(money, "transfer", false),
                ReadDate(first), repeat.SelectedIndex > 0, repeat.SelectedIndex > 0 && limited.IsToggled ? ReadDate(until) : null) { Pattern = custom.IsVisible ? custom.Read() : null });
            await Close();
        });
        if (transfer is { Monthly: true }) form.Form.Add(Button(L.T("Archive"), async () => {
            if (!await form.DisplayAlertAsync(L.T("Archive transfer"), L.T("End this standing order after today? Transfers through today stay in both account balances."), L.T("Archive"), L.T("Cancel"))) return;
            _store.ArchiveTransfer(transfer.Id, DateOnly.FromDateTime(DateTime.Today)); await Close();
        }));
        await page.Navigation.PushModalAsync(new NavigationPage(form));
    }
}
