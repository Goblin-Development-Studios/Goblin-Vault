using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class SharingView
{
    internal static Button Control(VaultPage page,Guid? account)
    {
        var action = Button(L.T(Community.Current.Owned(account) == null ? "Share account" : "Shared account"),
            () => Open(page,account));
        action.AutomationId = "share-account";
        return action;
    }

    internal static async Task Open(Page owner,Guid? account,string? roomId = null)
    {
        var community = Community.Current;
        var page = new VaultPage { Title=L.T("Shared account") };
        var draft = "";
        int take = 25;
        var body = Body();
        body.MaximumWidthRequest = 800;
        var status = Text("",14,Muted);
        var state = Stack();
        body.Add(status);
        body.Add(state);
        page.SetSurface(Scroll(body));
        void Update(object? sender,EventArgs args)
        {
            status.Text = community.Status;
            status.IsVisible = community.Status.Length > 0;
        }
        void Show(object? sender,EventArgs args)
        {
            Update(sender,args);
            state.Clear();
            var room = roomId == null ? community.Owned(account) : community.Rooms.GetValueOrDefault(roomId);
            if (room == null && roomId != null)
            {
                state.Add(Text(L.T("You no longer have access.")));
                return;
            }
            if (room == null || room.Link.Other == null && roomId == null)
            {
                var id = Entry("GV-…",draft);
                id.AutomationId = "invite-vault-id";
                id.TextChanged += (_,e) => draft = e.NewTextValue ?? "";
                var invite = Button(L.T("Invite"),async () => {
                    string code;
                    try { code = SharingCrypto.Parse(draft); }
                    catch (FormatException) { throw new InvalidOperationException(L.T("Paste a valid Vault ID.")); }
                    var warning = L.T("This shares the account name, current balance and past and future statement entries. Both people can change or delete any shared entry. Your other accounts, private notes and receipts stay private.");
                    if (!await page.DisplayAlertAsync(L.T("Share account"),SharingCrypto.Format(code) + "\n\n" + warning,L.T("Invite"),L.T("Cancel"))) return;
                    await community.Invite(account,code);
                    draft = "";
                    Show(null,EventArgs.Empty);
                },true);
                invite.AutomationId = "send-invitation";
                state.Add(Card(Text(L.T("Share account"),20,bold:true),
                    Field(L.T("Their Vault ID"),id,L.T("They can copy this from Settings → Account.")),invite));
            }
            else if (room.Link.Other != null)
            {
                var link = room.Link;
                var peer = Text(SharingCrypto.Format(link.Other),14,Muted);
                peer.LineBreakMode = LineBreakMode.CharacterWrap;
                var label = L.T(!link.Accepted ? "Cancel invitation" : link.Owner ? "Stop sharing" : "Leave account");
                state.Add(Card(Text(L.T(link.Accepted ? "Shared with" : "Invitation pending"),17,bold:true),peer,
                    Button(label,async () => {
                        if (!await page.DisplayAlertAsync(label,L.T("This ends access for the invited person. Existing entries stay with the owner."),label,L.T("Cancel"))) return;
                        await community.StopSharing(link);
                        await page.Navigation.PopModalAsync();
                    })));
            }
            if (room == null) return;
            var data = room.Statement;
            var store = PersonalFinances.Instance;
            var ownerAccount = room.Link.Owner && roomId != null
                ? store.Profile.FundAccounts.FirstOrDefault(f => community.Owned(f.Id)?.Link.Id == roomId)?.Id : account;
            var look = room.Link.Owner ? AccountPresentation.Look(store.Profile,ownerAccount)
                : AccountPresentation.JoinedLooks(store.Profile,community.Joined)[room.Link.Id];
            var tint = AccountPresentation.Tint(look);
            string Money(decimal value) => data.Currency + " " + L.Number(value);
            var heading = AccountPresentation.WithGroup(Text(data.Name,16,Colors.White,true),Colors.White,room.Link.Accepted,"shared-heading-group");
            state.Add(AccountPresentation.Balance(look,heading,Text(Money(data.Balance),31,Colors.White,true)));
            if (!room.Link.Owner)
            {
                var style = Button(L.T("Account appearance"),async () => {
                    var form = new FinanceFormPage(L.T("Account appearance"));
                    var editor = new AccountAppearanceEditor(new Entry { Text=data.Name },look);
                    form.Form.Add(Text(L.T("Only you see this color and icon."),14,Muted));
                    form.Form.Add(editor.View);
                    form.Finish(async () => {
                        if (store != PersonalFinances.Instance || !community.Joined.Any(r => r.Link.Id == room.Link.Id))
                            throw new InvalidOperationException(L.T("You no longer have access."));
                        store.SaveSharedAccountStyle(Guid.ParseExact(room.Link.Id,"N"),editor.Look);
                        await form.Navigation.PopModalAsync();
                    }).AutomationId = "save-shared-style";
                    await page.Navigation.PushModalAsync(new NavigationPage(form));
                });
                style.AutomationId = "edit-shared-style";
                style.TextColor = tint;
                style.ImageSource = AccountPresentation.Icon(look);
                state.Add(style);
            }
            state.Add(Info(Text(L.T("Shared statement"),19,bold:true),
                L.T("Changes here affect the shared balance in Capital. Private receipts, budgets and plans stay separate.")));
            state.Add(ActionGrid(Button(L.T("Add entry"),() => Edit(page,community,room,null),true),
                Button(L.T("Refresh"),community.RefreshAsync)));
            foreach (var (key,line) in data.Entries.OrderByDescending(p => p.Value.Date).Take(take))
            {
                var row = Button(line.Name + "\n" + L.Date(line.Date) + "   ·   " + Money(line.Change),() => Edit(page,community,room,key));
                row.LineBreakMode = LineBreakMode.WordWrap;
                row.TextColor = tint;
                row.BorderColor = tint.WithAlpha(.4f);
                row.AutomationId = "shared-entry-" + key;
                state.Add(row);
            }
            if (take < data.Entries.Count) state.Add(Button(L.T("Load more"),() => {
                take += 25;
                Show(null,EventArgs.Empty);
                return Task.CompletedTask;
            }));
            else state.Add(Text(L.T("Starting value") + "   ·   " + Money(data.Opening),14,Muted));
        }
        page.Appearing += (_,_) => {
            community.StatementsChanged += Show;
            community.Changed += Update;
            Show(null,EventArgs.Empty);
            _ = community.RefreshAsync();
        };
        page.Disappearing += (_,_) => {
            community.StatementsChanged -= Show;
            community.Changed -= Update;
        };
        await owner.Navigation.PushModalAsync(new NavigationPage(page));
    }

    private static Task Edit(Page owner, Community community, SharedRoom room, string? key)
    {
        var row = key == null ? null : room.Statement.Entries[key];
        var page = new FinanceFormPage(L.T(row == null ? "Add entry" : "Edit entry"));
        var description = Entry(L.T("Description"),row?.Name);
        description.MaxLength = 200;
        var amount = Entry("",row == null ? "" : Amount(Math.Abs(row.Change)),true);
        var date = new DatePicker { MaximumDate=DateTime.Today,Date=row?.Date.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today, Format=L.Current.DateFormat };
        var kind = new Picker { ItemsSource=new[] { L.T("Expense"),L.T("Money received") },SelectedIndex=row?.Change > 0 ? 1 : 0 };
        page.Form.Add(Field(L.T("Description"),description));
        page.Form.Add(Columns(180, Field(L.T("Date"),date), Field(L.T("Type"),kind)));
        page.Form.Add(Field(L.T("Amount") + " (" + room.Statement.Currency + ")",amount));
        page.Finish(async () => {
            if (string.IsNullOrWhiteSpace(description.Text)) throw new InvalidOperationException(L.T("Enter a description."));
            var value = ReadMoney(amount,"",false) * (kind.SelectedIndex == 0 ? -1 : 1);
            await community.Edit(room,key ?? "a" + Guid.NewGuid().ToString("N"),
                new(DateOnly.FromDateTime(date.Date ?? DateTime.Today),description.Text.Trim(),value));
            await page.Navigation.PopModalAsync();
        },L.T("Save"));
        if (row != null) page.Form.Add(Button(L.T("Delete entry"),async () => {
            if (!await page.DisplayAlertAsync(L.T("Delete entry"),L.T("Remove this entry for both people?"),L.T("Delete"),L.T("Cancel"))) return;
            await community.Edit(room,key!,null);
            await page.Navigation.PopModalAsync();
        }));
        return owner.Navigation.PushModalAsync(new NavigationPage(page));
    }
}
