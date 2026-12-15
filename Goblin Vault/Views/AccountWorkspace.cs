using System.ComponentModel;
using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

internal static class AccountWorkspace
{
    // Expenses already use a stable default account (null AccountId). A missing
    // MainAccount means its opening statement has never been supplied.
    internal static void Open(Window window, FinanceProfileStore store, Func<Task> signOut, Func<Task>? restore = null)
    {
        Page? root = null;
        void Show()
        {
            if (store.Profile.MainAccount is null)
            {
                if (root is MainBankAccountPage) return;
                root = new MainBankAccountPage(store, signOut, setup: true, restore: restore);
            }
            else if (IncomeSetupPage.Required(store))
            {
                if (root is IncomeSetupPage) return;
                root = new IncomeSetupPage(store, signOut);
            }
            else
            {
                if (root is AppShell) return;
                var shell = new AppShell();
                root = shell;
                shell.Loaded += OfferTour;
            }
            window.Page = root;
        }

        async void OfferTour(object? sender, EventArgs e)
        {
            var shell = (AppShell)sender!;
            shell.Loaded -= OfferTour;
            if (window.Page == shell && store.Profile.MainAccount is not null)
                await GettingStartedPage.OfferIfNew(shell);
        }
        void AccountChanged(object? sender, EventArgs e) => window.Dispatcher.Dispatch(() => {
            if (window.Page == root && store == PersonalFinances.Instance) Show();
        });
        void WindowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Window.Page) && window.Page != root) Detach();
        }
        void Detach()
        {
            store.Changed -= AccountChanged;
            window.PropertyChanged -= WindowChanged;
            window.Destroying -= Closed;
        }
        void Closed(object? sender, EventArgs e) => Detach();

        store.Changed += AccountChanged;
        window.PropertyChanged += WindowChanged;
        window.Destroying += Closed;
        Show();
    }
}
