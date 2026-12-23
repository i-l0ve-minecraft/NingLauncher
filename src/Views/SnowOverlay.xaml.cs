using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NingLauncher.Views;

/// <summary>
/// Снегопад поверх интерфейса: снежинки падают с покачиванием и лёгким ветром.
/// Слой не перехватывает мышь и не мешает нажимать кнопки.
/// </summary>
public partial class SnowOverlay : UserControl
{
    private sealed class Flake
    {
        public TextBlock Element = null!;
        public RotateTransform Rotation = null!;
        public double X, Y, Size, Speed, Sway, Phase, Drift, Spin, Opacity;

        /// <summary>Пасхалка: снежинку поймали и она стала алмазом.</summary>
        public bool IsDiamond;

        // Исходные значения: после алмаза снежинку нужно вернуть как была.
        public double BaseSize, BaseSpeed, BaseSway, BaseSpin;
    }

    private const string DiamondGlyph = "◆";

    /// <summary>Цвет пойманного алмаза: льдисто-голубой, чтобы отличался от снежинок.</summary>
    private static readonly SolidColorBrush IceBrush = CreateIceBrush();

    private static SolidColorBrush CreateIceBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0x9A, 0xE6, 0xFF));
        brush.Freeze();
        return brush;
    }

    private static readonly string[] Glyphs = { "❄", "❅", "❆", "✻", "•" };
    private static readonly double[] GlyphChance = { 0.44, 0.24, 0.14, 0.10, 0.08 };

    private readonly List<Flake> _flakes = new();
    private readonly Random _random = new();
    private readonly DispatcherTimer _timer;

    private DateTime _lastTick = DateTime.UtcNow;
    private double _wind;
    private double _windTarget;
    private DateTime _windChangeAt = DateTime.UtcNow;
    private bool _running;

    public SnowOverlay()
    {
        InitializeComponent();

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;

        Loaded += (_, _) =>
        {
            BuildFlakes();
            if (IsVisible) Start();
        };
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, _) =>
        {
            if (IsVisible) BuildFlakes();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Start();
            else Stop();
        };
    }

    /// <summary>Плотность подгоняется под площадь окна: на большом экране снежинок больше.</summary>
    private int TargetCount
    {
        get
        {
            double area = Math.Max(1, ActualWidth) * Math.Max(1, ActualHeight);
            return Math.Clamp((int)(area / 22000.0), 24, 110);
        }
    }

    private void Start()
    {
        if (_running) return;
        _running = true;
        _lastTick = DateTime.UtcNow;
        _timer.Start();
    }

    private void Stop()
    {
        _running = false;
        _timer.Stop();
    }

    private void BuildFlakes()
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;

        Field.Children.Clear();
        _flakes.Clear();

        int count = TargetCount;

        for (int i = 0; i < count; i++)
        {
            var flake = CreateFlake(startAnywhere: true);
            _flakes.Add(flake);
            Field.Children.Add(flake.Element);
        }
    }

    private Flake CreateFlake(bool startAnywhere)
    {
        double size = 4 + _random.NextDouble() * 11;

        var text = new TextBlock
        {
            Text = PickGlyph(),
            FontSize = size,
            Opacity = 0.25 + _random.NextDouble() * 0.5,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        // Цвет берём из темы: на тёмной это почти белый, на светлой — голубовато-серый.
        text.SetResourceReference(TextBlock.ForegroundProperty, "Snow");

        var rotation = new RotateTransform(_random.Next(0, 360));
        text.RenderTransform = rotation;

        var flake = new Flake
        {
            Element = text,
            Rotation = rotation,
            Size = size,
            X = _random.NextDouble() * Math.Max(1, ActualWidth),
            Y = startAnywhere ? _random.NextDouble() * Math.Max(1, ActualHeight) : -size * 2,
            Speed = 14 + _random.NextDouble() * 52 + size,       // крупные падают быстрее
            Sway = 6 + _random.NextDouble() * 22,                // амплитуда покачивания
            Phase = _random.NextDouble() * Math.PI * 2,
            Drift = (_random.NextDouble() - 0.5) * 10,
            Spin = (_random.NextDouble() - 0.5) * 26,            // градусов в секунду
            Opacity = 0.25 + _random.NextDouble() * 0.5,
        };

        flake.BaseSize = flake.Size;
        flake.BaseSpeed = flake.Speed;
        flake.BaseSway = flake.Sway;
        flake.BaseSpin = flake.Spin;

        text.Opacity = flake.Opacity;
        Canvas.SetLeft(text, flake.X);
        Canvas.SetTop(text, flake.Y);

        return flake;
    }

    /// <summary>
    /// Пасхалка: клик по снежинке превращает её в алмаз. Точка — в координатах слоя
    /// (сам слой мышь не перехватывает, попадание считает окно).
    /// </summary>
    public bool TryCatchSnowflake(Point point)
    {
        if (!_running) return false;

        Flake? hit = null;
        double best = double.MaxValue;

        foreach (var flake in _flakes)
        {
            // Снежинка нарисована от верхнего левого угла глифа: берём её центр.
            double centerX = flake.X + flake.Size * 0.45;
            double centerY = flake.Y + flake.Size * 0.45;
            double radius = Math.Max(9, flake.Size * 0.9);

            double dx = point.X - centerX;
            double dy = point.Y - centerY;
            double distance = dx * dx + dy * dy;

            if (distance > radius * radius || distance >= best) continue;

            best = distance;
            hit = flake;
        }

        if (hit == null) return false;

        FreezeIntoDiamond(hit);
        Log.Info("[Egg] Снежинка поймана и стала алмазом");
        return true;
    }

    /// <summary>Пойманная снежинка становится алмазом и падает вниз заметно быстрее.</summary>
    private void FreezeIntoDiamond(Flake flake)
    {
        flake.IsDiamond = true;

        flake.Element.Text = DiamondGlyph;
        flake.Element.FontFamily = new FontFamily("Segoe UI");
        flake.Element.FontSize = Math.Max(12, flake.Size * 1.3);
        flake.Element.Foreground = IceBrush;
        flake.Element.Opacity = 1;

        flake.Speed = Math.Max(flake.BaseSpeed * 2.6, 110);
        flake.Sway = flake.BaseSway * 0.15;
        flake.Spin = flake.BaseSpin * 2;
    }

    /// <summary>Алмаз улетел за нижний край — на его месте рождается обычная снежинка.</summary>
    private void ThawFlake(Flake flake)
    {
        flake.IsDiamond = false;

        flake.Element.Text = PickGlyph();
        flake.Element.ClearValue(TextBlock.FontFamilyProperty);
        flake.Element.SetResourceReference(TextBlock.ForegroundProperty, "Snow");
        flake.Element.FontSize = flake.BaseSize;
        flake.Element.Opacity = flake.Opacity;

        flake.Size = flake.BaseSize;
        flake.Speed = flake.BaseSpeed;
        flake.Sway = flake.BaseSway;
        flake.Spin = flake.BaseSpin;
    }

    private string PickGlyph()
    {
        double roll = _random.NextDouble();
        double sum = 0;

        for (int i = 0; i < Glyphs.Length; i++)
        {
            sum += GlyphChance[i];
            if (roll <= sum) return Glyphs[i];
        }

        return Glyphs[0];
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (!_running) return;

        var now = DateTime.UtcNow;
        double dt = Math.Clamp((now - _lastTick).TotalSeconds, 0.001, 0.1);
        _lastTick = now;

        // Ветер меняется плавно: снег то летит вбок, то почти падает ровно.
        if (now >= _windChangeAt)
        {
            _windTarget = (_random.NextDouble() - 0.5) * 26;
            _windChangeAt = now.AddSeconds(3 + _random.NextDouble() * 5);
        }

        _wind += (_windTarget - _wind) * Math.Min(1, dt * 0.6);

        double width = Math.Max(1, ActualWidth);
        double height = Math.Max(1, ActualHeight);

        foreach (var flake in _flakes)
        {
            flake.Phase += dt * 1.6;

            flake.Y += flake.Speed * dt;
            flake.X += (_wind * 0.5 + flake.Drift + Math.Sin(flake.Phase) * flake.Sway * 0.35) * dt;
            flake.Rotation.Angle += flake.Spin * dt;

            // Сдуло за край — появляемся сверху с другой стороны.
            if (flake.Y > height + flake.Size * 2)
            {
                if (flake.IsDiamond) ThawFlake(flake);

                flake.Y = -flake.Size * 2;
                flake.X = _random.NextDouble() * width;
            }

            if (flake.X < -flake.Size * 3) flake.X = width + flake.Size * 2;
            else if (flake.X > width + flake.Size * 3) flake.X = -flake.Size * 2;

            Canvas.SetLeft(flake.Element, flake.X);
            Canvas.SetTop(flake.Element, flake.Y);
        }
    }
}
