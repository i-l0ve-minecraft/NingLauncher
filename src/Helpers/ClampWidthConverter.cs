using System;
using System.Globalization;
using System.Windows.Data;

namespace NingLauncher.Helpers;

/// <summary>
/// Ширина контента = ширина родителя, но не больше заданного максимума.
/// Нужна, чтобы на 2K/4K мониторах страницы не расползались на всю ширину,
/// а оставались по центру читаемой колонкой.
/// </summary>
public sealed class ClampWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double available = value is double d && !double.IsNaN(d) && !double.IsInfinity(d) ? d : 0;

        double max = double.PositiveInfinity;
        if (parameter is string text &&
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            parsed > 0)
        {
            max = parsed;
        }

        return Math.Max(0, Math.Min(available, max));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
