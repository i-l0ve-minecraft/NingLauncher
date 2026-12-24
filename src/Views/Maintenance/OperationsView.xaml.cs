using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NingLauncher.Services;
namespace NingLauncher.Views;
public partial class OperationsView : UserControl
{
    private readonly Config _cfg;
    private readonly Action _changed;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? _operation;
    private List<HealthItem> _health = new();
    private CrashFinding? _crash;
    private List<StorageItem> _storage = new();
    public static bool MaintenanceBusy { get; private set; }
    private Instance? Selected => InstanceBox.SelectedItem as Instance;
    private MainWindow? Host => Window.GetWindow(this) as MainWindow;
    public OperationsView(Config cfg, Action changed)
    {
        InitializeComponent(); _cfg = cfg; _changed = changed; LoadValues();
        _timer.Tick += (_, _) => RefreshDownloads();
        Loaded += (_, _) => { InstanceBox.ItemsSource = _cfg.Instances.ToArray(); if (InstanceBox.SelectedIndex < 0) InstanceBox.SelectedIndex = 0; RefreshCopies(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }
    private void LoadValues()
    {
        ConsoleCheck.IsChecked = _cfg.ShowGameConsole; LaunchBackup.IsChecked = _cfg.BackupBeforeLaunch; ModBackup.IsChecked = _cfg.BackupBeforeModUpdate;
        OverlayCheck.IsChecked = _cfg.EnableNingOverlay;
        LaunchAction.SelectedIndex = _cfg.OnGameLaunch switch { "nothing" => 1, "close" => 2, _ => 0 };
        ExitAction.SelectedIndex = _cfg.OnGameExit switch { "nothing" => 1, "close" => 2, _ => 0 };
        KeepBox.Text = _cfg.BackupRetention.ToString(); ConfigKeepBox.Text = _cfg.ConfigBackupRetention.ToString(); LimitBox.Text = _cfg.DownloadLimitKiB.ToString();
        AccentBox.Text = _cfg.CustomAccent; BackgroundBox.Text = _cfg.CustomBackground; TextBoxColor.Text = _cfg.CustomText;
    }
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (_operation != null || MaintenanceBusy || Host?.MaintenanceBlocked == true || DownloadManager.Shared.IsBusy)
        { Status.Text = "Дождитесь завершения операции и закройте игру."; return; }
        _operation = new(); MaintenanceBusy = true; InstanceBox.IsEnabled = false; Status.Text = "Выполняется…";
        try { await action(_operation.Token); Status.Text = "Готово."; }
        catch (OperationCanceledException) { Status.Text = "Операция отменена."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _operation.Dispose(); _operation = null; MaintenanceBusy = false; InstanceBox.IsEnabled = true; RefreshCopies(); }
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(KeepBox.Text, out int keep) || keep is < 1 or > 100 || !int.TryParse(ConfigKeepBox.Text, out int configKeep) || configKeep is < 2 or > 100)
        { Status.Text = "Проверьте количество хранимых копий."; return; }
        _cfg.ShowGameConsole = ConsoleCheck.IsChecked == true; _cfg.BackupBeforeLaunch = LaunchBackup.IsChecked == true; _cfg.BackupBeforeModUpdate = ModBackup.IsChecked == true;
        _cfg.BackupRetention = keep; _cfg.ConfigBackupRetention = configKeep; _cfg.EnableNingOverlay = OverlayCheck.IsChecked == true;
        _cfg.OnGameLaunch = LaunchAction.SelectedIndex switch { 1 => "nothing", 2 => "close", _ => "hide" };
        _cfg.OnGameExit = ExitAction.SelectedIndex switch { 1 => "nothing", 2 => "close", _ => "show" };
        _cfg.Save(); _changed(); Status.Text = "Настройки сохранены.";
    }
    private void Limit_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(LimitBox.Text, out int limit) || limit is < 0 or > 1048576) { Status.Text = "Допустимый лимит: 0–1048576 КиБ/с."; return; }
        _cfg.DownloadLimitKiB = limit; DownloadManager.Shared.BytesPerSecondLimit = (long)limit * 1024; _cfg.Save(); Status.Text = "Лимит применён.";
    }
    private void RefreshDownloads()
    {
        var selected = (DownloadsList.SelectedItem as DownloadJob)?.Id;
        var jobs = DownloadManager.Shared.Snapshot().Reverse().ToArray(); DownloadsList.ItemsSource = jobs;
        DownloadsList.SelectedItem = jobs.FirstOrDefault(j => j.Id == selected);
    }
    private void Pause_Click(object sender, RoutedEventArgs e) { (DownloadsList.SelectedItem as DownloadJob)?.Pause(); RefreshDownloads(); }
    private void Resume_Click(object sender, RoutedEventArgs e) { (DownloadsList.SelectedItem as DownloadJob)?.Resume(); RefreshDownloads(); }
    private void Cancel_Click(object sender, RoutedEventArgs e) { (DownloadsList.SelectedItem as DownloadJob)?.Cancel(); RefreshDownloads(); }
    private void Stop_Click(object sender, RoutedEventArgs e) => _operation?.Cancel();
    private void Instance_Changed(object sender, SelectionChangedEventArgs e) { _health.Clear(); HealthList.ItemsSource = null; _crash = null; TrialButton.IsEnabled = false; CrashText.Text = ""; RefreshCopies(); }
    private sealed record CopyChoice(string Path) { public string Name => System.IO.Path.GetFileName(Path); }
    private void RefreshCopies()
    {
        if (_cfg == null) return;
        SnapshotBox.ItemsSource = Selected == null ? Array.Empty<CopyChoice>() : SnapshotStore.List(BackupService.Root(Selected)).Select(p => new CopyChoice(p)).ToArray();
        SnapshotBox.SelectedIndex = 0;
        ConfigSnapshotBox.ItemsSource = ConfigBackupService.List().Select(p => new CopyChoice(p)).ToArray(); ConfigSnapshotBox.SelectedIndex = 0;
    }
    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } instance) return;
        await Run(async ct => { _health = await Task.Run(() => InstanceHealthService.CheckAsync(instance, ct), ct); HealthList.ItemsSource = _health; });
    }
    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } instance || !_health.Any(h => h.Repairable)) { Status.Text = "Сначала выполните проверку. Нет файлов для автоматического ремонта."; return; }
        if (!Confirm("Скачать точные версии файлов с несовпавшим хешем? Текущие файлы сохранятся в backups/instances/.../replaced.")) return;
        await Run(async ct => { await InstanceHealthService.RepairAsync(instance, _health, ct); _health = await Task.Run(() => InstanceHealthService.CheckAsync(instance, ct), ct); HealthList.ItemsSource = _health; });
    }
    private async void Java_Click(object sender, RoutedEventArgs e) { if (Selected is { } i) await Run(async ct => { await JavaRuntimeManager.EnsureAsync(i, _cfg, ct); }); }
    private async void Snapshot_Click(object sender, RoutedEventArgs e) { if (Selected is { } i) await Run(async ct => { await BackupService.CreateAsync(i, ct); }); }
    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } i || SnapshotBox.SelectedItem is not CopyChoice copy || !Confirm("Заменить saves и config выбранным снимком? Перед заменой будет создан снимок текущего состояния.")) return;
        await Run(ct => SnapshotStore.RestoreAsync(i.Dir, BackupService.Root(i), copy.Path, _cfg.BackupRetention, ct));
    }
    private async void RestoreConfig_Click(object sender, RoutedEventArgs e)
    {
        if (ConfigSnapshotBox.SelectedItem is not CopyChoice copy || !Confirm("Восстановить настройки из копии? Аккаунты и список сборок не изменятся.")) return;
        await Run(async ct => { await ConfigBackupService.RestoreAsync(copy.Path, _cfg); LoadValues(); _changed(); });
    }
    private async void Crash_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } i) return;
        await Run(async ct =>
        {
            _crash = await Task.Run(() => CrashRecoveryService.Analyze(i), ct);
            CrashText.Text = _crash.Message + (_crash.Suspects.Length > 0 ? "\nКандидаты: " + string.Join(", ", _crash.Suspects) : "\nТочные имена подозрительных jar в строках ошибок не найдены.");
            TrialButton.IsEnabled = _crash.Suspects.Length > 0;
        });
    }
    private void Trial_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } i || _crash is not { Suspects.Length: > 0 } finding || Host?.MaintenanceBlocked == true || MaintenanceBusy) return;
        if (Confirm("Временно отключить только эти файлы и запустить игру? Возможны ошибки зависимостей. Не открывайте важный мир: отсутствующие моды могут удалить его содержимое.\n\n" + string.Join("\n", finding.Suspects)))
            Host?.LaunchTrial(i, finding.Suspects);
    }
    private async void Storage_Click(object sender, RoutedEventArgs e) => await Run(async ct => { _storage = await Task.Run(() => StorageService.Scan(_cfg), ct); ShowStorage(); });
    private void ShowStorage()
    {
        StorageList.ItemsSource = _storage;
        var sums = new[] { "Моды", "Сборки", "Бэкапы" }.Select(c => _storage.Where(s => s.Category == c).Sum(s => s.Bytes)).ToArray();
        Pie.Values = sums;
        StorageLegend.Text = $"● Моды: {InstancePack.SizeTextOf(sums[0])}\n● Сборки: {InstancePack.SizeTextOf(sums[1])}\n● Бэкапы: {InstancePack.SizeTextOf(sums[2])}\nВсего: {InstancePack.SizeTextOf(sums.Sum())}";
    }
    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _storage.Where(i => i.Selected).ToArray();
        if (chosen.Length == 0 || !Confirm("Удалить безвозвратно:\n" + string.Join("\n", chosen.Select(i => i.Name)) + "\n\nМиры и настройки в отмеченных папках будут потеряны.")) return;
        await Run(async ct => { await Task.Run(() => StorageService.Clean(_cfg, chosen), ct); _storage = await Task.Run(() => StorageService.Scan(_cfg), ct); ShowStorage(); });
    }
    private void Colors_Click(object sender, RoutedEventArgs e)
    {
        if (!ThemeEditor.Valid(AccentBox.Text) || !ThemeEditor.Valid(BackgroundBox.Text) || !ThemeEditor.Valid(TextBoxColor.Text)) { Status.Text = "Используйте #RRGGBB или оставьте поле пустым."; return; }
        _cfg.CustomAccent = AccentBox.Text.Trim(); _cfg.CustomBackground = BackgroundBox.Text.Trim(); _cfg.CustomText = TextBoxColor.Text.Trim(); _cfg.Save(); _changed(); Status.Text = "Цвета применены.";
    }
    private void ResetColors_Click(object sender, RoutedEventArgs e) { AccentBox.Text = BackgroundBox.Text = TextBoxColor.Text = ""; Colors_Click(sender, e); }
    private static bool Confirm(string message) => MessageBox.Show(message, "NingLauncher", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
}
