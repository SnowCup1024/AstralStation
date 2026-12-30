using AstralStation.Services;
using AstralStation.Launch;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AstralStation.Classic2;

public sealed class CompletionRing : Grid
{
    private readonly Microsoft.UI.Xaml.Shapes.Path arc = new() { StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Ellipse complete = new() { StrokeThickness = 5, Margin = new(7.5) };
    private double progress = double.NaN;
    public CompletionRing()
    {
        Width = Height = 224;
        var track = new Ellipse { StrokeThickness = 5, Margin = new(7.5) };
        Children.Add(track);
        void UpdateBrushes()
        {
            track.Opacity = .22;
            track.Stroke = arc.Stroke = (Brush)Application.Current.Resources["SystemFillColorAttentionBrush"];
            complete.Stroke = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"];
        }
        Loaded += (_, _) => UpdateBrushes();
        ActualThemeChanged += (_, _) => UpdateBrushes();
        Children.Add(arc); Children.Add(complete);
        SetProgress(0);
    }
    public void SetProgress(double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction == progress) return;
        progress = fraction;
        complete.Visibility = fraction >= 1 ? Visibility.Visible : Visibility.Collapsed;
        arc.Visibility = fraction is > 0 and < 1 ? Visibility.Visible : Visibility.Collapsed;
        if (fraction is <= 0 or >= 1) return;
        double angle = fraction * Math.PI * 2, radius = 102;
        var figure = new PathFigure { StartPoint = new Point(112, 10) };
        figure.Segments.Add(new ArcSegment { Point = new Point(112 - radius * Math.Sin(angle), 112 - radius * Math.Cos(angle)), Size = new Size(radius, radius), IsLargeArc = fraction > .5, SweepDirection = SweepDirection.Counterclockwise });
        var geometry = new PathGeometry(); geometry.Figures.Add(figure); arc.Data = geometry;
    }
}
