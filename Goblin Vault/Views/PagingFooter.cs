using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class PagingFooter : Grid
{
    private readonly Button _previous;
    private readonly Button _next;
    private readonly Label _range = Text("", 14, Muted);

    public event Action<int>? PageRequested;

    public PagingFooter()
    {
        ColumnSpacing = 12;
        ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)];
        _range.HorizontalTextAlignment = TextAlignment.Center;
        _range.VerticalOptions = LayoutOptions.Center;
        _previous = Arrow(AppIcons.Previous, "Previous page", -1);
        _next = Arrow(AppIcons.Next, "Next page", 1);
        this.Add(_previous); this.Add(_range, 1); this.Add(_next, 2);

        Button Arrow(string glyph, string name, int step)
        {
            var label = L.T(name);
            var button = new Button { ImageSource = AppIcons.Source(glyph, Green), WidthRequest = 48, HeightRequest = 48,
                Padding = 10, CornerRadius = 10, BackgroundColor = Sage };
            SemanticProperties.SetDescription(button, label);
            ToolTipProperties.SetText(button, label);
            button.Clicked += (_, _) => PageRequested?.Invoke(step);
            return button;
        }
    }

    public void UpdateRange(int start, int count, int total)
    {
        _previous.IsEnabled = start > 0;
        _next.IsEnabled = start + count < total;
        IsVisible = _previous.IsEnabled || _next.IsEnabled;
        _range.Text = IsVisible ? L.F($"{start + 1}–{start + count} of {total}") : "";
    }
}
