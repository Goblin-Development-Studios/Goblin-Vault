using Goblin_Vault.Repositories;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Services;

public sealed class AppSetupState
{
    private const string HasCompletedSetupKey = "app.setup.hasCompleted";

    public static AppSetupState Instance { get; } = new();

    private AppSetupState()
    {
    }

    public bool HasCompletedSetup
    {
        get => Preferences.Get(HasCompletedSetupKey, false);
        private set => Preferences.Set(HasCompletedSetupKey, value);
    }

    public bool ShouldShowSetup(
        FirebaseRealtimeDatabaseSettings firebaseSettings,
        IFirebaseAuthService firebaseAuth)
    {
        if (!HasCompletedSetup)
        {
            return true;
        }

        return firebaseSettings.UseRealtimeDatabase &&
            firebaseSettings.UseAuthenticatedUserPath &&
            !firebaseAuth.IsSignedIn;
    }

    public void MarkCompleted()
    {
        HasCompletedSetup = true;
    }
}
