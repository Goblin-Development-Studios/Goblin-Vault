using Goblin_Vault.Models;
using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

internal sealed class PurchasePicker : VerticalStackLayout
{
    public PurchasePicker(Guid? selected, Action<Guid?> changed)
    {
        var choices = FinanceWorkspaceService.Instance.Transactions
            .Where(t => t.ReviewStatus == ReviewStatus.Approved && !t.IsPlannedPayment)
            .OrderByDescending(t => t.Date).ToArray();
        var filter = new SearchBar { Placeholder = L.T("Find a purchase") };
        var picker = new Picker { Title = L.T("Linked purchase") };
        Transaction[] options = [];
        bool filtering = false;
        void Filter()
        {
            filtering = true;
            var query = filter.Text?.Trim() ?? "";
            options = choices.Where(t => t.CounterpartyDisplay.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                t.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(50).ToArray();
            var keep = choices.FirstOrDefault(t => t.Id == selected);
            if (keep != null && !options.Contains(keep)) options = [keep, .. options];
            picker.ItemsSource = new[] { L.T("Unlinked") }.Concat(options.Select(t => $"{L.Date(t.Date)} · {t.CounterpartyDisplay} · {t.AmountDisplay}")).ToArray();
            picker.SelectedIndex = Array.FindIndex(options, t => t.Id == selected) + 1;
            filtering = false;
        }
        filter.TextChanged += (_, _) => Filter();
        picker.SelectedIndexChanged += (_, _) => {
            if (filtering || picker.SelectedIndex < 0) return;
            selected = picker.SelectedIndex > 0 ? options[picker.SelectedIndex - 1].Id : null;
            changed(selected);
        };
        Filter(); Children.Add(filter); Children.Add(picker);
    }
}
