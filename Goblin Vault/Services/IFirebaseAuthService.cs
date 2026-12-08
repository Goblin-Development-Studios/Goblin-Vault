namespace Goblin_Vault.Services;

public interface IFirebaseAuthService
{
    string Email { get; }
    string UserId { get; }
    string Status { get; }
    string LastError { get; }
    bool IsSignedIn { get; }

    void ConfigureApiKey(string webApiKey);
    bool SignUpWithEmailPassword(string email, string password);
    bool SignInWithEmailPassword(string email, string password);
    bool TryGetIdToken(out string idToken);
    void SignOut();
}
