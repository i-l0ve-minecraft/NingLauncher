using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>
/// Новогодняя гирлянда по верхней кромке окна: провод провисает дугами,
/// лампочки мигают вразнобой. Появляется только в новогоднюю неделю.
///
/// Пасхалка: каждую лампочку можно погасить кликом, а если погасить все —
/// гирлянда мигнёт три раза и включится снова.
/// </summary>
public partial class GarlandOverlay : UserControl
{
    private sealed class Bulb
    {
        public Ellipse Glow = null!;
        public Ellipse Core = null!;
        public Color Color;
        public bool Off;
    }

    private static readonly Color[] BulbColors =
    {
        Color.FromRgb(0xFF, 0x4D, 0x4D), // красная
        Color.FromRgb(0xFF, 0xD1, 0x66), // тёплая жёлтая
        Color.FromRgb(0x4D, 0xDA, 0xFF), // голубая
        Color.FromRgb(0x6B, 0xFF, 0x9E), // зелёная
        Color.FromRgb(0xC9, 0x8B, 0xFF), // сиреневая
    };

    private static readonly Color DimColor = Color.FromRgb(0x6B, 0x6E, 0x76);
    private static readonly SolidColorBrush DimBrush = Frozen(DimColor);

    private const double Sag = 9;       // насколько провисает провод между «крючками»
    private const double HookSpan = 240; // расстояние между креплениями
    private const double BulbStep = 21;

    private readonly Random _random = new();
    private readonly List<Bulb> _bulbs = new();
    private int _generation;

    /// <summary>Все лампочки погашены — окно может показать реплику.</summary>
    public event Action? AllBulbsOff;

    public GarlandOverlay()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Build();
        Loaded += (_, _) => Build();
    }

    /// <summary>Высота провода в точке x (дуга между креплениями).</summary>
    private static double Y(double x, double offset)
    {
        double t = (x + offset) % HookSpan / HookSpan;
        return 1 + Sag * 4 * t * (1 - t);   // парабола: чуть ниже крючков и провисание в середине
    }

    private void Build()
    {
        double width = ActualWidth;
        if (width < 20) return;

        // Перестройка отменяет недомигавшую пасхалку: список лампочек новый.
        _generation++;

        Field.Children.Clear();
        _bulbs.Clear();

        // Провод: строим ломаную по дугам.
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(-10, Y(-10, 0)), IsClosed = false, IsFilled = false };

        for (double x = -10; x <= width + 10; x += 6)
            figure.Segments.Add(new LineSegment(new Point(x, Y(x, 0)), true));

        geometry.Figures.Add(figure);

        var wire = new System.Windows.Shapes.Path
        {
            Data = geometry,
            StrokeThickness = 1.2,
            IsHitTestVisible = false,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        wire.SetResourceReference(Shape.StrokeProperty, "Muted");
        wire.Opacity = 0.35;
        Field.Children.Add(wire);

        // Лампочки.
        int index = 0;

        for (double x = 12; x <= width - 12; x += BulbStep, index++)
        {
            double y = Y(x, 0);
            var color = BulbColors[index % BulbColors.Length];

            // Кликабельная зона: маленький прозрачный квадрат ровно на лампочке,
            // остальная полоса шапки клики по-прежнему пропускает.
            var bulb = new Grid
            {
                Width = 16,
                Height = 16,
                Background = Brushes.Transparent,
                IsHitTestVisible = EasterEggs.Enabled,
                Cursor = EasterEggs.Enabled ? Cursors.Hand : Cursors.Arrow,
                ToolTip = EasterEggs.Enabled ? "Выключить лампочку" : null,
            };
            Canvas.SetLeft(bulb, x - 8);
            Canvas.SetTop(bulb, y - 7);

            // Ореол: радиальный градиент от цвета к прозрачному.
            var glow = new Ellipse
            {
                Width = 18,
                Height = 18,
                Fill = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B)),
                Opacity = 0.55,
                IsHitTestVisible = false,
            };
            bulb.Children.Add(glow);

            var core = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            bulb.Children.Add(core);

            Field.Children.Add(bulb);

            var entry = new Bulb { Glow = glow, Core = core, Color = color };
            _bulbs.Add(entry);

            StartBlink(entry);

            bulb.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                TurnOff(entry);
            };
        }
    }

    /// <summary>Мигание: плавное, у каждой лампочки своя задержка и скорость.</summary>
    private void StartBlink(Bulb bulb)
    {
        var blink = new DoubleAnimation
        {
            From = 0.18,
            To = 1.0,
            Duration = TimeSpan.FromSeconds(0.8 + _random.NextDouble() * 1.1),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(_random.NextDouble() * 1.8),
        };

        bulb.Glow.BeginAnimation(OpacityProperty, blink);
    }

    private void TurnOff(Bulb bulb)
    {
        if (bulb.Off) return;

        bulb.Off = true;
        bulb.Glow.BeginAnimation(OpacityProperty, null);
        bulb.Glow.Opacity = 0;
        bulb.Core.Fill = DimBrush;
        bulb.Core.Opacity = 0.55;

        if (_bulbs.Count > 0 && _bulbs.All(b => b.Off)) _ = PlayBackAsync();
    }

    /// <summary>Отладка (NINGLAUNCHER_EGG_TEST=garland): погасить все лампочки, как кликами.</summary>
    public void TurnOffAllForSelfTest()
    {
        foreach (var bulb in _bulbs.ToList()) TurnOff(bulb);
    }

    /// <summary>Все лампочки погасли: три раза мигнуть и зажечься снова.</summary>
    private async Task PlayBackAsync()
    {
        int generation = _generation;

        Log.Info("[Egg] Все лампочки гирлянды выключены");
        AllBulbsOff?.Invoke();

        try
        {
            await Task.Delay(450);
            if (generation != _generation) return;

            for (int i = 0; i < 3; i++)
            {
                SetAllLit(false);
                await Task.Delay(170);
                if (generation != _generation) return;

                SetAllLit(true);
                await Task.Delay(170);
                if (generation != _generation) return;
            }

            SetAllLit(true);
        }
        catch (Exception ex)
        {
            Log.Info("[Garland] " + ex.Message);
        }
    }

    private void SetAllLit(bool lit)
    {
        foreach (var bulb in _bulbs)
        {
            bulb.Off = !lit;
            bulb.Glow.BeginAnimation(OpacityProperty, null);
            bulb.Core.Fill = new SolidColorBrush(lit ? bulb.Color : DimColor);
            bulb.Core.Opacity = lit ? 1 : 0.55;

            if (lit) StartBlink(bulb);
            else bulb.Glow.Opacity = 0;
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
