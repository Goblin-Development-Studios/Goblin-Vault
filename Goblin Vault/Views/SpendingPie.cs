using Goblin_Vault.Services;
using static Goblin_Vault.Views.FinanceUi;

namespace Goblin_Vault.Views;

internal sealed record PieEntry(string Name, decimal Amount, Func<Task>? Open = null, string? Subtitle = null, Color? Tint = null, bool Shared = false);

internal sealed class SpendingPie : IDrawable
{
    private static readonly Color[] Palette = new[] { "#17634C", "#D39143", "#567FAD", "#AD6483", "#797C42", "#7E9C98" }.Select(Color.FromArgb).ToArray();
    private readonly double[] ends;
    private readonly Color[] colors;
    private int? highlighted;

    private SpendingPie(IReadOnlyList<PieEntry> entries)
    {
        var total = entries.Sum(e => Math.Max(0, e.Amount));
        decimal cumulative = 0;
        colors = entries.Select((entry, index) => entry.Tint ?? SliceColor(index)).ToArray();
        ends = entries.Select(e => {
            cumulative += Math.Max(0, e.Amount);
            return total == 0 ? 0 : Math.Tau * (double)(cumulative / total);
        }).ToArray();
    }

    public static View Chart(ContentPage owner, Func<IEnumerable<ProductPurchase>> purchases, bool shops, string period)
    {
        string Key(ProductPurchase p) => shops ? p.Expense.Merchant : p.CategoryKey;
        var entries = purchases().GroupBy(Key, StringComparer.CurrentCultureIgnoreCase).Select(group => {
            var name = shops ? group.Key : group.First().CategoryName;
            if (string.IsNullOrWhiteSpace(name)) name = L.T("Unknown shop");
            var key = group.Key;
            return new PieEntry(name, group.Sum(p => p.Amount), () => ProductSpendingPage.ShowPurchases(owner, name, period,
                () => purchases().Where(p => StringComparer.CurrentCultureIgnoreCase.Equals(Key(p), key))));
        }).OrderByDescending(e => e.Amount).ThenBy(e => e.Name).ToArray();
        return ChartAmounts(entries, shops ? L.T("By shop") : L.T("By category"), L.T("No spending matches these filters."));
    }

    public static View ChartAmounts(IReadOnlyList<PieEntry> entries, string title, string emptyText, bool showTotal = true, string? note = null)
    {
        var body = Stack(Text(title, 19, bold: true));
        if (showTotal) body.Add(Text(L.Money(entries.Sum(e => e.Amount)), 26, Green, true));
        var interactive = entries.Any(e => e.Open != null);
        var hasSlices = entries.Any(e => e.Amount > 0);
        if (!hasSlices) body.Add(Text(emptyText, 14, Muted));
        if (entries.Count == 0 || (!interactive && !hasSlices)) return Card(body);

        var positive = entries.Sum(e => Math.Max(0, e.Amount));
        var drawable = new SpendingPie(entries);
        var plot = new GraphicsView { Drawable = drawable, HeightRequest = 172 };
        var rows = new Dictionary<int, Grid>();
        void Highlight(int? index)
        {
            if (drawable.highlighted == index) return;
            drawable.highlighted = index;
            foreach (var (i, row) in rows)
                row.BackgroundColor = index == i ? drawable.colors[i].WithAlpha(.14f) : Colors.Transparent;
            plot.Invalidate();
        }
        bool opening = false;
        async Task Open(int index)
        {
            Highlight(index);
            if (opening || entries[index].Open is not { } action) return;
            opening = true;
            try { await action(); }
            catch (Exception ex) { if (Shell.Current is { } shell) await shell.DisplayAlertAsync(L.T("Could not complete this"), ex.Message, L.T("OK")); }
            finally { opening = false; }
        }
        var legend = Stack();
        legend.Spacing = interactive ? 1 : 8;
        legend.VerticalOptions = LayoutOptions.Center;
        const int preview = 6;
        var extra = Stack();
        extra.Spacing = legend.Spacing;
        bool collapsed = interactive && entries.Count > preview;
        void AddRow(int index, VerticalStackLayout parent)
        {
            var entry = entries[index];
            var row = new Grid { ColumnDefinitions = { new(14), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8,
                MinimumHeightRequest = 44, Padding = new Thickness(4, 0), InputTransparent = true };
            rows[index] = row;
            if (entry.Amount > 0)
                row.Add(new BoxView { Color = drawable.colors[index], HeightRequest = 10, WidthRequest = 10, CornerRadius = 5, VerticalOptions = LayoutOptions.Center });
            var name = Stack(AccountPresentation.WithGroup(Text(entry.Name),drawable.colors[index],entry.Shared,$"pie-entry-{index}-group"));
            name.Spacing = 0; name.VerticalOptions = LayoutOptions.Center;
            var subtitle = entry.Subtitle != entry.Name ? entry.Subtitle : null;
            if (entry.Amount > 0 && entries.Count > 1)
            {
                var share = entry.Amount / positive;
                var percent = share < .001m ? "<" + .001m.ToString("P1", L.NumberCulture) : share.ToString("P1", L.NumberCulture);
                subtitle = subtitle == null ? percent : $"{subtitle} · {percent}";
            }
            if (subtitle != null) name.Add(Text(subtitle, 12, Muted));
            row.Add(name, 1);
            var amount = Text(L.Money(entry.Amount), 14, entry.Amount < 0 ? Colors.DarkRed : Ink, true);
            amount.VerticalOptions = LayoutOptions.Center;
            row.Add(amount, 2);
            if (entry.Open != null)
            {
                row.ColumnDefinitions.Add(new(16));
                row.Add(new Image { Source = AppIcons.Source(AppIcons.Next, Muted, 14), WidthRequest = 14, HeightRequest = 14 }, 3);
            }
            var button = Button("", () => Open(index));
            button.Focused += (_, _) => Highlight(index);
            button.Unfocused += (_, _) => { if (drawable.highlighted == index) Highlight(null); };
            button.Pressed += (_, _) => Highlight(index);
            button.BackgroundColor = Colors.Transparent; button.BorderWidth = 0; button.MinimumHeightRequest = 44;
            button.AutomationId = $"pie-entry-{index}";
            SemanticProperties.SetDescription(button, string.Join(" · ", new[] { entry.Name, entry.Shared ? L.T("Shared account") : null, subtitle, amount.Text }.Where(s => !string.IsNullOrEmpty(s))));
            AutomationProperties.SetExcludedWithChildren(row, true);
            parent.Add(new Grid { Children = { button, row } });
        }
        for (int i = 0; i < (collapsed ? preview : entries.Count); i++) AddRow(i, legend);
        if (collapsed)
        {
            extra.IsVisible = false;
            legend.Add(extra);
            string more = L.F($"Show all ({entries.Count})");
            var toggle = Button(more);
            toggle.Clicked += (_, _) => {
                if (extra.Count == 0)
                    for (int i = preview; i < entries.Count; i++) AddRow(i, extra);
                extra.IsVisible = !extra.IsVisible;
                toggle.Text = extra.IsVisible ? L.T("Show fewer") : more;
            };
            legend.Add(toggle);
        }
        if (hasSlices)
        {
            int? Slice(TouchEventArgs e) => e.Touches is { Length: > 0 } points
                ? drawable.SliceAt(new Point(points[0].X, points[0].Y), plot.Width, plot.Height) : null;
            int? pressed = null;
            plot.StartHoverInteraction += (_, e) => Highlight(Slice(e));
            plot.MoveHoverInteraction += (_, e) => Highlight(Slice(e));
            plot.EndHoverInteraction += (_, _) => Highlight(null);
            plot.StartInteraction += (_, e) => { pressed = Slice(e); Highlight(pressed); };
            plot.DragInteraction += (_, e) => { if (Slice(e) != pressed) { pressed = null; Highlight(null); } };
            plot.CancelInteraction += (_, _) => { pressed = null; Highlight(null); };
            plot.EndInteraction += async (_, e) => {
                var index = pressed;
                pressed = null;
                if (index is int hit && e.IsInsideBounds && Slice(e) == hit) await Open(hit);
                else Highlight(null);
            };
            body.Add(Columns(230, plot, legend));
        }
        else body.Add(legend);
        if (note != null) body.Add(Text(note, 13, Muted));
        return Card(body);
    }

    private static Color SliceColor(int index) => index < Palette.Length ? Palette[index] :
        Color.FromHsla((float)((index * .381966) % 1), .48f, .42f);

    private static double Radius(double width, double height) => Math.Min(width, height) / 2 - 7;

    internal int? SliceAt(Point point, double width, double height)
    {
        var x = point.X - width / 2;
        var y = point.Y - height / 2;
        var radius = Radius(width, height);
        if (radius <= 0 || x * x + y * y > radius * radius) return null;
        var angle = Math.Atan2(x, -y);
        if (angle < 0) angle += Math.Tau;
        var index = Array.FindIndex(ends, end => angle < end);
        return index >= 0 ? index : null;
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        var radius = Radius(bounds.Width, bounds.Height);
        if (radius <= 0) return;
        double start = 0;
        for (var i = 0; i < ends.Length; i++) {
            var end = ends[i];
            var angle = end - start;
            if (angle <= 0) continue;
            var steps = Math.Max(1, (int)Math.Ceiling(angle * 40));
            using var path = new PathF(); path.MoveTo(bounds.Center.X, bounds.Center.Y);
            for (var step = 0; step <= steps; step++) {
                var a = start + angle * step / steps;
                path.LineTo(bounds.Center.X + (float)(radius * Math.Sin(a)), bounds.Center.Y - (float)(radius * Math.Cos(a)));
            }
            path.Close();
            canvas.SaveState();
            if (highlighted == i) {
                var middle = start + angle / 2;
                canvas.Translate((float)Math.Sin(middle) * 4, -(float)Math.Cos(middle) * 4);
            }
            canvas.FillColor = highlighted is null || highlighted == i ? colors[i] : colors[i].WithAlpha(.56f);
            canvas.FillPath(path);
            if (angle > .04 && angle < Math.Tau && highlighted != i)
            {
                canvas.StrokeColor = Colors.White;
                canvas.StrokeSize = 1.25f;
                canvas.DrawPath(path);
            }
            if (highlighted == i) { canvas.StrokeColor = Ink; canvas.StrokeSize = 2; canvas.DrawPath(path); }
            canvas.RestoreState();
            start = end;
        }
    }
}
