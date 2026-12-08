using System.Windows.Input;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;
using Microsoft.Maui.Controls;

namespace Goblin_Vault.ViewModels;

public sealed class SetupViewModel : ViewModelBase
{
    private readonly FirebaseRealtimeDatabaseSettings _firebaseSettings;
    private readonly IFirebaseAuthService _firebaseAuth;
    private readonly AppSetupState _setupState;
    private string _databaseUrl;
    private string _webApiKey;
    private string _authEmail;
    private string _authPassword = string.Empty;
    private string _feedback = string.Empty;

    public SetupViewModel()
        : this(
            FirebaseRealtimeDatabaseSettings.Instance,
            FirebaseAuthService.Instance,
            AppSetupState.Instance)
    {
    }

    public SetupViewModel(
        FirebaseRealtimeDatabaseSettings firebaseSettings,
        IFirebaseAuthService firebaseAuth,
        AppSetupState setupState)
    {
        _firebaseSettings = firebaseSettings;
        _firebaseAuth = firebaseAuth;
        _setupState = setupState;
        _databaseUrl = firebaseSettings.DatabaseUrl;
        _webApiKey = firebaseSettings.WebApiKey;
        _authEmail = firebaseAuth.Email;
        SaveFirebaseCommand = new Command(SaveFirebaseSettings);
        SignInCommand = new Command(() => SignInOrCreate(createAccount: false));
        CreateAccountCommand = new Command(() => SignInOrCreate(createAccount: true));
        UseLocalOnlyCommand = new Command(async () => await UseLocalOnlyAsync());
        ContinueCommand = new Command(async () => await ContinueAsync());
        OpenSettingsCommand = new Command(async () => await OpenSettingsAsync());
    }

    public ICommand SaveFirebaseCommand { get; }
    public ICommand SignInCommand { get; }
    public ICommand CreateAccountCommand { get; }
    public ICommand UseLocalOnlyCommand { get; }
    public ICommand ContinueCommand { get; }
    public ICommand OpenSettingsCommand { get; }

    public string DatabaseUrl
    {
        get => _databaseUrl;
        set
        {
            if (SetProperty(ref _databaseUrl, value))
            {
                OnPropertyChanged(nameof(EndpointPreview));
            }
        }
    }

    public string WebApiKey
    {
        get => _webApiKey;
        set => SetProperty(ref _webApiKey, value);
    }

    public string AuthEmail
    {
        get => _authEmail;
        set => SetProperty(ref _authEmail, value);
    }

    public string AuthPassword
    {
        get => _authPassword;
        set => SetProperty(ref _authPassword, value);
    }

    public string Feedback
    {
        get => _feedback;
        private set
        {
            if (SetProperty(ref _feedback, value))
            {
                OnPropertyChanged(nameof(HasFeedback));
            }
        }
    }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(Feedback);
    public string AuthStatus => _firebaseAuth.Status;
    public string SecuritySummary => _firebaseAuth.IsSignedIn
        ? "Firebase will sync under your authenticated user path."
        : "Firebase sync uses a private user path after sign-in. Local mode stays available.";
    public string EndpointPreview
    {
        get
        {
            if (!_firebaseAuth.IsSignedIn)
            {
                return "Sign in to preview the user-scoped Firebase endpoint.";
            }

            return FirebaseRealtimeDatabaseSettings.BuildEndpoint(
                    DatabaseUrl,
                    FirebaseRealtimeDatabaseSettings.ResolveRootPath(
                        _firebaseSettings.RootPath,
                        useAuthenticatedUserPath: true,
                        _firebaseAuth.UserId))?
                .ToString()
                ?? "Paste a valid Firebase Realtime Database URL";
        }
    }

    private void SaveFirebaseSettings()
    {
        _firebaseSettings.DatabaseUrl = DatabaseUrl;
        _firebaseSettings.WebApiKey = WebApiKey;
        _firebaseSettings.UseRealtimeDatabase = true;
        _firebaseSettings.UseAuthenticatedUserPath = true;
        _firebaseAuth.ConfigureApiKey(WebApiKey);
        DatabaseUrl = _firebaseSettings.DatabaseUrl;
        WebApiKey = _firebaseSettings.WebApiKey;
        Feedback = "Firebase settings saved. Sign in to enable cloud sync.";
        RefreshSetupProperties();
    }

    private void SignInOrCreate(bool createAccount)
    {
        SaveFirebaseSettings();
        var signedIn = createAccount
            ? _firebaseAuth.SignUpWithEmailPassword(AuthEmail, AuthPassword)
            : _firebaseAuth.SignInWithEmailPassword(AuthEmail, AuthPassword);

        if (!signedIn)
        {
            Feedback = _firebaseAuth.Status;
            RefreshSetupProperties();
            return;
        }

        AuthPassword = string.Empty;
        _setupState.MarkCompleted();
        Feedback = _firebaseAuth.Status;
        RefreshSetupProperties();
        _ = Shell.Current.GoToAsync("//home");
    }

    private async Task UseLocalOnlyAsync()
    {
        _firebaseSettings.DatabaseUrl = DatabaseUrl;
        _firebaseSettings.WebApiKey = WebApiKey;
        _firebaseSettings.UseRealtimeDatabase = false;
        _firebaseSettings.UseAuthenticatedUserPath = true;
        _firebaseAuth.ConfigureApiKey(WebApiKey);
        _setupState.MarkCompleted();
        Feedback = "Local JSON mode is active.";
        RefreshSetupProperties();
        await Shell.Current.GoToAsync("//home");
    }

    private async Task ContinueAsync()
    {
        _setupState.MarkCompleted();
        await Shell.Current.GoToAsync("//home");
    }

    private async Task OpenSettingsAsync()
    {
        _setupState.MarkCompleted();
        await Shell.Current.GoToAsync("//settings");
    }

    private void RefreshSetupProperties()
    {
        OnPropertyChanged(nameof(AuthStatus));
        OnPropertyChanged(nameof(SecuritySummary));
        OnPropertyChanged(nameof(EndpointPreview));
    }
}
