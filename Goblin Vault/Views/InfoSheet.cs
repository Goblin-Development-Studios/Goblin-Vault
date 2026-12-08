using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

internal static class InfoSheet
{
    internal static Button Trigger(string subject, string explanation, Color color, string? id = null)
    {
        var button = new Button { ImageSource = AppIcons.Source(AppIcons.Info, color, 17),
            AutomationId = id, Padding = 10, WidthRequest = 44, HeightRequest = 44,
            MinimumHeightRequest = 44, MinimumWidthRequest = 44, BackgroundColor = Colors.Transparent };
        var description = L.F($"About {subject}");
        SemanticProperties.SetDescription(button, description);
        ToolTipProperties.SetText(button, description);
        button.Clicked += async (_, _) => {
            if (!button.IsEnabled) return;
            Element? owner = button.Parent;
            while (owner != null && owner is not Page) owner = owner.Parent;
            if (owner is not Page page) return;
            button.IsEnabled = false;
            try { await page.DisplayAlertAsync(subject, explanation, L.T("Got it")); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }
}
