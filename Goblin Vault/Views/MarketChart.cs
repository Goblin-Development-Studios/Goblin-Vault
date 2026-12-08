using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed class MarketChart : VerticalStackLayout
{
    private static readonly (int Days, string Key, string Label)[] Ranges = [
        (7, "1W", "7 days"), (30, "1M", "30 days"), (90, "3M", "90 days"),
        (180, "6M", "180 days"), (365, "1Y", "365 days")];
    private readonly Button[] periods;
    private readonly Button candles;
    private readonly Label change = Text("", 16, bold: true);
    private readonly Label selection = Text("", 13, Muted);
    private readonly Label empty = Text("", 15, Muted);
    private readonly GraphicsView plot = new() { HeightRequest = 208, AutomationId = "price-chart" };
    private readonly Label first = Text("", 12, Muted), last = Text("", 12, Muted);
    private ClosingPrice[] prices = [];
    private ClosingPrice[] visible = [];
    private string currency = "";
    private int days = 30;
    private bool showCandles;
    private bool loading;
    private static readonly Color Loss = Color.FromArgb("#A34243");

    internal MarketChart()
    {
        Spacing = 8;
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        var title = Text(L.T("Daily price history"), 17, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        header.Add(title);
        candles = Button("", () => { showCandles = !showCandles; Draw(); return Task.CompletedTask; });
        candles.AutomationId = "chart-style"; candles.WidthRequest = 44; candles.Padding = 8;
        header.Add(candles, 1); Add(header); Add(change);
        Add(plot); Add(empty);
        var dates = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        dates.Add(first); dates.Add(last, 1); Add(dates);
        var bar = new Grid { ColumnSpacing = 3 };
        periods = Ranges.Select((range, i) => {
            bar.ColumnDefinitions.Add(new(GridLength.Star));
            var button = Button(L.T(range.Key), () => { days = range.Days; Draw(); return Task.CompletedTask; });
            button.AutomationId = $"chart-range-{range.Days}";
            button.FontSize = 13; button.MinimumHeightRequest = 44; button.Padding = 2; button.CornerRadius = 20;
            button.BorderWidth = 0;
            bar.Add(button, i);
            return button;
        }).ToArray();
        Add(bar); Add(selection);
        plot.StartInteraction += (_, e) => { if (e.Touches.Length > 0) Inspect(e.Touches[0]); };
        plot.DragInteraction += (_, e) => { if (e.Touches.Length > 0) Inspect(e.Touches[0]); };
    }

    internal void Update(ClosingPrice[] points, string quoteCurrency, bool fetching)
    {
        prices = points; currency = quoteCurrency; loading = fetching;
        Draw();
    }

    private string Price(decimal price) => currency + " " + price.ToString("0.00########", L.NumberCulture);
    private void Draw()
    {
        var end = DateOnly.FromDateTime(DateTime.Today);
        visible = prices.Where(p => p.Date <= end && p.Date >= end.AddDays(1 - days)).ToArray();
        var hasSeries = visible.Length > 1;
        var canCandle = hasSeries && visible.All(p => p.HasCandle);
        var candleMode = showCandles && canCandle;
        candles.IsVisible = canCandle;
        candles.ImageSource = AppIcons.Source(candleMode ? AppIcons.PriceLine : AppIcons.Candles, Green);
        var action = L.T(candleMode ? "Show line chart" : "Show candlestick chart");
        SemanticProperties.SetDescription(candles, action); ToolTipProperties.SetText(candles, action);
        for (var i = 0; i < periods.Length; i++)
        {
            bool active = Ranges[i].Days == days;
            SemanticProperties.SetDescription(periods[i], L.T(Ranges[i].Label) + (active ? " · " + L.T("Selected") : ""));
            periods[i].BackgroundColor = active ? Pine : Sage;
            periods[i].TextColor = active ? Colors.White : Ink;
        }
        plot.IsVisible = change.IsVisible = first.IsVisible = last.IsVisible = hasSeries;
        empty.IsVisible = !hasSeries;
        selection.IsVisible = false;
        if (!hasSeries)
        {
            empty.Text = L.T(loading ? "Loading price history…" : "No price history available for this range.");
            return;
        }
        var delta = visible[^1].Price - visible[0].Price;
        var sign = delta > 0 ? "+" : "";
        var pct = visible[0].Price > 0 ? " (" + sign + (delta / visible[0].Price).ToString("P2", L.NumberCulture) + ")" : "";
        change.Text = sign + Price(delta) + pct;
        change.TextColor = delta < 0 ? Loss : Green;
        first.Text = L.Date(visible[0].Date); last.Text = L.Date(visible[^1].Date);
        SemanticProperties.SetDescription(plot, $"{first.Text} · {Price(visible[0].Price)} — {last.Text} · {Price(visible[^1].Price)}");
        plot.Drawable = new Plot(visible, candleMode, change.TextColor, currency);
        plot.Invalidate();
    }

    private void Inspect(PointF point)
    {
        if (visible.Length < 2 || plot.Width < 1 || plot.Drawable is not Plot drawing) return;
        var ratio = Math.Clamp((point.X - Plot.Left) / Math.Max(1, plot.Width - Plot.Left - Plot.Right), 0, 1);
        var i = (int)Math.Round(ratio * (visible.Length - 1));
        var p = visible[i]; drawing.Selected = i; plot.Invalidate();
        selection.Text = drawing.Candles
            ? L.F($"{L.Date(p.Date)} · Open {Price(p.Open!.Value)} · High {Price(p.High!.Value)} · Low {Price(p.Low!.Value)} · Close {Price(p.Price)}")
            : $"{L.Date(p.Date)} · {Price(p.Price)}";
        selection.IsVisible = true;
    }

    private sealed class Plot(ClosingPrice[] points, bool candles, Color color, string currency) : IDrawable
    {
        internal const float Left = 6, Right = 68;
        internal bool Candles => candles;
        internal int Selected = -1;

        public void Draw(ICanvas canvas, RectF bounds)
        {
            var width = Math.Max(1, bounds.Width - Left - Right);
            var height = Math.Max(1, bounds.Height - 24);
            var min = points.Min(p => candles ? p.Low!.Value : p.Price);
            var max = points.Max(p => candles ? p.High!.Value : p.Price);
            var span = max - min;
            var pad = span > 0 ? span * .08m : Math.Max(.000001m, Math.Abs(max) * .005m);
            decimal floor = min - pad, ceiling = max + pad;
            float Y(decimal p) => 10 + height * (float)((ceiling - p) / (ceiling - floor));
            float X(int i) => Left + width * i / (points.Length - 1);
            canvas.FontSize = 11; canvas.FontColor = Muted;
            for (int j = 0; j < 3; j++)
            {
                var tick = max - span * j / 2;
                if (span == 0 && j != 1) continue;
                var y = Y(tick);
                canvas.StrokeColor = Line; canvas.StrokeSize = 1;
                canvas.DrawLine(Left, y, Left + width, y);
                var tickFormat = max is > 0 and < .0001m ? "0.#########" : span is > 0 and < .1m ? "0.00####" : "0.##";
                canvas.DrawString(tick.ToString(tickFormat, L.NumberCulture), Left + width + 3, y - 9, Right - 6, 18,
                    HorizontalAlignment.Right, VerticalAlignment.Center);
            }
            if (candles)
            {
                float body = Math.Clamp(.68f * width / points.Length, 1, 11);
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i]; var x = X(i); float open = Y(p.Open!.Value), close = Y(p.Price);
                    var tint = p.Price < p.Open ? Loss : Green;
                    canvas.StrokeColor = canvas.FillColor = tint; canvas.StrokeSize = 1;
                    canvas.DrawLine(x, Y(p.High!.Value), x, Y(p.Low!.Value));
                    canvas.FillRectangle(x - body / 2, Math.Min(open, close), body, Math.Max(1, Math.Abs(open - close)));
                }
            }
            else
            {
                using var path = new PathF();
                path.MoveTo(X(0), Y(points[0].Price));
                for (int i = 1; i < points.Length; i++) path.LineTo(X(i), Y(points[i].Price));
                canvas.StrokeColor = color; canvas.StrokeSize = 2.6f; canvas.DrawPath(path);
                path.LineTo(X(points.Length - 1), 10 + height); path.LineTo(X(0), 10 + height); path.Close();
                canvas.FillColor = color.WithAlpha(.09f); canvas.FillPath(path);
            }
            var mark = Selected >= 0 ? Selected : points.Length - 1;
            if (Selected >= 0)
            {
                canvas.StrokeColor = Muted; canvas.StrokeSize = 1;
                canvas.DrawLine(X(mark), 8, X(mark), 12 + height);
            }
            if (!candles || Selected >= 0) { canvas.FillColor = color; canvas.FillCircle(X(mark), Y(points[mark].Price), 3.5f); }
            canvas.DrawString(currency, Left + width + 3, 0, Right - 6, 12, HorizontalAlignment.Right, VerticalAlignment.Center);
        }
    }
}
