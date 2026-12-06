using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using DirHealth.Desktop.Core;
using DirHealth.Desktop.Core.Storage;
using DirHealth.Desktop.ViewModels;

namespace DirHealth.Desktop.Views.Dashboard;

public partial class DashboardView : UserControl
{
    // Brand accent from BrandPalette — the same blue as the score trend in the PDF report
    private static readonly SolidColorBrush FillBrush = new(Color.FromArgb(30, BrandPalette.AccentRgb.R, BrandPalette.AccentRgb.G, BrandPalette.AccentRgb.B));
    private static readonly SolidColorBrush LineBrush = new(BrandPalette.AccentColor);

    static DashboardView()
    {
        FillBrush.Freeze();
        LineBrush.Freeze();
    }

    /// <summary>Width of the y-axis labels left of the plot.</summary>
    internal const double AxisWidth = 24;
    /// <summary>Room above the plot for the label of the last value.</summary>
    internal const double TopPad = 14;
    internal const string BreakToolTip = "New score formula — scores before and after this line are not comparable";

    private DashboardViewModel?          _currentVm;
    private PropertyChangedEventHandler? _handler;
    private int                          _lastHistoryCount;
    private int                          _lastLastScore;
    private double                       _lastCanvasWidth;
    private double                       _lastCanvasHeight;

    /// <summary>
    /// Polish P1 (design re-review K2 rest): below this width of the tile row the four severity tiles
    /// go 2 × 2 — in one row each tile would be ~95 px and cut "CRITICAL" to "CRITI…". 1100×700 and
    /// 1093×574 keep one row; the 960 px window minimum gets two.
    /// </summary>
    internal const double SeverityTwoByTwoBelowWidth = 480;

    public DashboardView()
    {
        InitializeComponent();
        Loaded += (_, _) => DrawRing();
        SeverityTiles.SizeChanged += (_, _) => ApplySeverityColumns();   // handler on our own element, no leak
        DataContextChanged += (_, _) =>
        {
            if (_currentVm != null && _handler != null)
                _currentVm.PropertyChanged -= _handler;

            _currentVm        = DataContext as DashboardViewModel;
            _lastHistoryCount = 0;
            _lastLastScore    = 0;
            _lastCanvasWidth  = 0;
            _lastCanvasHeight = 0;
            if (_currentVm != null)
            {
                _handler = (_, e) =>
                {
                    if (e.PropertyName == nameof(DashboardViewModel.ScoreHistory))
                        DrawChart();
                    else if (e.PropertyName == nameof(DashboardViewModel.ScoreFraction))
                        DrawRing();
                };
                _currentVm.PropertyChanged += _handler;
            }
            DrawRing();
            DrawChart();
        };
    }

    private void ApplySeverityColumns()
    {
        var panel = Descendants(SeverityTiles).OfType<UniformGrid>().FirstOrDefault();
        if (panel is null) return;
        var columns = SeverityTiles.ActualWidth > 0 && SeverityTiles.ActualWidth < SeverityTwoByTwoBelowWidth ? 2 : 4;
        if (panel.Columns == columns) return;
        panel.Columns = columns;
        panel.Rows    = 4 / columns;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    // ── score ring (H7) ───────────────────────────────────────────────────────

    private void DrawRing()
    {
        var fraction = (DataContext as DashboardViewModel)?.ScoreFraction ?? 0;
        ScoreArc.Data = RingArc(fraction, ScoreRing.Width, ScoreArc.StrokeThickness);
    }

    /// <summary>Arc of the score ring: starts at 12 o'clock and runs clockwise over <paramref name="fraction"/>
    /// of the circle; centred on the stroke of a ring of the given outer size.</summary>
    internal static Geometry RingArc(double fraction, double size, double thickness)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        double c = size / 2, r = (size - thickness) / 2;
        if (fraction <= 0) return Geometry.Empty;
        if (fraction >= 1) return new EllipseGeometry(new Point(c, c), r, r);
        double a   = fraction * 2 * Math.PI;
        var start  = new Point(c, c - r);
        var end    = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(figure);
        return g;
    }

    // ── score trend (H7, N10) ─────────────────────────────────────────────────

    /// <summary>Where the trend goes: y range on the data (not 0–100, so a change of a few points is
    /// visible), the points per formula segment (a formula change starts a new segment, ADR 0002) and
    /// the x positions of those breaks.</summary>
    internal sealed record TrendLayout(int Min, int Max, IReadOnlyList<IReadOnlyList<Point>> Segments,
                                       IReadOnlyList<double> Breaks, IReadOnlyList<Point> Points);

    /// <summary>Y axis: data range ± 5, on multiples of 5, inside 0–100, at least 10 points tall.</summary>
    internal static (int Min, int Max) AxisRange(IEnumerable<int> scores)
    {
        var list = scores.ToList();
        if (list.Count == 0) return (0, 100);
        int lo = Math.Max(0,   (int)Math.Floor((list.Min() - 5) / 5.0) * 5);
        int hi = Math.Min(100, (int)Math.Ceiling((list.Max() + 5) / 5.0) * 5);
        if (hi - lo < 10) { hi = Math.Min(100, lo + 10); lo = hi - 10; }
        return (lo, hi);
    }

    internal static TrendLayout LayoutTrend(IReadOnlyList<ScoreEntry> history, double w, double h)
    {
        var (lo, hi) = AxisRange(history.Select(e => e.Score));
        double left = AxisWidth, right = w - 4, top = TopPad, bottom = h - 2;
        double X(int i) => history.Count == 1 ? (left + right) / 2 : left + i * (right - left) / (history.Count - 1);
        double Y(int s) => bottom - (s - lo) / (double)(hi - lo) * (bottom - top);

        var points   = history.Select((e, i) => new Point(X(i), Y(e.Score))).ToList();
        var segments = new List<IReadOnlyList<Point>>();
        var breaks   = new List<double>();
        var current  = new List<Point>();
        for (int i = 0; i < history.Count; i++)
        {
            if (i > 0 && history[i].FormulaVersion != history[i - 1].FormulaVersion)
            {
                segments.Add(current);
                current = [];
                breaks.Add((points[i - 1].X + points[i].X) / 2);
            }
            current.Add(points[i]);
        }
        if (current.Count > 0) segments.Add(current);
        return new TrendLayout(lo, hi, segments, breaks, points);
    }

    private void TrendChart_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        if (DataContext is not DashboardViewModel vm) return;
        var history = vm.ScoreHistory;
        if (history.Count < 1) return;

        double w = TrendChart.ActualWidth;
        double h = TrendChart.ActualHeight;
        if (w <= 0 || h <= 0) return;

        int lastScore = history[^1].Score;
        if (history.Count == _lastHistoryCount && lastScore == _lastLastScore && w == _lastCanvasWidth && h == _lastCanvasHeight && TrendChart.Children.Count > 0) return;
        _lastHistoryCount = history.Count;
        _lastLastScore    = lastScore;
        _lastCanvasWidth  = w;
        _lastCanvasHeight = h;

        TrendChart.Children.Clear();
        var layout = LayoutTrend(history, w, h);
        double top = TopPad, bottom = h - 2;

        // axis: top and bottom value with a faint grid line each
        foreach (var (value, y) in new[] { (layout.Max, top), (layout.Min, bottom) })
        {
            var grid = new Line { X1 = AxisWidth, X2 = w, Y1 = y, Y2 = y, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 3 } };
            grid.SetResourceReference(Shape.StrokeProperty, "BorderBrush");
            TrendChart.Children.Add(grid);
            var label = Caption(value.ToString(CultureInfo.InvariantCulture), "TextMutedBrush");
            label.Width = AxisWidth - 4;
            label.TextAlignment = TextAlignment.Right;
            Place(label, 0, y - 8);
        }

        foreach (var x in layout.Breaks)
        {
            var mark = new Line { X1 = x, X2 = x, Y1 = top, Y2 = bottom, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, ToolTip = BreakToolTip };
            mark.SetResourceReference(Shape.StrokeProperty, "TextMutedBrush");
            TrendChart.Children.Add(mark);
        }

        foreach (var seg in layout.Segments)
        {
            if (seg.Count < 2) continue;
            var area = new Polygon { Fill = FillBrush, Points = new PointCollection(seg) };
            area.Points.Insert(0, new Point(seg[0].X, bottom));
            area.Points.Add(new Point(seg[^1].X, bottom));
            TrendChart.Children.Add(area);
            TrendChart.Children.Add(new Polyline
            {
                Stroke = LineBrush, StrokeThickness = 2, Points = new PointCollection(seg), StrokeLineJoin = PenLineJoin.Round,
            });
        }

        // hover per point: date and value (larger transparent hit area around the dot)
        for (int i = 0; i < layout.Points.Count; i++)
        {
            var pt  = layout.Points[i];
            var tip = $"{history[i].Timestamp.ToLocalTime():yyyy-MM-dd}: {history[i].Score}";
            var dot = new Ellipse { Width = 5, Height = 5, Fill = LineBrush, IsHitTestVisible = false };
            Canvas.SetLeft(dot, pt.X - 2.5);
            Canvas.SetTop(dot, pt.Y - 2.5);
            TrendChart.Children.Add(dot);
            var hit = new Ellipse { Width = 14, Height = 14, Fill = Brushes.Transparent, ToolTip = tip };
            Canvas.SetLeft(hit, pt.X - 7);
            Canvas.SetTop(hit, pt.Y - 7);
            TrendChart.Children.Add(hit);
        }

        // the latest value, labelled above its point (kept inside the canvas)
        var last  = layout.Points[^1];
        var lastLabel = Caption(history[^1].Score.ToString(CultureInfo.InvariantCulture), "TextPrimaryBrush");
        lastLabel.FontWeight = FontWeights.SemiBold;
        lastLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Place(lastLabel, Math.Clamp(last.X - lastLabel.DesiredSize.Width / 2, AxisWidth, w - lastLabel.DesiredSize.Width),
                     Math.Max(0, last.Y - lastLabel.DesiredSize.Height - 2));

        TrendFrom.Text = history[0].Timestamp.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        TrendTo.Text   = history.Count > 1 ? history[^1].Timestamp.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        TrendFrom.Margin = new Thickness(AxisWidth, 0, 0, 0);
    }

    private TextBlock Caption(string text, string brushKey)
    {
        var t = new TextBlock { Text = text, FontSize = (double)FindResource("FontSizeOverline") };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    private void Place(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        TrendChart.Children.Add(e);
    }
}
