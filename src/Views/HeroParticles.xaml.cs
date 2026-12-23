using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NingLauncher.Helpers;
using ShapePath = System.Windows.Shapes.Path;

namespace NingLauncher.Views;

/// <summary>Theme-specific silhouettes, drift, tumbling and depth; no blur per particle.</summary>
public partial class HeroParticles : UserControl
{
    private sealed class Particle
    {
        public required Shape Shape;
        public required TranslateTransform Position;
        public required RotateTransform Rotation;
        public required ScaleTransform Scale;
        public double X, Y, Speed, Drift, Phase, Spin, Alpha;
    }
    private readonly List<Particle> _particles = new();
    private readonly Random _random = new(7141);
    private readonly AmbientClock _clock;
    private string _mode = "none";
    private int _budget = 36;
    private static readonly Geometry Petal = FrozenGeometry("M0,1 C-5,-3 -5,-8 0,-10 C1,-8 2,-8 3,-10 C9,-4 6,1 0,7 Z");
    private static readonly Geometry Leaf = FrozenGeometry("M-7,6 Q-9,-6 7,-8 Q10,4 -7,6 Z");
    private static readonly Geometry Star = FrozenGeometry("M0,-5 L1.2,-1.2 L5,0 L1.2,1.2 L0,5 L-1.2,1.2 L-5,0 L-1.2,-1.2 Z");

    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(nameof(Mode), typeof(string),
        typeof(HeroParticles), new PropertyMetadata("none", (d, e) => ((HeroParticles)d).Rebuild()));
    public string Mode { get => (string)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public int Budget { get => _budget; set { _budget = Math.Clamp(value, 0, 60); Rebuild(); } }
    internal bool IsRunning => _clock.IsRunning;
    internal int ParticleCount => _particles.Count;

    public HeroParticles()
    {
        InitializeComponent();
        _clock = new AmbientClock(this, Step, () => Stage.Opacity = AmbientClock.MotionAllowed ? 1 : 0);
        Loaded += (_, _) => Rebuild();
        SizeChanged += (_, _) => Rebuild();
        // AmbientClock owns visibility, window and system subscriptions.
    }
    private static Geometry FrozenGeometry(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }
    private static SolidColorBrush Brush(string color) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(color)!; b.Freeze(); return b; }
    private static readonly Brush Pink = Brush("#F4A1BE"), PinkLight = Brush("#FFD4E4"), PinkDeep = Brush("#DE6D9A"),
        Gold = Brush("#DAB671"), Green = Brush("#90C5A1"), Ember = Brush("#FFAF64"), Bubble = Brush("#9EE6ED"),
        Moon = Brush("#D9E5FF"), Snow = Brush("#DCECF8"), Firefly = Brush("#E3F7A3");

    private void Rebuild()
    {
        if (Stage == null) return;
        _particles.Clear(); Stage.Children.Clear();
        _mode = AmbientPolicy.Normalize(Mode);
        int areaBudget = (int)Math.Clamp(ActualWidth * ActualHeight / 9500, 0, Budget);
        int count = ActualWidth >= 40 && ActualHeight >= 40 ? AmbientPolicy.Count(_mode, areaBudget) : 0;
        for (int i = 0; i < count; i++) Spawn();
        if (_clock != null) _clock.Enabled = count > 0;
    }
    private void Spawn()
    {
        double depth = .45 + _random.NextDouble() * .55;
        Shape shape;
        switch (_mode)
        {
            case "petals": shape = new ShapePath { Data = Petal, Fill = _random.Next(3) switch { 0 => Pink, 1 => PinkLight, _ => PinkDeep } }; break;
            case "leaves": shape = new ShapePath { Data = Leaf, Fill = _random.Next(2) == 0 ? Gold : Green }; break;
            case "sparkles": shape = new ShapePath { Data = Star, Fill = Moon }; break;
            case "bubbles": shape = new Ellipse { Width = 12 * depth, Height = 12 * depth, Stroke = Bubble, StrokeThickness = 1 }; break;
            default:
                double size = (_mode == "snow" ? 5 : 3.5) * depth;
                shape = new Ellipse { Width = size, Height = size, Fill = _mode switch { "embers" => Ember, "fireflies" => Firefly, _ => Snow } }; break;
        }
        var scale = new ScaleTransform(depth, depth);
        var rotate = new RotateTransform(_random.NextDouble() * 360);
        var position = new TranslateTransform();
        var transform = new TransformGroup();
        transform.Children.Add(scale); transform.Children.Add(rotate); transform.Children.Add(position);
        shape.RenderTransform = transform;
        var p = new Particle { Shape = shape, Position = position, Rotation = rotate, Scale = scale,
            X = _random.NextDouble() * ActualWidth, Y = _random.NextDouble() * ActualHeight,
            Speed = (10 + 20 * depth), Drift = 3 + _random.NextDouble() * 8,
            Phase = _random.NextDouble() * Math.PI * 2, Spin = (_random.NextDouble() - .5) * 55, Alpha = .38 + depth * .45 };
        position.X = p.X; position.Y = p.Y; shape.Opacity = p.Alpha;
        _particles.Add(p); Stage.Children.Add(shape);
    }
    private void Step(double dt)
    {
        double w = ActualWidth, h = ActualHeight;
        foreach (var p in _particles)
        {
            p.Phase += dt * .9;
            bool floating = _mode is "fireflies" or "sparkles";
            bool rising = _mode is "embers" or "bubbles";
            p.X += (Math.Sin(p.Phase) * 12 + (floating ? 1 : p.Drift)) * dt;
            p.Y += (floating ? Math.Cos(p.Phase * .7) * 3 : rising ? -p.Speed : p.Speed * .65) * dt;
            if (p.X < -24) p.X = w + 23; else if (p.X > w + 24) p.X = -23;
            if (p.Y < -24) p.Y = h + 23; else if (p.Y > h + 24) p.Y = -23;
            if (_mode is "petals" or "leaves")
            {
                p.Rotation.Angle += p.Spin * dt;
                p.Scale.ScaleX = p.Scale.ScaleY * (.3 + .7 * Math.Abs(Math.Cos(p.Phase)));
            }
            // Fade only at edges, so recycled particles never flash in the picture.
            double edge = Math.Clamp(Math.Min(Math.Min(p.X, w - p.X), Math.Min(p.Y, h - p.Y)) / 28, 0, 1);
            p.Shape.Opacity = p.Alpha * edge * (floating || _mode == "embers" ? .65 + .35 * Math.Sin(p.Phase) : 1);
            p.Position.X = p.X; p.Position.Y = p.Y;
        }
    }
}
