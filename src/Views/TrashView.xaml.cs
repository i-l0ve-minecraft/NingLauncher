using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>
/// Модальное окно корзины: список удалённых сборок, восстановление и полная очистка.
/// Живёт внутри MainWindow (ShowModal), отдельных окон не открывает.
/// </summary>
public partial class TrashView : UserControl
{
    private readonly ObservableCollection<TrashEntry> _entries = new();
    private readonly Func<IEnumerable<string>> _takenIds;

    public event Action? CloseRequested;
    public event Action<Instance>? Restored;

    public TrashView(Func<IEnumerable<string>> takenIds)
    {
        InitializeComponent();
        _takenIds = takenIds;
        TrashList.ItemsSource = _entries;
        Reload();
    }

    private void Reload()
    {
        _entries.Clear();
        foreach (var entry in InstanceTrash.List()) _entries.Add(entry);

        bool empty = _entries.Count == 0;
        EmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = !empty;

        long total = _entries.Sum(e => e.Bytes);
        SubtitleText.Text = empty
            ? "Корзина пуста"
            : $"Сборок: {_entries.Count}  ·  занято {InstancePack.SizeTextOf(total)}";
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not TrashEntry entry) return;

        var (instance, error) = InstanceTrash.Restore(entry, _takenIds());

        if (instance == null)
        {
            ErrorText.Text = "Не удалось восстановить: " + (error ?? "неизвестная ошибка");
            return;
        }

        ErrorText.Text = "";
        RestoreMessage ??= "Восстановлен: " + instance.Name;
        Restored?.Invoke(instance);
        Reload();
    }

    /// <summary>Строка для уведомления в главном окне после восстановления.</summary>
    public string? RestoreMessage { get; private set; }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not TrashEntry entry) return;

        var host = Window.GetWindow(this) as MainWindow;
        if (host != null)
        {
            bool ok = await host.ConfirmAsync("Удалить навсегда?",
                $"«{entry.Name}» ({entry.SizeText}) будет удалён с диска без возможности восстановления.",
                "Удалить", "Отмена", danger: true) == true;
            if (!ok) return;
        }

        if (!InstanceTrash.Delete(entry)) ErrorText.Text = "Не удалось удалить папку — возможно, она занята";
        Reload();
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_entries.Count == 0) return;

        var host = Window.GetWindow(this) as MainWindow;
        if (host != null)
        {
            bool ok = await host.ConfirmAsync("Очистить корзину?",
                $"Все {_entries.Count} сборок ({InstancePack.SizeTextOf(_entries.Sum(x => x.Bytes))}) будут удалены с диска.",
                "Очистить", "Отмена", danger: true) == true;
            if (!ok) return;
        }

        int removed = InstanceTrash.Clear();
        ErrorText.Text = removed == 0 ? "Корзина не изменилась" : "";
        Reload();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Paths.TrashDir);
            System.Diagnostics.Process.Start("explorer.exe", Paths.TrashDir);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
