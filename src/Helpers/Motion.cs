using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace NingLauncher.Helpers;

public enum EntranceKind { None, Page, Card, Dialog, Notice }

/// <summary>Short, interruptible animations on dedicated surfaces, never on layout properties.</summary>
public static class Motion
{
    public static readonly DependencyProperty EntranceProperty = DependencyProperty.RegisterAttached(
        "Entrance", typeof(EntranceKind), typeof(Motion), new PropertyMetadata(EntranceKind.None, EntranceChanged));
    public static void SetEntrance(DependencyObject target, EntranceKind value) => target.SetValue(EntranceProperty, value);
    public static EntranceKind GetEntrance(DependencyObject target) => (EntranceKind)target.GetValue(EntranceProperty);

    public static readonly DependencyProperty StaggerIndexProperty = DependencyProperty.RegisterAttached(
        "StaggerIndex", typeof(int), typeof(Motion), new PropertyMetadata(0));
    public static void SetStaggerIndex(DependencyObject target, int value) => target.SetValue(StaggerIndexProperty, value);
    public static int GetStaggerIndex(DependencyObject target) => (int)target.GetValue(StaggerIndexProperty);

    public static readonly DependencyProperty FeedbackProperty = DependencyProperty.RegisterAttached(
        "Feedback", typeof(bool), typeof(Motion), new PropertyMetadata(false, FeedbackChanged));
    public static void SetFeedback(DependencyObject target, bool value) => target.SetValue(FeedbackProperty, value);
    public static bool GetFeedback(DependencyObject target) => (bool)target.GetValue(FeedbackProperty);

    private static readonly DependencyProperty EntranceStateProperty = DependencyProperty.RegisterAttached(
        "EntranceState", typeof(EntranceState), typeof(Motion));
    private static readonly DependencyProperty FeedbackStateProperty = DependencyProperty.RegisterAttached(
        "FeedbackState", typeof(FeedbackState), typeof(Motion));
    private static readonly DependencyProperty BackdropStateProperty = DependencyProperty.RegisterAttached(
        "BackdropState", typeof(BackdropState), typeof(Motion));

    internal static bool Enabled => MotionPolicy.Enabled(SystemParameters.ClientAreaAnimation, SystemParameters.HighContrast);
    private static bool CanBlur(FrameworkElement element)
    {
        // TransformToDevice includes monitor DPI; TransformToAncestor also includes the UI zoom.
        var source = PresentationSource.FromVisual(element);
        if (source?.RootVisual is not Visual root || source.CompositionTarget == null) return false;
        var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        var pixels = Rect.Transform(bounds, source.CompositionTarget.TransformToDevice);
        return MotionPolicy.CanBlur(Enabled, RenderCapability.Tier >> 16, pixels.Width, pixels.Height);
    }

    private static DoubleAnimation Tween(double from, double to, int milliseconds) => new(from, to, TimeSpan.FromMilliseconds(milliseconds))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private static void EntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (element.GetValue(EntranceStateProperty) is EntranceState old) old.Detach();
        element.ClearValue(EntranceStateProperty);
        if ((EntranceKind)e.NewValue != EntranceKind.None)
            element.SetValue(EntranceStateProperty, new EntranceState(element));
    }

    public static void Replay(FrameworkElement element)
    {
        if (element.GetValue(EntranceStateProperty) is EntranceState state) state.Play();
    }

    private sealed class EntranceState
    {
        private readonly FrameworkElement _element;
        private TransformGroup? _transform;
        private BlurEffect? _blur;
        private int _generation;
        private bool _watching;
        public EntranceState(FrameworkElement element)
        {
            _element = element;
            element.Loaded += Loaded;
            element.Unloaded += Unloaded;
            element.IsVisibleChanged += VisibleChanged;
            element.PreviewGotKeyboardFocus += Focused;
            element.PreviewKeyDown += KeyPressed;
            if (element.IsLoaded) Loaded(element, new RoutedEventArgs());
        }
        private void Loaded(object sender, RoutedEventArgs e)
        {
            if (!_watching) { SystemParameters.StaticPropertyChanged += SettingsChanged; _watching = true; }
            Play();
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            Stop();
            if (_watching) SystemParameters.StaticPropertyChanged -= SettingsChanged;
            _watching = false;
        }
        private void VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!_element.IsVisible) Stop();
            else if (_element.IsLoaded) Play();
        }
        private void Focused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (GetEntrance(_element) == EntranceKind.Card) Stop();
        }
        private void KeyPressed(object sender, KeyEventArgs e) => Stop();
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
        {
            _element.Dispatcher.InvokeAsync(() => { if (!Enabled) Stop(); });
        }
        public void Detach()
        {
            Unloaded(_element, new RoutedEventArgs());
            _element.Loaded -= Loaded;
            _element.Unloaded -= Unloaded;
            _element.IsVisibleChanged -= VisibleChanged;
            _element.PreviewGotKeyboardFocus -= Focused;
            _element.PreviewKeyDown -= KeyPressed;
        }
        public void Play()
        {
            Stop();
            int index = GetStaggerIndex(_element);
            var kind = GetEntrance(_element);
            if (!Enabled || !_element.IsLoaded || !_element.IsVisible ||
                (_element.IsKeyboardFocusWithin && kind != EntranceKind.Dialog) ||
                !MotionPolicy.AnimateItem(index)) return;
            // These properties belong to the dedicated surface. Never replace a binding or an existing effect/transform.
            if (_element.ReadLocalValue(UIElement.RenderTransformProperty) != DependencyProperty.UnsetValue ||
                _element.ReadLocalValue(UIElement.EffectProperty) != DependencyProperty.UnsetValue ||
                !_element.RenderTransform.Value.IsIdentity || _element.Effect != null) return;

            int duration = kind switch { EntranceKind.Card => MotionPolicy.CardMs, EntranceKind.Dialog => MotionPolicy.DialogMs,
                EntranceKind.Notice => MotionPolicy.NoticeMs, _ => MotionPolicy.PageMs };
            int delay = kind == EntranceKind.Card ? MotionPolicy.Stagger(index) : 0;
            int token = _generation;
            var shift = new TranslateTransform();
            _transform = new TransformGroup();
            _transform.Children.Add(shift);
            _element.SetValue(UIElement.RenderTransformProperty, _transform);

            DoubleAnimationUsingKeyFrames Frames(double from, double to)
            {
                var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration + delay)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                return animation;
            }
            shift.BeginAnimation(TranslateTransform.YProperty, Frames(kind == EntranceKind.Notice ? 6 : 10, 0));
            if (kind == EntranceKind.Page && CanBlur(_element))
            {
                _blur = new BlurEffect { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
                _element.SetValue(UIElement.EffectProperty, _blur);
                _blur.BeginAnimation(BlurEffect.RadiusProperty, Tween(2.4, 0, 160));
            }
            var fade = Frames(0, _element.Opacity);
            fade.Completed += (_, _) => { if (token == _generation) Stop(); };
            _element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
        private void Stop()
        {
            ++_generation;
            if (_transform == null) return;
            _element.BeginAnimation(UIElement.OpacityProperty, null);
            if (ReferenceEquals(_element.RenderTransform, _transform)) _element.ClearValue(UIElement.RenderTransformProperty);
            foreach (var child in _transform.Children)
                if (child is TranslateTransform shift) shift.BeginAnimation(TranslateTransform.YProperty, null);
            if (_blur != null)
            {
                _blur.BeginAnimation(BlurEffect.RadiusProperty, null);
                if (ReferenceEquals(_element.Effect, _blur)) _element.ClearValue(UIElement.EffectProperty);
            }
            _transform = null;
            _blur = null;
        }
    }

    private static void FeedbackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (element.GetValue(FeedbackStateProperty) is FeedbackState old) old.Detach();
        element.ClearValue(FeedbackStateProperty);
        if ((bool)e.NewValue) element.SetValue(FeedbackStateProperty, new FeedbackState(element));
    }

    // Applied to the template border, not the button itself: click geometry and Easter-egg transforms remain untouched.
    private sealed class FeedbackState
    {
        private static readonly DependencyPropertyDescriptor Pressed =
            DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(ButtonBase));
        private readonly FrameworkElement _surface;
        private ButtonBase? _button;
        private ScaleTransform? _scale;
        private int _generation;
        public FeedbackState(FrameworkElement surface)
        {
            _surface = surface;
            surface.Loaded += Loaded;
            surface.Unloaded += Unloaded;
            if (surface.IsLoaded) Loaded(surface, new RoutedEventArgs());
        }
        private void Loaded(object sender, RoutedEventArgs e)
        {
            if (_button != null || _surface.TemplatedParent is not ButtonBase button ||
                _surface.ReadLocalValue(UIElement.RenderTransformProperty) != DependencyProperty.UnsetValue ||
                !_surface.RenderTransform.Value.IsIdentity) return;
            _button = button;
            _scale = new ScaleTransform(1, 1);
            _surface.SetValue(UIElement.RenderTransformProperty, _scale);
            _surface.SizeChanged += SizeChanged;
            SizeChanged(null, null);
            button.MouseEnter += PointerChanged;
            button.MouseLeave += PointerChanged;
            button.IsEnabledChanged += EnabledChanged;
            Pressed.AddValueChanged(button, PressedChanged);
            SystemParameters.StaticPropertyChanged += SettingsChanged;
        }
        private void SizeChanged(object? sender, SizeChangedEventArgs? e)
        {
            if (_scale == null) return;
            _scale.CenterX = _surface.ActualWidth / 2;
            _scale.CenterY = _surface.ActualHeight / 2;
        }
        private void PointerChanged(object sender, MouseEventArgs e) => Update();
        private void EnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => Update();
        private void PressedChanged(object? sender, EventArgs e) => Update();
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => _surface.Dispatcher.InvokeAsync(Update);
        private void Update()
        {
            if (_button == null || _scale == null) return;
            int token = ++_generation;
            double current = _scale.ScaleX;
            double target = !Enabled || !_button.IsEnabled ? 1 : _button.IsPressed ? 0.975 : _button.IsMouseOver ? 1.012 : 1;
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _scale.ScaleX = _scale.ScaleY = target;
            if (!Enabled || !_button.IsEnabled) return;
            var animation = Tween(current, target, _button.IsPressed ? 70 : MotionPolicy.FeedbackMs);
            animation.Completed += (_, _) =>
            {
                if (token != _generation || _scale == null) return;
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation, HandoffBehavior.SnapshotAndReplace);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation, HandoffBehavior.SnapshotAndReplace);
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            ++_generation;
            if (_button == null) return;
            _button.MouseEnter -= PointerChanged;
            _button.MouseLeave -= PointerChanged;
            _button.IsEnabledChanged -= EnabledChanged;
            Pressed.RemoveValueChanged(_button, PressedChanged);
            SystemParameters.StaticPropertyChanged -= SettingsChanged;
            _surface.SizeChanged -= SizeChanged;
            if (_scale != null)
            {
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                if (ReferenceEquals(_surface.RenderTransform, _scale)) _surface.ClearValue(UIElement.RenderTransformProperty);
            }
            _button = null;
            _scale = null;
        }
        public void Detach()
        {
            Unloaded(_surface, new RoutedEventArgs());
            _surface.Loaded -= Loaded;
            _surface.Unloaded -= Unloaded;
        }
    }

    public static void SetModalBackdrop(FrameworkElement surface, bool open)
    {
        // Replacing an already-open dialog must not flash the backdrop back to sharp.
        if (open && surface.GetValue(BackdropStateProperty) is BackdropState) return;
        if (surface.GetValue(BackdropStateProperty) is BackdropState old) old.Detach();
        surface.ClearValue(BackdropStateProperty);
        if (open) surface.SetValue(BackdropStateProperty, new BackdropState(surface));
    }

    private sealed class BackdropState
    {
        private readonly FrameworkElement _surface;
        private readonly Window? _window;
        private BlurEffect? _blur;
        public BackdropState(FrameworkElement surface)
        {
            _surface = surface;
            _window = Window.GetWindow(surface);
            surface.Unloaded += Unloaded;
            surface.SizeChanged += SizeChanged;
            SystemParameters.StaticPropertyChanged += SettingsChanged;
            RenderCapability.TierChanged += TierChanged;
            if (_window != null) _window.DpiChanged += DpiChanged;
            Update();
        }
        private void QueueUpdate() => _surface.Dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(_surface.GetValue(BackdropStateProperty), this)) Update();
        });
        private void SettingsChanged(object? sender, PropertyChangedEventArgs e) => QueueUpdate();
        private void TierChanged(object? sender, EventArgs e) => QueueUpdate();
        private void DpiChanged(object sender, DpiChangedEventArgs e) => QueueUpdate();
        private void SizeChanged(object sender, SizeChangedEventArgs e) => Update();
        private void Unloaded(object sender, RoutedEventArgs e) => SetModalBackdrop(_surface, false);
        private void Update()
        {
            if (!CanBlur(_surface)) { Clear(); return; }
            if (_blur != null || _surface.Effect != null ||
                _surface.ReadLocalValue(UIElement.EffectProperty) != DependencyProperty.UnsetValue) return;
            _blur = new BlurEffect { Radius = 6, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            _surface.SetValue(UIElement.EffectProperty, _blur);
            var animation = Tween(0, 6, 160);
            var effect = _blur;
            animation.Completed += (_, _) => effect.BeginAnimation(BlurEffect.RadiusProperty, null);
            effect.BeginAnimation(BlurEffect.RadiusProperty, animation);
        }
        private void Clear()
        {
            if (_blur == null) return;
            _blur.BeginAnimation(BlurEffect.RadiusProperty, null);
            if (ReferenceEquals(_surface.Effect, _blur)) _surface.ClearValue(UIElement.EffectProperty);
            _blur = null;
        }
        public void Detach()
        {
            Clear();
            _surface.Unloaded -= Unloaded;
            _surface.SizeChanged -= SizeChanged;
            SystemParameters.StaticPropertyChanged -= SettingsChanged;
            RenderCapability.TierChanged -= TierChanged;
            if (_window != null) _window.DpiChanged -= DpiChanged;
        }
    }
}
