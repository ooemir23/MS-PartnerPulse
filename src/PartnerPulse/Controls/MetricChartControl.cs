using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PartnerPulse.Models;

namespace PartnerPulse.Controls;

public enum MetricChartMode
{
    Area,
    Bar
}

/// <summary>
/// Interactive DPI-aware area/bar chart with smooth gradient fill and hover crosshair.
/// </summary>
public sealed class MetricChartControl : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items),
        typeof(IReadOnlyList<DailyMetricPoint>),
        typeof(MetricChartControl),
        new FrameworkPropertyMetadata(Array.Empty<DailyMetricPoint>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ChartModeProperty = DependencyProperty.Register(
        nameof(ChartMode),
        typeof(MetricChartMode),
        typeof(MetricChartControl),
        new FrameworkPropertyMetadata(MetricChartMode.Area, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentColorProperty = DependencyProperty.Register(
        nameof(AccentColor),
        typeof(Color),
        typeof(MetricChartControl),
        new FrameworkPropertyMetadata(Color.FromRgb(0x3B, 0x82, 0xF6), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText),
        typeof(string),
        typeof(MetricChartControl),
        new FrameworkPropertyMetadata("No data available.", FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly List<(Rect HitRect, Point Anchor, DailyMetricPoint Point)> _hitAreas = new();
    private int _hoveredIndex = -1;

    public MetricChartControl()
    {
        ToolTipService.SetInitialShowDelay(this, 40);
        MouseMove += OnMouseMove;
        MouseLeave += (_, _) =>
        {
            if (_hoveredIndex != -1)
            {
                _hoveredIndex = -1;
                ToolTip = null;
                InvalidateVisual();
            }
        };
    }

    public IReadOnlyList<DailyMetricPoint> Items
    {
        get => (IReadOnlyList<DailyMetricPoint>)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public MetricChartMode ChartMode
    {
        get => (MetricChartMode)GetValue(ChartModeProperty);
        set => SetValue(ChartModeProperty, value);
    }

    public Color AccentColor
    {
        get => (Color)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _hitAreas.Clear();

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 80 || height < 80) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var mutedBrush = TryFindResource("TextMuted") as Brush ?? new SolidColorBrush(Color.FromRgb(0x71, 0x71, 0x7A));
        var gridBrush = TryFindResource("ChartGridBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 161, 161, 170));

        var items = Items;
        if (items == null || items.Count == 0)
        {
            var emptyFmt = new FormattedText(EmptyText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 13, mutedBrush, dpi);
            dc.DrawText(emptyFmt, new Point((width - emptyFmt.Width) / 2, (height - emptyFmt.Height) / 2));
            return;
        }

        const double leftPad = 38;
        const double rightPad = 14;
        const double topPad = 14;
        const double bottomPad = 26;

        var plotW = Math.Max(10, width - leftPad - rightPad);
        var plotH = Math.Max(10, height - topPad - bottomPad);
        var maxCount = Math.Max(1, items.Max(p => p.Count));

        var gridPen = new Pen(gridBrush, 1) { DashStyle = DashStyles.Dash };
        for (int g = 0; g <= 2; g++)
        {
            double y = topPad + plotH * (1.0 - g / 2.0);
            dc.DrawLine(gridPen, new Point(leftPad, y), new Point(leftPad + plotW, y));
            int tickVal = g == 0 ? 0 : (g == 1 ? (int)Math.Ceiling(maxCount / 2.0) : maxCount);
            var tickText = new FormattedText(tickVal.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, mutedBrush, dpi);
            dc.DrawText(tickText, new Point(Math.Max(0, leftPad - tickText.Width - 8), y - tickText.Height / 2));
        }

        var accent = AccentColor;
        var accentBrush = new SolidColorBrush(accent);
        double step = plotW / Math.Max(1, items.Count);

        if (ChartMode == MetricChartMode.Bar)
        {
            double barWidth = Math.Clamp(step * 0.62, 4, 26);
            for (int i = 0; i < items.Count; i++)
            {
                var pt = items[i];
                double ratio = pt.Count / (double)maxCount;
                double barH = pt.Count > 0 ? Math.Max(4, ratio * plotH) : 2;
                double x = leftPad + i * step + (step - barWidth) / 2.0;
                double y = topPad + plotH - barH;
                var fill = i == _hoveredIndex
                    ? new SolidColorBrush(Color.FromArgb(255, accent.R, accent.G, accent.B))
                    : (pt.Count > 0 ? new SolidColorBrush(Color.FromArgb(205, accent.R, accent.G, accent.B)) : gridBrush);
                dc.DrawRoundedRectangle(fill, null, new Rect(x, y, barWidth, barH), 3, 3);
                _hitAreas.Add((new Rect(leftPad + i * step, topPad, step, plotH), new Point(x + barWidth / 2, y), pt));
            }
        }
        else
        {
            var points = new List<Point>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                double x = items.Count == 1 ? leftPad + plotW / 2.0 : leftPad + (i / (double)(items.Count - 1)) * plotW;
                double y = topPad + plotH - (items[i].Count / (double)maxCount) * plotH;
                points.Add(new Point(x, y));
                double hitX = i == 0 ? leftPad : leftPad + (i - 0.5) * (plotW / Math.Max(1, items.Count - 1));
                double hitW = plotW / Math.Max(1, items.Count - 1);
                _hitAreas.Add((new Rect(hitX, topPad, hitW, plotH), new Point(x, y), items[i]));
            }

            if (points.Count >= 2)
            {
                var areaGeo = new StreamGeometry();
                using (var ctx = areaGeo.Open())
                {
                    ctx.BeginFigure(new Point(points[0].X, topPad + plotH), true, true);
                    ctx.LineTo(points[0], true, false);
                    for (int i = 1; i < points.Count; i++)
                    {
                        ctx.LineTo(points[i], true, true);
                    }
                    ctx.LineTo(new Point(points[^1].X, topPad + plotH), true, false);
                }
                areaGeo.Freeze();

                var areaGrad = new LinearGradientBrush(
                    Color.FromArgb(85, accent.R, accent.G, accent.B),
                    Color.FromArgb(4, accent.R, accent.G, accent.B),
                    new Point(0, 0),
                    new Point(0, 1));
                dc.DrawGeometry(areaGrad, null, areaGeo);

                var lineGeo = new StreamGeometry();
                using (var ctx = lineGeo.Open())
                {
                    ctx.BeginFigure(points[0], false, false);
                    for (int i = 1; i < points.Count; i++)
                    {
                        ctx.LineTo(points[i], true, true);
                    }
                }
                lineGeo.Freeze();
                dc.DrawGeometry(null, new Pen(accentBrush, 2.2) { LineJoin = PenLineJoin.Round }, lineGeo);
            }

            if (_hoveredIndex >= 0 && _hoveredIndex < points.Count)
            {
                var anchor = points[_hoveredIndex];
                var crossPen = new Pen(new SolidColorBrush(Color.FromArgb(120, accent.R, accent.G, accent.B)), 1) { DashStyle = DashStyles.Dot };
                dc.DrawLine(crossPen, new Point(anchor.X, topPad), new Point(anchor.X, topPad + plotH));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(65, accent.R, accent.G, accent.B)), null, anchor, 8, 8);
                dc.DrawEllipse(accentBrush, new Pen(Brushes.White, 1.5), anchor, 4, 4);
            }
        }

        var labelIndices = new[] { 0, items.Count / 2, items.Count - 1 }.Distinct().ToList();
        foreach (var idx in labelIndices)
        {
            double cx = items.Count == 1
                ? leftPad + plotW / 2.0
                : ChartMode == MetricChartMode.Bar
                    ? leftPad + idx * step + step / 2.0
                    : leftPad + (idx / (double)(items.Count - 1)) * plotW;

            var labelText = new FormattedText(items[idx].Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, mutedBrush, dpi);
            double x = Math.Clamp(cx - labelText.Width / 2.0, leftPad, Math.Max(leftPad, width - rightPad - labelText.Width));
            dc.DrawText(labelText, new Point(x, topPad + plotH + 7));
        }
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        for (int i = 0; i < _hitAreas.Count; i++)
        {
            if (_hitAreas[i].HitRect.Contains(pos))
            {
                if (_hoveredIndex != i)
                {
                    _hoveredIndex = i;
                    InvalidateVisual();
                }

                var p = _hitAreas[i].Point;
                ToolTip = p.RevenueUsd > 0
                    ? $"{p.Date:yyyy-MM-dd}  ·  {p.Count}  ·  ${p.RevenueUsd:0.00}"
                    : $"{p.Date:yyyy-MM-dd}  ·  {p.Count}";
                return;
            }
        }
    }
}
