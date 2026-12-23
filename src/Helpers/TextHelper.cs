using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NingLauncher.Helpers;

public static class TextHelper
{
    public static bool IsReversed { get; private set; }

    private static readonly ConditionalWeakTable<TextBlock, string> _tbOriginals = new();
    private static readonly ConditionalWeakTable<ContentPresenter, string> _cpOriginals = new();

    static TextHelper()
    {
        EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
        EventManager.RegisterClassHandler(typeof(ContentPresenter), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
    }

    public static void SetReversed(bool reversed)
    {
        IsReversed = reversed;
        if (Application.Current.MainWindow != null)
        {
            ToggleVisualTree(Application.Current.MainWindow, reversed);
        }
    }

    public static void ApplyReverseIfNeeded(TextBlock tb)
    {
        if (IsReversed) ApplyReverse(tb);
        else Restore(tb);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb)
        {
            if (IsReversed) ApplyReverse(tb);
            else Restore(tb);
        }
        if (sender is ContentPresenter cp)
        {
            if (IsReversed) ApplyReverse(cp);
            else Restore(cp);
        }
    }

    private static string Reverse(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        char[] charArray = text.ToCharArray();
        Array.Reverse(charArray);
        return new string(charArray);
    }

    private static void ApplyReverse(TextBlock tb)
    {
        if (!_tbOriginals.TryGetValue(tb, out var orig))
        {
            orig = tb.Text;
            _tbOriginals.Add(tb, orig);
        }
        tb.Text = Reverse(orig);
    }

    private static void ApplyReverse(ContentPresenter cp)
    {
        if (cp.Content is string text)
        {
            if (!_cpOriginals.TryGetValue(cp, out var orig))
            {
                orig = text;
                _cpOriginals.Add(cp, orig);
            }
            cp.Content = Reverse(orig);
        }
    }

    private static void Restore(TextBlock tb)
    {
        if (_tbOriginals.TryGetValue(tb, out var orig))
        {
            tb.Text = orig;
        }
    }

    private static void Restore(ContentPresenter cp)
    {
        if (_cpOriginals.TryGetValue(cp, out var orig))
        {
            cp.Content = orig;
        }
    }

    private static void ToggleVisualTree(DependencyObject parent, bool reversed)
    {
        if (parent == null) return;

        if (parent is TextBlock tb)
        {
            if (reversed) ApplyReverse(tb);
            else Restore(tb);
        }
        else if (parent is ContentPresenter cp)
        {
            if (reversed) ApplyReverse(cp);
            else Restore(cp);
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            ToggleVisualTree(VisualTreeHelper.GetChild(parent, i), reversed);
        }
    }
}