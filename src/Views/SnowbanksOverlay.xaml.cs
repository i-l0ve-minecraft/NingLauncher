using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NingLauncher.Views;

/// <summary>
/// Сугробы у нижнего края окна: две волны снега с мягким градиентом.
/// Дорисовываются при изменении размера, мышь не перехватывают.
/// </summary>
public partial class SnowbanksOverlay : UserControl
{
    public SnowbanksOverlay()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Build();
        Loaded += (_, _) => Build();
        IsVisibleChanged += (_, _) => { if (IsVisible) Build(); };
    }

    private void Build()
    {
        double width = ActualWidth;
        double height = ActualHeight;

        if (width < 20 || height < 10) return;

        Field.Children.Clear();

        // Дальний сугроб выше и прозрачнее, ближний — ниже и плотнее.
        Field.Children.Add(Drift(width, height, amplitude: 15, baseHeight: 0.62, seed: 1.7, brushKey: "SnowBankFar"));
        Field.Children.Add(Drift(width, height, amplitude: 9, baseHeight: 0.45, seed: 4.2, brushKey: "SnowBankNear"));
    }

    private System.Windows.Shapes.Path Drift(double width, double height, double amplitude, double baseHeight, double seed, string brushKey)
    {
        double baseY = height * baseHeight;

        var figure = new PathFigure
        {
            StartPoint = new Point(0, height),
            IsClosed = true,
            IsFilled = true,
        };

        // Ломаная: от низа слева, по волне вверх-вниз, потом по низу обратно.
        figure.Segments.Add(new LineSegment(new Point(0, baseY + Wave(0, width, amplitude, seed)), true));

        for (double x = 8; x < width; x += 8)
            figure.Segments.Add(new LineSegment(new Point(x, baseY + Wave(x, width, amplitude, seed)), true));

        figure.Segments.Add(new LineSegment(new Point(width, baseY + Wave(width, width, amplitude, seed)), true));
        figure.Segments.Add(new LineSegment(new Point(width, height), false));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        var path = new System.Windows.Shapes.Path { Data = geometry, IsHitTestVisible = false };
        path.SetResourceReference(Shape.FillProperty, brushKey);

        return path;
    }

    private static double Wave(double x, double width, double amplitude, double seed)
    {
        double t = width <= 0 ? 0 : x / width;
        return amplitude * (0.55 * Math.Sin(t * Math.PI * 2.2 + seed) +
                            0.30 * Math.Sin(t * Math.PI * 5.1 + seed * 2.3) +
                            0.15 * Math.Sin(t * Math.PI * 9.7 + seed * 0.7));
    }
}
