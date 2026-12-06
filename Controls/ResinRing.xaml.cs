using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace ReskyGenshinWidget.Controls;

/// <summary>270° 原粹树脂圆环，按百分比绘制，缺口朝下。</summary>
public sealed partial class ResinRing : UserControl
{
    private static readonly Brush DefaultTrackBrush = new SolidColorBrush(Color.FromArgb(255, 32, 45, 70));
    private static readonly Brush DefaultProgressBrush = new SolidColorBrush(Color.FromArgb(255, 116, 214, 255));

    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(double), typeof(ResinRing),
        new PropertyMetadata(0d, OnVisualChanged));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ResinRing),
        new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty ProgressBrushProperty = DependencyProperty.Register(
        nameof(ProgressBrush), typeof(Brush), typeof(ResinRing),
        new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty GlowBrushProperty = DependencyProperty.Register(
        nameof(GlowBrush), typeof(Brush), typeof(ResinRing),
        new PropertyMetadata(null, OnVisualChanged));

    public ResinRing()
    {
        InitializeComponent();
        Loaded += (_, _) => Rebuild();
        SizeChanged += (_, _) => Rebuild();
    }

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? ProgressBrush
    {
        get => (Brush?)GetValue(ProgressBrushProperty);
        set => SetValue(ProgressBrushProperty, value);
    }

    public Brush? GlowBrush
    {
        get => (Brush?)GetValue(GlowBrushProperty);
        set => SetValue(GlowBrushProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ResinRing)d).Rebuild();

    private void Rebuild()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (!double.IsFinite(width) || !double.IsFinite(height))
        {
            return;
        }

        var size = Math.Min(width, height);
        if (size < 16)
        {
            return;
        }

        var thickness = Math.Min(Math.Max(7, size * 0.072), size * 0.25);
        var center = new Point(size / 2, size / 2);
        var radius = Math.Max(1, size / 2 - thickness);

        TrackPath.Stroke = TrackBrush ?? DefaultTrackBrush;
        TrackPath.StrokeThickness = thickness;
        TrackPath.Data = BuildArc(center, radius, 135, 270);

        var progressBrush = ProgressBrush ?? DefaultProgressBrush;
        ProgressPath.Stroke = progressBrush;
        ProgressPath.StrokeThickness = thickness;

        GlowPath.Stroke = GlowBrush ?? progressBrush;
        GlowPath.StrokeThickness = thickness * 2.1;

        var percent = double.IsFinite(Percent) ? Math.Clamp(Percent, 0d, 1d) : 0d;
        var sweep = percent * 270d;
        if (sweep < 0.5)
        {
            ProgressPath.Data = null;
            GlowPath.Data = null;
            return;
        }

        ProgressPath.Data = BuildArc(center, radius, 135, sweep);
        GlowPath.Data = BuildArc(center, radius, 135, sweep);
    }

    private static PathGeometry BuildArc(Point center, double radius, double startAngle, double sweepAngle)
    {
        var startRadians = startAngle * Math.PI / 180d;
        var endRadians = (startAngle + sweepAngle) * Math.PI / 180d;
        var start = new Point(
            center.X + radius * Math.Cos(startRadians),
            center.Y + radius * Math.Sin(startRadians));
        var end = new Point(
            center.X + radius * Math.Cos(endRadians),
            center.Y + radius * Math.Sin(endRadians));

        var figure = new PathFigure
        {
            StartPoint = start,
            IsClosed = false,
            IsFilled = false,
        };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = sweepAngle > 180d,
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}
