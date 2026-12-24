using System.Windows;
using System.Windows.Media;
namespace NingLauncher.Views;
public sealed class StoragePie : FrameworkElement
{
    private long[] _values = Array.Empty<long>();
    public long[] Values { get => _values; set { _values = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext dc)
    {
        var colors = new[] { Color.FromRgb(137,220,170), Color.FromRgb(128,168,240), Color.FromRgb(237,186,115) };
        var center = new Point(ActualWidth / 2, ActualHeight / 2); double radius = Math.Min(ActualWidth, ActualHeight) / 2 - 2;
        if (radius <= 0) return;
        double total = Values.Sum(); double angle = -Math.PI / 2;
        if (total <= 0) { dc.DrawEllipse(Brushes.DimGray, null, center, radius, radius); return; }
        for (int i = 0; i < Values.Length; i++)
        {
            if (Values[i] <= 0) continue;
            var brush = new SolidColorBrush(colors[i % colors.Length]); double sweep = Values[i] / total * Math.PI * 2;
            if (sweep >= Math.PI * 2 - .00001) { dc.DrawEllipse(brush, null, center, radius, radius); break; }
            Point At(double a) => new(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a));
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open()) { ctx.BeginFigure(center, true, true); ctx.LineTo(At(angle), true, false); ctx.ArcTo(At(angle + sweep), new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise, true, false); }
            dc.DrawGeometry(brush, null, geometry); angle += sweep;
        }
        dc.DrawEllipse(TryFindResource("Card") as Brush ?? Brushes.Black, null, center, radius * .57, radius * .57);
    }
}
