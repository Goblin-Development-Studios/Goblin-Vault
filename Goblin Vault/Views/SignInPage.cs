using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;
namespace Goblin_Vault.Views;

public sealed class SignInPage : ContentPage
{
    private bool _create, _busy;
    private readonly Entry _email = Entry(L.T("Email"));
    private readonly Entry _password = Entry(L.T("Password"));
    private readonly Entry _confirm = Entry(L.T("Confirm password"));
    private Label _feedback = Text("");
    private VerticalStackLayout _form = new();
    public SignInPage()
    {
        Title = "Goblin Vault"; BackgroundColor = Canvas;
        _email.Keyboard = Keyboard.Email; _email.IsTextPredictionEnabled = false;
        _password.IsPassword = true; _confirm.IsPassword = true;
        _password.IsSpellCheckEnabled = false; _password.IsTextPredictionEnabled = false;
        _confirm.IsSpellCheckEnabled = false; _confirm.IsTextPredictionEnabled = false;
        _password.Completed += async (_, _) => { if (!_create) await Submit(); else _confirm.Focus(); };
        Render();
    }
    private void Render()
    {
        foreach (var entry in new[] { _email, _password, _confirm })
            if (entry.Parent is Layout parent) parent.Remove(entry);
        var body = Body(); body.MaximumWidthRequest = 520;
        body.VerticalOptions = LayoutOptions.Center;
        var logo = new Image { Source = "goblin_vault_logo.png", WidthRequest = 88, HeightRequest = 88,
            Aspect = Aspect.AspectFit, InputTransparent = true };
        AutomationProperties.SetIsInAccessibleTree(logo, false);
        var brand = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12 };
        var name = Text("Goblin Vault", 24, Green, true);
        name.VerticalOptions = LayoutOptions.Center;
        brand.Add(logo);
        brand.Add(name, 1);
        body.Add(brand);
        AddInfoHeading(body, L.T(_create ? "Create your account" : "Welcome back"), L.T("Your expenses and plans, together on every device."));
        _feedback = Text("", 14, Colors.DarkRed);
        _form = Stack(Field(L.T("Email"), _email), Field(L.T("Password"), VisibilityControls.Password(_password, "password-visibility")));
        if (_create) _form.Add(Field(L.T("Confirm password"), VisibilityControls.Password(_confirm, "confirm-password-visibility")));
        _form.Add(Button(L.T(_create ? "Create account" : "Sign in"), Submit, true));
        if (!_create)
        {
            var reset = Button(L.T("Forgot password?"), Reset);
            var recover = Button("Lost your authenticator?", Recover);
            reset.BorderWidth = recover.BorderWidth = 0;
            reset.Padding = recover.Padding = new Thickness(4, 6);
            _form.Add(Columns(165, reset, recover));
        }
        _form.Add(Button(L.T(_create ? "Already have an account? Sign in" : "New here? Create an account"), () => { _create = !_create; _password.Text = ""; _confirm.Text = ""; Render(); return Task.CompletedTask; }));
        if (GoogleAccountSignIn.IsConfigured)
        {
            _form.Add(Text(L.T("Or"), 14, Muted));
            _form.Add(Button(L.T("Continue with Google"), Google));
        }
        _form.Add(_feedback);
        body.Add(Card(_form));
        var languages = new Picker { ItemsSource = new[] { "English", "Deutsch", "Italiano" }, SelectedIndex = Array.IndexOf(new[] { "en", "de", "it" }, L.Current.Language), TextColor = Green };
        languages.SelectedIndexChanged += (_, _) => {
            if (languages.SelectedIndex < 0) return;
            L.Apply(L.Current with { Language = new[] { "en", "de", "it" }[languages.SelectedIndex] });
            Preferences.Set("welcome.language", L.Current.Language); Render();
        };
        body.Add(Field(L.T("Language"), languages)); Content = Scroll(body);
    }
    private async Task Run(Func<Task<bool>> action)
    {
        if (_busy) return;
        _busy = true; _form.IsEnabled = false; _feedback.Text = L.T("Please wait…");
        try
        {
            if (await action())
            {
                _password.Text = _confirm.Text = "";
                await ((App)Application.Current!).OpenAccountAsync(Window);
            }
            else if (FirebaseAuthService.Instance.ChallengeFactors.Count > 0) { _password.Text = ""; _confirm.Text = ""; Challenge(); }
            else _feedback.Text = FirebaseAuthService.Instance.LastError;
        }
        catch (OperationCanceledException) { _feedback.Text = L.T("Sign-in cancelled."); }
        catch { _feedback.Text = L.T("Sign-in could not be completed. Please try again."); }
        finally { _busy = false; _form.IsEnabled = true; }
    }
    private Task Submit()
    {
        if (_create && _password.Text != _confirm.Text) { _feedback.Text = L.T("Passwords do not match."); return Task.CompletedTask; }
        return Run(() => FirebaseAuthService.Instance.SignInEmailAsync(_email.Text ?? "", _password.Text ?? "", _create));
    }
    private Task Google() => Run(async () => await FirebaseAuthService.Instance.SignInGoogleAsync(await GoogleAccountSignIn.GetIdTokenAsync()));
    private void Challenge()
    {
        var auth = FirebaseAuthService.Instance;
        var factors = auth.ChallengeFactors;
        var body = Body(); body.MaximumWidthRequest = 520;
        AddHeading(body, L.T("Verify this device"), L.T("Enter the current code from your authenticator."));
        var methods = new Picker { Title = L.T("Authenticator"), ItemsSource = factors.Select(f => f.Name).ToList(), SelectedIndex = 0 };
        var otp = AuthenticatorPage.CodeEntry();
        _feedback = Text("", 14, Colors.DarkRed);
        _form = Stack();
        if (factors.Count > 1) _form.Add(methods);
        _form.Add(Field(L.T("Six-digit code"), otp));
        _form.Add(Button("Lost your authenticator?", Recover));
        async Task Verify()
        {
            if (_busy || methods.SelectedIndex < 0) return;
            _busy = true; _form.IsEnabled = false;
            try
            {
                if (await auth.FinishChallengeAsync(factors[methods.SelectedIndex].Id, otp.Text?.Trim() ?? ""))
                { otp.Text = ""; await ((App)Application.Current!).OpenAccountAsync(Window); }
                else _feedback.Text = auth.LastError;
            }
            finally { _busy = false; _form.IsEnabled = true; }
        }
        otp.Completed += async (_, _) => await Verify();
        _form.Add(Button(L.T("Verify"), Verify, true));
        _form.Add(Button(L.T("Back to sign in"), () => { auth.ClearChallenge(); Render(); return Task.CompletedTask; }));
        _form.Add(_feedback); body.Add(Card(_form)); Content = Scroll(body);
    }
    private Task Recover()
    {
        var window = Window;
        var app = (App)Application.Current!;
        FirebaseAuthService.Instance.ClearChallenge();
        window.Page = new DeviceRecoveryPage(_email.Text ?? "", () =>
        {
            window.Page = new AuthenticatorPage(() => app.OpenAccountAsync(window), () => app.SignOutAsync(window), replace: true);
            return Task.CompletedTask;
        }, () => { window.Page = new SignInPage(); return Task.CompletedTask; });
        return Task.CompletedTask;
    }
    private async Task Reset()
    {
        if (_busy) return;
        _busy = true; _form.IsEnabled = false;
        try { _feedback.Text = await FirebaseAuthService.Instance.ResetPasswordAsync(_email.Text ?? "")
            ? L.T("If this email has an account, a password reset link is on its way.") : FirebaseAuthService.Instance.LastError; }
        finally { _busy = false; _form.IsEnabled = true; }
    }
}
