using System.Windows;
using System.Windows.Controls;
using NingLauncher.Helpers;

namespace NingLauncher.Controls;

/// <summary>Reuses the current page; rapid navigation replaces the animation, never queues navigation.</summary>
[TemplatePart(Name = "PART_Surface", Type = typeof(Border))]
public sealed class TransitionHost : ContentControl
{
    private FrameworkElement? _surface;
    public static readonly DependencyProperty EntranceProperty = DependencyProperty.Register(
        nameof(Entrance), typeof(EntranceKind), typeof(TransitionHost),
        new PropertyMetadata(EntranceKind.Page, (d, e) =>
        {
            if (((TransitionHost)d)._surface is { } surface) Motion.SetEntrance(surface, (EntranceKind)e.NewValue);
        }));
    public EntranceKind Entrance { get => (EntranceKind)GetValue(EntranceProperty); set => SetValue(EntranceProperty, value); }

    public override void OnApplyTemplate()
    {
        if (_surface != null) Motion.SetEntrance(_surface, EntranceKind.None);
        base.OnApplyTemplate();
        _surface = GetTemplateChild("PART_Surface") as FrameworkElement;
        if (_surface != null) Motion.SetEntrance(_surface, Entrance);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (_surface != null && newContent != null && !ReferenceEquals(oldContent, newContent)) Motion.Replay(_surface);
    }
}
