using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NingLauncher.Helpers;
using NingLauncher.Views;

namespace NingLauncher.Controls;

/// <summary>Local artwork, slow camera drift and an independent ambient layer. No video decoder.</summary>
public sealed class AnimatedWallpaper : Grid
{
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(.5, .5) };
    private readonly HeroParticles _particles = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _pan = new();
    private readonly AmbientClock _clock;
    private double _time;

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource),
        typeof(AnimatedWallpaper), new PropertyMetadata(null, (d, e) =>
        {
            var wallpaper = (AnimatedWallpaper)d;
            wallpaper._image.Source = (ImageSource?)e.NewValue;
            wallpaper.UpdateMotion();
        }));
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(nameof(Animate), typeof(bool),
        typeof(AnimatedWallpaper), new PropertyMetadata(true, (d, e) => ((AnimatedWallpaper)d).UpdateMotion()));
    public bool Animate { get => (bool)GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
    public static readonly DependencyProperty ParticleModeProperty = DependencyProperty.Register(nameof(ParticleMode), typeof(string),
        typeof(AnimatedWallpaper), new PropertyMetadata("none", (d, e) => ((AnimatedWallpaper)d)._particles.Mode = (string)e.NewValue));
    public string ParticleMode { get => (string)GetValue(ParticleModeProperty); set => SetValue(ParticleModeProperty, value); }

    internal bool IsMotionRunning => _clock.IsRunning;
    internal bool AreParticlesRunning => _particles.IsRunning;
    internal double PanX => _pan.X;

    public AnimatedWallpaper()
    {
        ClipToBounds = true; IsHitTestVisible = false; Focusable = false;
        var transform = new TransformGroup();
        transform.Children.Add(_scale); transform.Children.Add(_pan);
        _image.RenderTransform = transform;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
        Children.Add(_image); Children.Add(_particles);
        _clock = new AmbientClock(this, Step, UpdateTransform);
        UpdateMotion();
        SizeChanged += (_, _) => UpdateTransform();
    }
    private void UpdateMotion()
    {
        if (_clock != null) _clock.Enabled = Animate && Source != null;
        UpdateTransform();
    }
    private void Step(double dt) { _time += dt; UpdateTransform(); }
    private void UpdateTransform()
    {
        bool motion = Animate && Source != null && AmbientClock.MotionAllowed;
        // 4% overscan covers both pan axes even for an exactly matching aspect ratio.
        _scale.ScaleX = _scale.ScaleY = motion ? 1.04 : 1;
        _pan.X = motion ? AmbientPolicy.DriftX(_time) * ActualWidth : 0;
        _pan.Y = motion ? AmbientPolicy.DriftY(_time) * ActualHeight : 0;
    }
}
