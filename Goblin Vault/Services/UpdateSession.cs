namespace Goblin_Vault.Services;

// One per main activity. A pause alone (for example a permission dialog)
// doesn't mean the user has opened the app again.
internal sealed class UpdateSession
{
    private bool _entering = true;
    private bool _returningFromUpdater;
    public bool ExternalFlow { get; set; }

    public bool Resume()
    {
        bool check = _entering && !_returningFromUpdater;
        _entering = _returningFromUpdater = false;
        return check;
    }

    public void Pause() => _returningFromUpdater = ExternalFlow;
    public void Background() => _entering = true;
}
