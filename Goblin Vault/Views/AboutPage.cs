using System.Reflection;
using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

public sealed class AboutPage : FinancePage
{
    public AboutPage() => Prepare(this, L.T("About"));

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Prepare(this, L.T("About"));
        var body = Body();
        body.MaximumWidthRequest = 720;

#if ANDROID
        var version = AppInfo.Current.VersionString;
        var build = AppInfo.Current.BuildString;
#else
        // The unpackaged Windows app can have a different installer identity.
        var assembly = typeof(AboutPage).Assembly;
        var version = assembly.GetName().Version?.ToString(3) ?? AppInfo.Current.VersionString;
        var build = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GoblinVaultBuild")?.Value ?? AppInfo.Current.BuildString;
#endif
        var installed = Text(L.F($"Version {version} · Build {build}"), 15, Brass, true);
        installed.AutomationId = "about-version";
        var identity = Stack(Text("Goblin Vault", 23, Colors.White, true), installed,
            Text("Goblin Development Studios", 13, Colors.White));
        identity.Spacing = 4;
        var header = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        header.Add(new Image { Source = "goblin_vault_logo.png", WidthRequest = 60, HeightRequest = 60,
            VerticalOptions = LayoutOptions.Center });
        header.Add(identity, 1);
        body.Add(BalanceCard(header));

        var heading = Text(L.T("Release notes"), 20, Pine, true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        body.Add(heading);
        foreach (var note in ReleaseHistory.Notes)
        {
            var title = Text($"Goblin Vault {note.Version}", 17, Pine, true);
            SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level3);
            var description = Text(L.T(note.Text), 15);
            description.LineHeight = 1.25;
            body.Add(Card(title, Text(L.Date(note.Date), 13, Muted), description));
        }
        PageBody = Scroll(body);
    }
}
