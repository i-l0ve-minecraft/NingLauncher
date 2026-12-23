using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

// В проекте есть глобальный using System.IO, поэтому Path (фигура) нужно назвать явно.
using Path = System.Windows.Shapes.Path;

namespace NingLauncher.Views;

/// <summary>
/// Частицы поверх большой картинки на Главной. Вид зависит от темы:
/// petals (сакура), embers (нижний мир), bubbles (океан), sparkles (ночь), snow (зима).
/// </summary>
public partial class HeroParticles : UserControl
{
    private sealed class Particle
    {
        public required Shape Shape { get; init; }
        public required TranslateTransform Position { get; init; }
        public RotateTransform? Rotation { get; init; }
        public double X;
        public double Y;
        public double Speed;
        public double Drift;
        public double Phase;
        public double Size;
        public bool Rising;
    }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly List<Particle> _particles = new();
    private readonly Random _random = new();
    private string _mode = "none";
    private int _budget = 36;

    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(string), typeof(HeroParticles),
        new PropertyMetadata("none", (d, e) => ((HeroParticles)d).Rebuild()));

    public string Mode
    {
        get => (string)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>Сколько частиц рисовать (на маленькой картинке меньше).</summary>
    public int Budget
    {
        get => _budget;
        set { _budget = Math.Clamp(value, 0, 120); Rebuild(); }
    }

    public HeroParticles()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) => Rebuild();
        Unloaded += (_, _) => _timer.Stop();
        SizeChanged += (_, _) => Rebuild();
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    private void Rebuild()
    {
        _timer.Stop();
        _particles.Clear();
        if (Stage == null) return;
        Stage.Children.Clear();

        _mode = (Mode ?? "none").Trim().ToLowerInvariant();
        if (_mode == "none" || ActualWidth < 40 || ActualHeight < 40)
        {
            return;
        }

        int count = _mode switch
        {
            "petals" => Math.Min(Budget, 34),
            "snow" => Math.Min(Budget, 40),
            "bubbles" => Math.Min(Budget, 26),
            "sparkles" => Math.Min(Budget, 24),
            "embers" => Math.Min(Budget, 30),
            _ => 0,
        };

        for (int i = 0; i < count; i++) Spawn(initial: true);

        UpdateTimer();
    }

    private void UpdateTimer()
    {
        if (IsLoaded && IsVisible && _particles.Count > 0) _timer.Start();
        else _timer.Stop();
    }

    private void Spawn(bool initial)
    {
        double w = Math.Max(1, ActualWidth);
        double h = Math.Max(1, ActualHeight);
        Shape shape;
        bool rising = false;
        double sizeHint = 10;

        switch (_mode)
        {
            case "petals":
            {
                double size = _random.Next(6, 12); sizeHint = size;
                shape = new Path
                {
                    Data = Geometry.Parse("M 0,0 C 4,-5 12,-3 12,2 C 12,7 5,9 0,5 Z"),
                    Fill = new SolidColorBrush(Color.FromArgb(235, 0xFF, 0xBD, 0xD2)),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(_random.Next(0, 360)),
                };
                break;
            }
            case "embers":
            {
                double size = _random.Next(3, 7); sizeHint = size;
                shape = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = new SolidColorBrush(Color.FromArgb((byte)_random.Next(130, 230), 0xFF, 0x8A, 0x4A)),
                };
                ((Ellipse)shape).Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(0xFF, 0x6B, 0x4A), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8,
                };
                rising = true;
                break;
            }
            case "bubbles":
            {
                double size = _random.Next(6, 18); sizeHint = size;
                shape = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Stroke = new SolidColorBrush(Color.FromArgb(120, 0xBE, 0xF3, 0xFF)),
                    StrokeThickness = 1.5,
                };
                rising = true;
                break;
            }
            case "sparkles":
            {
                double size = _random.Next(5, 10); sizeHint = size;
                shape = new Path
                {
                    Data = Geometry.Parse("M 5,0 L 6.4,3.6 L 10,5 L 6.4,6.4 L 5,10 L 3.6,6.4 L 0,5 L 3.6,3.6 Z"),
                    Fill = new SolidColorBrush(Color.FromArgb(210, 0xE7, 0xEC, 0xFF)),
                    Opacity = _random.NextDouble() * 0.7 + 0.3,
                };
                break;
            }
            default: // snow
            {
                double size = _random.Next(3, 8); sizeHint = size;
                shape = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = new SolidColorBrush(Color.FromArgb((byte)_random.Next(140, 230), 0xFF, 0xFF, 0xFF)),
                };
                break;
            }
        }

        var rotation = shape.RenderTransform as RotateTransform;
        var position = new TranslateTransform();
        var transforms = new TransformGroup();
        if (rotation != null) transforms.Children.Add(rotation);
        transforms.Children.Add(position);
        shape.RenderTransform = transforms;
        Stage.Children.Add(shape);

        double y = rising ? (initial ? _random.NextDouble() * h : h + 20)
                          : (initial ? _random.NextDouble() * h : -20);

        var p = new Particle
        {
            Shape = shape,
            Position = position,
            Rotation = rotation,
            X = _random.NextDouble() * w,
            Y = y,
            Speed = _random.NextDouble() * 1.4 + 0.5,
            Drift = _random.NextDouble() * 1.6 - 0.8,
            Phase = _random.NextDouble() * Math.PI * 2,
            Size = Math.Max(sizeHint, 6),
            Rising = rising,
        };

        _particles.Add(p);
        position.X = p.X;
        position.Y = p.Y;
    }

    private void Step()
    {
        if (_particles.Count == 0) return;

        double w = Math.Max(1, ActualWidth);
        double h = Math.Max(1, ActualHeight);

        foreach (var p in _particles)
        {
            p.Phase += 0.045;
            p.X += p.Drift * 0.9 + Math.Sin(p.Phase) * 0.5;
            p.Y += p.Rising ? -p.Speed : p.Speed;

            if (p.X < -30) p.X = w + 20;
            if (p.X > w + 30) p.X = -20;

            if (p.Rising && p.Y < -30) p.Y = h + 20;
            if (!p.Rising && p.Y > h + 30) p.Y = -20;

            if (p.Rotation is { } rotate)
                rotate.Angle += p.Size * 0.35;

            p.Position.X = p.X;
            p.Position.Y = p.Y;
        }
    }
}
