using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using NingLauncher.Helpers;

namespace NingLauncher.Controls;

/// <summary>One interactive, perspective-projected surface; a stationary transparent hit plane owns pointer input.</summary>
[ContentProperty(nameof(Content))]
public sealed class PerspectiveCard : Decorator
{
    private readonly Viewport3D _viewport = new() { ClipToBounds = false, IsHitTestVisible = true };
    private readonly Border _surface = new();
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 30, LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0), NearPlaneDistance = .1, FarPlaneDistance = 100000 };
    private readonly AxisAngleRotation3D _pitch = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _yaw = new(new Vector3D(0, 1, 0), 0);
    private readonly ScaleTransform3D _size = new();
    private readonly DispatcherTimer _timer;
    private Window? _window;
    private bool _attached;
    private double _targetPitch, _targetYaw;
    private long _last;
    internal double Pitch => _pitch.Angle;
    internal double Yaw => _yaw.Angle;
    internal bool IsRunning => _timer.IsEnabled;

    public static readonly DependencyProperty ContentProperty = DependencyProperty.Register(nameof(Content), typeof(UIElement), typeof(PerspectiveCard),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, e) => ((PerspectiveCard)d)._surface.Child = (UIElement?)e.NewValue));
    public UIElement? Content { get => (UIElement?)GetValue(ContentProperty); set => SetValue(ContentProperty, value); }

    public PerspectiveCard()
    {
        Child = _viewport;
        _viewport.Camera = _camera;
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection { new(-.5, -.5, 0), new(.5, -.5, 0), new(.5, .5, 0), new(-.5, .5, 0) },
            TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) },
            TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
        };
        mesh.Freeze();
        var material = new DiffuseMaterial(Brushes.White);
        Viewport2DVisual3D.SetIsVisualHostMaterial(material, true);
        var transform = new Transform3DGroup();
        transform.Children.Add(_size);
        transform.Children.Add(new RotateTransform3D(_pitch));
        transform.Children.Add(new RotateTransform3D(_yaw));
        _viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
        _viewport.Children.Add(new Viewport2DVisual3D { Geometry = mesh, Material = material, Visual = _surface, Transform = transform });
        _timer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;
        Loaded += Attach; Unloaded += Detach;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) Reset(); };
    }
    protected override Size MeasureOverride(Size constraint)
    {
        Content?.Measure(constraint);
        Size desired = Content?.DesiredSize ?? new Size();
        _viewport.Measure(desired);
        return desired;
    }
    protected override Size ArrangeOverride(Size size)
    {
        double width = Math.Max(1, size.Width), height = Math.Max(1, size.Height);
        _surface.Width = width; _surface.Height = height;
        _surface.Measure(new Size(width, height));
        _surface.Arrange(new Rect(0, 0, width, height));
        _size.ScaleX = width; _size.ScaleY = height;
        // Extra viewport space allows corner projection without clipping. The flat face remains 1:1 in DIPs.
        double pad = Math.Max(width, height) * .10;
        _camera.Position = new Point3D(0, 0, (width + pad * 2) / (2 * Math.Tan(Math.PI / 12)));
        _viewport.Arrange(new Rect(-pad, -pad, width + pad * 2, height + pad * 2));
        return size;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Allowed) { Reset(); return; }
        Point p = e.GetPosition(this);
        (_targetPitch, _targetYaw) = TiltPolicy.Angles(p.X, p.Y, ActualWidth, ActualHeight);
        Start();
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _targetPitch = _targetYaw = 0;
        if (Allowed) Start(); else Reset();
    }
    private bool Allowed => _attached && UiSettings.Enable3D && Motion.Enabled && IsVisible && IsEnabled && _window?.IsActive == true;
    private void Start()
    {
        if (_timer.IsEnabled) return;
        _last = Stopwatch.GetTimestamp(); _timer.Start();
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (!Allowed) { Reset(); return; }
        long now = Stopwatch.GetTimestamp();
        double dt = (now - _last) / (double)Stopwatch.Frequency; _last = now;
        _pitch.Angle = TiltPolicy.Approach(_pitch.Angle, _targetPitch, dt);
        _yaw.Angle = TiltPolicy.Approach(_yaw.Angle, _targetYaw, dt);
        if (Math.Abs(_pitch.Angle - _targetPitch) + Math.Abs(_yaw.Angle - _targetYaw) < .02)
        {
            _pitch.Angle = _targetPitch; _yaw.Angle = _targetYaw; _timer.Stop();
        }
    }
    private void Reset()
    {
        _timer.Stop(); _targetPitch = _targetYaw = 0;
        _pitch.Angle = _yaw.Angle = 0;
    }
    private void Attach(object sender, RoutedEventArgs e)
    {
        if (_attached) return;
        _attached = true;
        _window = Window.GetWindow(this);
        if (_window != null) _window.Deactivated += Deactivated;
        SystemParameters.StaticPropertyChanged += SettingsChanged;
        UiSettings.Changed += UiChanged;
    }
    private void Detach(object sender, RoutedEventArgs e)
    {
        Reset();
        if (!_attached) return;
        _attached = false;
        if (_window != null) _window.Deactivated -= Deactivated;
        _window = null;
        SystemParameters.StaticPropertyChanged -= SettingsChanged;
        UiSettings.Changed -= UiChanged;
    }
    private void Deactivated(object? sender, EventArgs e) => Reset();
    private void UiChanged() => Dispatcher.InvokeAsync(() => { if (!Allowed) Reset(); });
    private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => UiChanged();
}
