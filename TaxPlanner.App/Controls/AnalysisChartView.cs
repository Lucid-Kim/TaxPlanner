using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LiveChartsCore;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.WPF;
using SkiaSharp;
using TaxPlanner.App.Services;

namespace TaxPlanner.App.Controls;

public sealed class AnalysisChartView : ContentControl
{
    private static readonly SKColor[] Palette = [SKColor.Parse("#4673E4"), SKColor.Parse("#5AA888")];
    private static readonly Lazy<SKTypeface> Typeface = new(() => SKTypeface.FromFamilyName("Malgun Gothic"));
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(AnalysisChart),
        typeof(AnalysisChartView), new PropertyMetadata(null, OnAppearanceChanged));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush),
        typeof(AnalysisChartView), new PropertyMetadata(null, OnAppearanceChanged));

    public AnalysisChart? Model
    {
        get => (AnalysisChart?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public Brush? LabelBrush
    {
        get => (Brush?)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public AnalysisChartView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Loaded += (_, _) => DrawIfVisible();
        IsVisibleChanged += (_, _) => DrawIfVisible();
        Unloaded += (_, _) => Content = null;
    }

    public static CartesianChart CreateChart(AnalysisChart model, SKColor labels)
    {
        var ticks = new Axis
        {
            Labels = model.Labels.ToArray(), TextSize = 11, MinStep = 1, ForceStepToMin = true,
            LabelsRotation = model.Labels.Count > 8 && !model.Horizontal ? -22 : 0,
            LabelsPaint = TextPaint(labels), SeparatorsPaint = null,
        };
        var scale = new Axis
        {
            MinLimit = model.Percent ? 0 : null, MaxLimit = model.Percent ? 100 : null, TextSize = 11,
            LabelsPaint = TextPaint(labels), SeparatorsPaint = new SolidColorPaint(labels.WithAlpha(42), 1),
            Labeler = model.Percent ? number => $"{number:0.#}%" : FormatAxisMoney,
        };
        var plotted = model.Series.Where(series => series.Values.Any(value => value.HasValue)).ToArray();
        var chart = new CartesianChart
        {
            AnimationsSpeed = TimeSpan.Zero, UpdaterThrottler = TimeSpan.FromMilliseconds(120),
            Background = Brushes.Transparent,
            ZoomMode = ZoomAndPanMode.None, LegendPosition = plotted.Length > 1 ? LegendPosition.Bottom : LegendPosition.Hidden,
            LegendTextPaint = TextPaint(labels), TooltipTextPaint = TextPaint(SKColors.White),
            TooltipBackgroundPaint = new SolidColorPaint(SKColor.Parse("#17233A")),
            Height = model.Horizontal ? Math.Clamp(34 + 25 * model.Labels.Count, 163, 520) : 192,
            XAxes = model.Horizontal ? [scale] : [ticks], YAxes = model.Horizontal ? [ticks] : [scale],
            Series = plotted.Select((data, index) =>
            {
                var fill = new SolidColorPaint(Palette[(index + (data.Label == "예상" && plotted.Length == 1 ? 1 : 0)) % Palette.Length]);
                var values = data.Values.Select(value => (double?)value).ToArray();
                return model.Horizontal
                    ? (ISeries)new RowSeries<double?> { Name = data.Label, Values = values, Fill = fill, Stroke = null, MaxBarWidth = 23 }
                    : new ColumnSeries<double?> { Name = data.Label, Values = values, Fill = fill, Stroke = null, MaxBarWidth = 36 };
            }).ToArray(),
        };
        AutomationProperties.SetName(chart, model.Title);
        return chart;
    }

    private void DrawIfVisible()
    {
        if (!IsLoaded || !IsVisible) { Content = null; return; }
        if (Model is not { HasData: true } model) { Content = null; return; }
        var c = (LabelBrush as SolidColorBrush)?.Color ?? Colors.SlateGray;
        Content = CreateChart(model, new SKColor(c.R, c.G, c.B, c.A));
    }

    private static void OnAppearanceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((AnalysisChartView)sender).DrawIfVisible();

    private static SolidColorPaint TextPaint(SKColor color) => new(color) { SKTypeface = Typeface.Value };

    private static string FormatAxisMoney(double amount) => Math.Abs(amount) >= 10_000d
        ? $"{amount / 10_000d:0.#}만"
        : $"{amount:#,0.##}";
}
