using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DirHealth.Desktop.Core;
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

    private DashboardViewModel?          _currentVm;
    private PropertyChangedEventHandler? _handler;
    private int                          _lastHistoryCount;
    private int                          _lastLastScore;
    private double                       _lastCanvasWidth;
    private double                       _lastCanvasHeight;

    public DashboardView()
    {
        InitializeComponent();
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
                };
                _currentVm.PropertyChanged += _handler;
            }
        };
    }

    private void TrendChart_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        if (DataContext is not DashboardViewModel vm) return;
        var history = vm.ScoreHistory;
        if (history.Count < 2) return;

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

        var points = new PointCollection();
        for (int i = 0; i < history.Count; i++)
        {
            double x = i * (w / (history.Count - 1));
            double y = h - (history[i].Score / 100.0 * h);
            points.Add(new Point(x, y));
        }

        var poly = new Polygon { Fill = FillBrush, Points = new PointCollection(points) };
        poly.Points.Insert(0, new Point(0, h));
        poly.Points.Add(new Point(w, h));
        TrendChart.Children.Add(poly);

        TrendChart.Children.Add(new Polyline
        {
            Stroke          = LineBrush,
            StrokeThickness = 2,
            Points          = points,
            StrokeLineJoin  = PenLineJoin.Round,
        });

        foreach (var pt in points)
        {
            var dot = new Ellipse { Width = 4, Height = 4, Fill = LineBrush };
            Canvas.SetLeft(dot, pt.X - 2);
            Canvas.SetTop(dot, pt.Y - 2);
            TrendChart.Children.Add(dot);
        }
    }
}
