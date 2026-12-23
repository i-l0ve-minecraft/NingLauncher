using System;
using System.Windows.Input;

namespace NingLauncher.Services;

/// <summary>
/// Пасхалки лаунчера. Включаются сами, но для проверок и скриншотов их можно
/// выключить (<c>NINGLAUNCHER_EGG=off</c>) или подменить дату 1 апреля
/// (<c>NINGLAUNCHER_EGG=april</c>).
/// </summary>
public static class EasterEggs
{
    private static readonly string Flag =
        (Environment.GetEnvironmentVariable("NINGLAUNCHER_EGG") ?? "").Trim().ToLowerInvariant();

    /// <summary>Все пасхалки включены (по умолчанию).</summary>
    public static bool Enabled => Flag is not ("off" or "none" or "0");

    /// <summary>Отладка: вести себя так, будто сегодня 1 апреля.</summary>
    public static bool ForceApril => Flag is "april" or "aprilfools" or "1april";

    /// <summary>Сегодня первое апреля — день, когда меню живёт своей жизнью.</summary>
    public static bool IsAprilFools(DateTime now) =>
        Enabled && (ForceApril || (now.Month == 4 && now.Day == 1));
}

/// <summary>
/// Код Konami (↑↑↓↓←→←→BA). Не мешает ничему: любая другая клавиша просто
/// сбрасывает прогресс, а совпадение с началом кода начинает его заново.
/// </summary>
public sealed class KonamiCode
{
    private static readonly Key[] Sequence =
    {
        Key.Up, Key.Up, Key.Down, Key.Down, Key.Left, Key.Right, Key.Left, Key.Right, Key.B, Key.A,
    };

    private int _index;

    /// <summary>true — последовательность только что сложилась целиком.</summary>
    public bool Feed(Key key)
    {
        if (key == Sequence[_index])
        {
            _index++;

            if (_index < Sequence.Length) return false;

            _index = 0;
            return true;
        }

        _index = key == Sequence[0] ? 1 : 0;
        return false;
    }

    public void Reset() => _index = 0;
}
