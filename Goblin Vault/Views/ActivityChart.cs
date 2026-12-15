using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal static class ActivityChart
{
    internal static string Signed(decimal value) => (value > 0 ? "+" : "") + L.Money(value);

    internal static View Home((DateOnly Date, decimal Left)[] points) =>
        Line(points, points[0].Date, points[^1].Date, remaining: true, compact: true);

    internal static View Remaining(SpendingPeriod period, Lazy<(DateOnly Date, decimal Left)[]> spending)
    {
        if (period.AwaitingFirstSalary)
            return BalanceCard(Text(L.T("Confirm your first salary deposit on Home to start this period."), 18, Colors.White, true));
        var points = spending.Value;
        return Build(points, period.Start, points[^1].Date, L.F($"Left until {L.Date(period.End)}"),
            L.T("This is the same spending money as on Home. The line uses your current plan for the whole period, then adds income and subtracts everyday purchases on their dates. Reserved bills count once."), true);
    }

    internal static View Filtered(ActivityMatch[] matches, ActivityFilter filter)
    {
        var daily = ActivityLedger.DailyChanges(matches);
        return Build(daily, filter.From ?? daily.FirstOrDefault().Date, filter.Until ?? daily.LastOrDefault().Date,
            L.T("Net cash flow"), L.T("The line starts at zero and adds each day’s cash movements for the matching transactions. Transfers between your accounts cancel out in All accounts. Product filters show the full matching purchase."), false, filter.Account);
    }

    private static View Build((DateOnly Date, decimal Value)[] daily, DateOnly start, DateOnly end, string caption, string help, bool remaining, Guid? account = null)
    {
        var title = Info(Text(caption, 16, Brass, true), help, "activity-chart-info");
        var header = IncomeVisibility.WithEye(title, "activity-privacy", Brass);
        View Summary(params View[] fields) => account == null ? BalanceCard(fields)
            : AccountPresentation.Balance(AccountPresentation.Look(PersonalFinances.Instance.Profile,account),fields);
        if (daily.Length == 0) return Summary(header, Text(L.T("No cash movements"), 18, Colors.White));
        var total = Text(remaining ? L.Money(daily[^1].Value) : Signed(daily[^1].Value), 34, Colors.White, true);
        total.AutomationId = "activity-total";
        IncomeVisibility.Protect(total);
        return Summary(header, total, Line(daily, start, end, remaining));
    }

    private static View Line((DateOnly Date, decimal Value)[] daily, DateOnly start, DateOnly end, bool remaining, bool compact = false)
    {
        string Format(decimal amount) => remaining ? L.Money(amount) : Signed(amount);
        var plot = new Plot(daily, start, end, remaining);
        var canvas = new GraphicsView { HeightRequest = compact ? 80 : 130, Drawable = plot, AutomationId = compact ? "home-chart" : "activity-chart" };
        var dates = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        dates.Add(Text(L.Date(start), 12, Colors.White));
        if (end != start) dates.Add(Text(L.Date(end), 12, Colors.White), 1);
        var selected = Text("", 13, Colors.White, true);
        selected.IsVisible = false;
        void Inspect(PointF point)
        {
            if (canvas.Width <= 0) return;
            var index = plot.Nearest(point.X, (float)canvas.Width);
            plot.Selected = index;
            selected.Text = $"{L.Date(daily[index].Date)} · {Format(daily[index].Value)}";
            selected.IsVisible = true;
            canvas.Invalidate();
        }
        canvas.StartInteraction += (_, e) => { if (e.Touches.Length > 0) Inspect(e.Touches[0]); };
        canvas.DragInteraction += (_, e) => { if (e.Touches.Length > 0) Inspect(e.Touches[0]); };
        var chart = Stack(canvas, dates, selected);
        chart.Spacing = 4;
        chart.SetBinding(VisualElement.IsVisibleProperty, IncomeVisibility.Choose(true, false));
        return chart;
    }

    private sealed class Plot((DateOnly Date, decimal Value)[] days, DateOnly start, DateOnly end, bool remaining) : IDrawable
    {
        internal int Selected = -1;
        private const float Inset = 6;
        private static float Width(float w) => Math.Max(1, w - 2 * Inset);
        private float Position(int i)
        {
            var offset = remaining ? 0 : 1;
            var span = end.DayNumber - start.DayNumber + offset;
            return span == 0 ? 1 : (float)(days[i].Date.DayNumber - start.DayNumber + offset) / span;
        }
        internal int Nearest(float x, float width)
        {
            var fraction = (x - Inset) / Width(width);
            if (remaining) return (int)Math.Round(Math.Clamp(fraction, 0, 1) * (days.Length - 1));
            return Enumerable.Range(0, days.Length).MinBy(i => Math.Abs(Position(i) - fraction));
        }

        public void Draw(ICanvas canvas, RectF bounds)
        {
            var initial = remaining ? days[0].Value : 0;
            var low = Math.Min(initial, days.Min(d => d.Value));
            var high = Math.Max(initial, days.Max(d => d.Value));
            var height = Math.Max(1, bounds.Height - 16);
            var width = Width(bounds.Width);
            float Y(decimal value) => 8 + height * (high == low ? .5f : (float)((high - value) / (high - low)));
            float X(int i) => Inset + width * Position(i);
            canvas.StrokeSize = 1;
            for (var i = 0; i <= 4; i++)
            {
                canvas.StrokeColor = Colors.White.WithAlpha(.10f);
                var y = 8 + i * height / 4;
                canvas.DrawLine(Inset, y, Inset + width, y);
            }
            canvas.StrokeColor = Colors.White.WithAlpha(.45f);
            if (low <= 0 && high >= 0) canvas.DrawLine(Inset, Y(0), Inset + width, Y(0));
            using var line = new PathF();
            line.MoveTo(Inset, Y(initial));
            for (var i = 0; i < days.Length; i++) line.LineTo(X(i), Y(days[i].Value));
            line.LineTo(Inset + width, Y(days[^1].Value));
            canvas.StrokeColor = Brass;
            canvas.StrokeSize = 2.5f;
            canvas.DrawPath(line);
            line.LineTo(Inset + width, height + 8); line.LineTo(Inset, height + 8); line.Close();
            canvas.FillColor = Brass.WithAlpha(.13f);
            canvas.FillPath(line);
            var mark = Selected < 0 ? days.Length - 1 : Selected;
            if (Selected >= 0)
            {
                canvas.StrokeSize = 1;
                canvas.DrawLine(X(mark), 6, X(mark), height + 10);
            }
            canvas.FillColor = Colors.White;
            canvas.FillCircle(X(mark), Y(days[mark].Value), 4);
        }
    }
}
