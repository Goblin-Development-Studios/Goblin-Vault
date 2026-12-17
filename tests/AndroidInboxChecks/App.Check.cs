using Goblin_Vault.Services;

namespace Goblin_Vault;

// Use the real Android Shell and notification controls with local test messages.
public partial class App : Application
{
    public App() => InitializeComponent();
    public Task OpenAccountAsync(Window window) => throw new NotSupportedException();
    public Task SignOutAsync(Window window) => throw new NotSupportedException();

    protected override Window CreateWindow(IActivationState? activationState)
    {
        AccountData.Select("android-inbox-" + Guid.NewGuid().ToString("N"));
        Community.Current.FixtureInbox();
        return new Window(new AppShell());
    }
}
