using Goblin_Vault.Services;
using Goblin_Vault.Views;
namespace Goblin_Vault;

public partial class App : Application
{
    private readonly ReceiptModelUpdates receiptModels = new(FileSystem.AppDataDirectory, new HttpClient());
    public App()
    {
        InitializeComponent(); UserAppTheme = AppTheme.Light;
        ReceiptLineParser.Models = receiptModels;
        var language = Preferences.Get("welcome.language", "en");
        L.Apply(new Models.RegionalPreferences { Language = language is "de" or "it" ? language : "en" });
#if WINDOWS
        // A notification click can launch the app before the vault is unlocked.
        if (Community.Categories.Any(Community.Allowed)) DesktopAlerts.Initialize();
#endif
    }
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var loading = new ContentPage { BackgroundColor = FinanceUi.Canvas, Content = new ActivityIndicator { IsRunning = true, Color = FinanceUi.Green, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center } };
        var window = new Window(loading);
        var started = false;
        loading.Appearing += async (_, _) => {
            if (started) return; started = true;
            _ = receiptModels.RefreshAsync();
            await FirebaseAuthService.Instance.RestoreAsync();
            if (FirebaseAuthService.Instance.IsSignedIn) await OpenAccountAsync(window);
            else window.Page = new SignInPage();
        };
        void Online(object? sender, ConnectivityChangedEventArgs e)
        {
            if (e.NetworkAccess == NetworkAccess.Internet) Dispatcher.Dispatch(() => {
                if (window.Page is AppShell) _ = ScannerLearning.Current.SyncAsync(true);
            });
        }
        Connectivity.Current.ConnectivityChanged += Online;
        window.Destroying += (_, _) => Connectivity.Current.ConnectivityChanged -= Online;
        window.Resumed += async (_, _) => {
            _ = receiptModels.RefreshAsync();
            if (window.Page is AppShell) _ = ScannerLearning.Current.SyncAsync();
            if (AccountSync.Current is { } sync) { sync.CheckResetOnOpen(); await sync.RefreshAsync(); }
        };
        return window;
    }
    public async Task OpenAccountAsync(Window window)
    {
        if (FirebaseAuthService.Instance.NeedsEnrollment)
        {
            window.Page = new AuthenticatorPage(() => OpenAccountAsync(window), () => SignOutAsync(window));
            return;
        }
        try { await LoadAccountAsync(window); }
        catch
        {
            if (AccountSync.Current is { } sync) await sync.StopAsync();
            window.Page = new ContentPage { BackgroundColor = FinanceUi.Canvas, Content = FinanceUi.Scroll(FinanceUi.Stack(
                FinanceUi.Text(L.T("Could not open your saved records."), 24, bold: true),
                FinanceUi.Text(L.T("Your files have been kept. Try opening the account again.")),
                FinanceUi.Button(L.T("Try again"), () => OpenAccountAsync(window), true),
                FinanceUi.Button(L.T("Sign out"), () => SignOutAsync(window)))) };
        }
    }
    private async Task LoadAccountAsync(Window window)
    {
        var auth = FirebaseAuthService.Instance;
        if (!auth.IsSignedIn) { window.Page = new SignInPage(); return; }
        if (AccountSync.Current is { } previous) await previous.StopAsync();
        AccountData.Select(auth.UserId);
        Repositories.FirebaseRealtimeDatabaseSettings.Instance.UseRealtimeDatabase = false;
        var profile = PersonalFinances.Instance;
        profile.Changed += (_, _) => L.Apply(profile.Profile.Region);
        L.Apply(profile.Profile.Region);
        var sync = new AccountSync();
        var synced = await sync.RefreshAsync();
        if (!auth.IsSignedIn) { await sync.StopAsync(); AccountData.Select(""); window.Page = new SignInPage(); return; }
        if (sync.Access is VaultAccess.Setup or VaultAccess.Locked)
        {
            if (sync.Access == VaultAccess.Setup && await auth.SecurityAsync() is { } info && (!info.Verified || info.Factors.Count == 0))
            {
                window.Page = new AuthenticatorPage(() => OpenAccountAsync(window), () => SignOutAsync(window));
                return;
            }
            window.Page = new VaultAccessPage(sync, success => EnterShellAsync(window, sync, success));
            return;
        }
        await EnterShellAsync(window, sync, synced);
    }

    private async Task EnterShellAsync(Window window, AccountSync sync, bool synced)
    {
        var auth = FirebaseAuthService.Instance;
        if (AccountSync.Current != sync || !auth.IsSignedIn) return;
        if (sync.ReopenAfterReset) { await OpenAccountAsync(window); return; }
        var learning = ScannerLearning.Current;
        var uid = AccountData.UserId;
        ReceiptLineParser.SharedTotal = () => AccountData.UserId == uid && (learning.Active & (1 << SharedScannerModel.TotalPattern)) != 0;
        _ = learning.SyncAsync();
        // An imported statement can satisfy setup without asking for its balance again.
        if (synced && AccountData.Generation is null) await OfferLegacyImport(window.Page!);
        if (AccountSync.Current != sync || !auth.IsSignedIn) return;
        if (sync.ReopenAfterReset) { await OpenAccountAsync(window); return; }
        AccountWorkspace.Open(window, PersonalFinances.Instance, () => SignOutAsync(window),
            synced ? null : () => OpenAccountAsync(window));
        sync.Changed += async (_, _) => {
            if (AccountSync.Current != sync || window.Page is not (AppShell or MainBankAccountPage or IncomeSetupPage)) return;
            if (!auth.IsSignedIn) await SignOutAsync(window);
            else if (sync.ReopenAfterReset)
            {
                window.Page = new ContentPage { Content = new ActivityIndicator { IsRunning = true } };
                await OpenAccountAsync(window);
            }
        };
        sync.Start(Dispatcher);
        Community.Current.Start(sync);
    }
    public async Task SignOutAsync(Window window)
    {
        await Community.Current.SignOutAsync();
        if (AccountSync.Current is { } sync) await sync.StopAsync();
        ReceiptLineParser.SharedTotal = null;
        FirebaseAuthService.Instance.SignOut(); AccountData.Select("");
        window.Page = new SignInPage();
    }
    private static async Task OfferLegacyImport(Page page)
    {
        var legacy = Path.Combine(FileSystem.AppDataDirectory, "finance-profile.json");
        var decision = Path.Combine(FileSystem.AppDataDirectory, "legacy-account-import.txt");
        if (!File.Exists(legacy) || File.Exists(decision)) return;
        // Only offer importing into an empty account. Never silently overwrite an existing account.
        if (FinanceWorkspaceService.Instance.Transactions.Count > 0 || PersonalFinances.Instance.Profile.Items.Count > 0
            || PersonalFinances.Instance.Profile.IncomeReceipts.Count > 0 || PersonalFinances.Instance.Profile.IncomingPayments.Count > 0 || PersonalFinances.Instance.Profile.OwedShares.Count > 0 || PersonalFinances.Instance.Profile.MainAccount is not null || PersonalFinances.Instance.Profile.FundAccounts.Count > 0 || PersonalFinances.Instance.Profile.PhysicalAssets.Count > 0 || PaymentPlanService.Instance.Book.Plans.Count > 0 || SavingsGoalService.Instance.Goals.Count > 0) return;
        if (!await page.DisplayAlertAsync(L.T("Keep your existing records?"),
            L.T("This device has records from the previous version. Add them to this account? The original files will be kept."), L.T("Add my records"), L.T("Not now"))) return;
        var folder = AccountData.DirectoryPath;
        foreach (var file in new[] { "finance-profile.json", "transactions.json", "payments.json", "savings-goals.json", "savings-goal-movements.json", "receipts.json", "classification-rules.json", "import-history.json" })
        {
            var source = Path.Combine(FileSystem.AppDataDirectory, file);
            if (File.Exists(source)) File.Copy(source, Path.Combine(folder, file), true);
        }
        var oldPhotos = Path.Combine(FileSystem.AppDataDirectory, "receipt-attachments");
        var newPhotos = Path.Combine(folder, "receipt-attachments");
        if (Directory.Exists(oldPhotos))
        {
            Directory.CreateDirectory(newPhotos);
            foreach (var photo in Directory.EnumerateFiles(oldPhotos)) File.Copy(photo, Path.Combine(newPhotos, Path.GetFileName(photo)), true);
            var receiptsPath = Path.Combine(folder, "receipts.json");
            if (File.Exists(receiptsPath))
            {
                var receipts = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(receiptsPath))!.AsArray();
                foreach (var receipt in receipts)
                    if (receipt?["ImagePath"]?.GetValue<string>() is string image && Path.GetDirectoryName(image) == oldPhotos)
                        receipt["ImagePath"] = Path.Combine(newPhotos, Path.GetFileName(image));
                File.WriteAllText(receiptsPath, receipts.ToJsonString());
            }
        }
        PersonalFinances.Instance.Reload(); PaymentPlanService.Instance.Reload(); FinanceWorkspaceService.Instance.ReloadTransactions();
        ((SavingsGoalService)SavingsGoalService.Instance).Reload();
        ((CategoryLearningService)CategoryLearningService.Instance).Reload();
        File.WriteAllText(decision, AccountData.UserId);
        await AccountSync.Current!.RefreshAsync();
    }
}
