namespace Goblin_Vault.Services;

// One per main activity. A pause alone (for example a permission dialog)
// doesn't mean the user has opened the app again.
internal sealed class UpdateSession
{
    private bool _entering = true;
    private bool _returningFromUpdater;
    private string? _available;

    public bool ExternalFlow { get; set; }
    public event Action? Changed;
    public string? Available
    {
        get => _available;
        set
        {
            if (value == _available) return;
            _available = value;
            Notify();
        }
    }

    public void Notify() => Changed?.Invoke();

    public bool ShowInInbox(string category, string search) =>
        search.Length == 0 && (category == "updates" || (category.Length == 0 && Available != null));

    public bool Resume()
    {
        bool check = _entering && !_returningFromUpdater;
        _entering = _returningFromUpdater = false;
        return check;
    }

    public void Pause() => _returningFromUpdater = ExternalFlow;
    public void Background() => _entering = true;
}
