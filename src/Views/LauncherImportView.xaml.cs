using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NingLauncher.Core.Import;
using NingLauncher.Services;
namespace NingLauncher.Views;

public partial class LauncherImportView : UserControl
{
    private readonly Config _cfg;
    private readonly Dictionary<string, ImportCandidate> _candidates = new();
    private readonly List<(ImportCandidate Candidate, CheckBox Box)> _rows = new();
    private readonly List<(ImportParts Part, CheckBox Box)> _parts = new();
    private List<ImportPlan>? _plans;
    private CancellationTokenSource? _work;
    private bool _closeAfterCancel;
    private bool _importedAny;
    private Window? _owner;
    public event Action? CloseRequested;
    public event Action<Instance>? InstanceImported;
    public LauncherImportView(Config cfg)
    {
        InitializeComponent(); _cfg = cfg;
        foreach (var (part, text) in new[] { (ImportParts.Settings, "Настройки / RAM"), (ImportParts.Mods, "Моды"),
            (ImportParts.Config, "Конфиги / скрипты модов"), (ImportParts.Worlds, "Миры"), (ImportParts.Resources, "Ресурспаки / шейдеры"),
            (ImportParts.Screenshots, "Скриншоты"), (ImportParts.Servers, "Список серверов") })
        {
            var box = new CheckBox { Content = text, IsChecked = true, Margin = new Thickness(0, 0, 16, 8) };
            box.SetResourceReference(ForegroundProperty, "Text");
            box.Checked += (_, _) => InvalidatePlan(); box.Unchecked += (_, _) => InvalidatePlan();
            _parts.Add((part, box)); PartChoices.Children.Add(box);
        }
        Loaded += (_, _) =>
        {
            _owner = Window.GetWindow(this);
            if (_owner != null) { _owner.SizeChanged += OwnerSizeChanged; ResizeViewport(); }
        };
        Unloaded += (_, _) => { if (_owner != null) _owner.SizeChanged -= OwnerSizeChanged; _owner = null; };
        Loaded += async (_, _) => { if (_candidates.Count == 0 && _work == null) await ScanAsync(LauncherDiscovery.DefaultRoots(AppContext.BaseDirectory)); };
    }
    private void OwnerSizeChanged(object sender, SizeChangedEventArgs e) => ResizeViewport();
    private void ResizeViewport() => DialogViewport.MaxHeight = Math.Clamp((_owner?.ActualHeight ?? 702) - 72, 200, 630);
    private void InvalidatePlan() { _plans = null; ImportButton.Content = "Проверить выбор"; }
    private void Render()
    {
        CandidateRows.Children.Clear(); _rows.Clear();
        foreach (var c in _candidates.Values.OrderBy(x => x.Launcher).ThenBy(x => x.Name))
        {
            bool imported = _cfg.Instances.Any(i => i.ImportSourceKey == c.Key);
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = c.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Text = c.Description, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            body.Children.Add(new TextBlock { Text = c.GameDirectory, TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = .7 });
            if (imported || !c.Supported)
                body.Children.Add(new TextBlock { Text = imported ? "Уже импортирована" : c.Problem, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            var box = new CheckBox { Content = body, IsChecked = false, IsEnabled = !imported && c.Supported,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 10) };
            box.SetResourceReference(ForegroundProperty, "Text");
            box.Checked += (_, _) => InvalidatePlan(); box.Unchecked += (_, _) => InvalidatePlan();
            CandidateRows.Children.Add(box); _rows.Add((c, box));
        }
        if (_rows.Count == 0) CandidateRows.Children.Add(new TextBlock { Text = "Поддерживаемые сборки пока не найдены. Можно выбрать папку вручную или пропустить этот шаг.", TextWrapping = TextWrapping.Wrap });
    }
    private void Busy(bool busy, string text)
    {
        SearchButtons.IsEnabled = CandidateRows.IsEnabled = PartChoices.IsEnabled = ImportButton.IsEnabled = !busy;
        CloseButton.Content = busy ? "Отменить" : _importedAny ? "Готово" : "Пропустить"; Status.Text = text; Progress.IsIndeterminate = busy; Progress.Value = 0;
    }
    private async Task ScanAsync(IEnumerable<string> roots)
    {
        if (_work != null) return;
        _work = new(); Busy(true, "Ищу в папках приложений…");
        try
        {
            var result = await Task.Run(() => new LauncherDiscovery().Scan(roots, Paths.AppDir, _work.Token));
            foreach (var c in result.Candidates) _candidates[c.Key] = c;
            InvalidatePlan(); Render();
            Status.Text = $"Найдено сборок: {_candidates.Count}. Отметьте нужные галочками. Поддерживаются Vanilla, Fabric и NeoForge.";
            if (result.Warnings.Count > 0) Status.Text += "\nНе всё удалось проверить:\n" + string.Join("\n", result.Warnings);
        }
        catch (OperationCanceledException) { Status.Text = "Поиск отменён. Ничего не импортировано."; }
        catch (Exception ex) { Status.Text = "Поиск не завершён: " + ex.Message; }
        finally { FinishWork(); }
    }
    private void FinishWork()
    {
        string text = Status.Text; _work?.Dispose(); _work = null; Busy(false, text);
        if (_closeAfterCancel) CloseRequested?.Invoke();
    }
    private async void Rescan_Click(object sender, RoutedEventArgs e)
    { _candidates.Clear(); await ScanAsync(LauncherDiscovery.DefaultRoots(AppContext.BaseDirectory)); }
    private async void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка лаунчера или сборки" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await ScanAsync(new[] { dialog.FolderName });
    }
    public void RequestClose()
    {
        if (_work != null) { _closeAfterCancel = true; _work.Cancel(); Status.Text = "Отменяю операцию и убираю незавершённую копию…"; CloseButton.IsEnabled = false; }
        else CloseRequested?.Invoke();
    }
    private void Close_Click(object sender, RoutedEventArgs e) => RequestClose();
    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) return;
        var selected = _rows.Where(r => r.Box.IsChecked == true && r.Box.IsEnabled).Select(r => r.Candidate).ToList();
        if (selected.Count == 0) { Status.Text = "Отметьте хотя бы одну сборку."; return; }
        ImportParts parts = _parts.Where(p => p.Box.IsChecked == true).Aggregate(ImportParts.None, (sum, p) => sum | p.Part);
        if (parts == ImportParts.None) { Status.Text = "Выберите хотя бы один тип данных."; return; }
        _work = new(); Busy(true, _plans == null ? "Проверяю файлы и считаю размер…" : "Копирую выбранные данные…");
        bool copying = _plans != null; int imported = 0;
        try
        {
            if (_plans == null)
            {
                _plans = await Task.Run(() => selected.Select(c => ImportCopier.Plan(c, parts, _work.Token)).ToList());
                Status.Text = $"Будет создано сборок: {_plans.Count}. Файлов: {_plans.Sum(p => p.Files.Count):N0}, размер: {InstancePack.SizeTextOf(_plans.Sum(p => p.Bytes))}.\n" +
                    "Проверьте выбор и нажмите «Импортировать». Существующие сборки не заменяются; для игры потребуется обычный вход в NingLauncher.";
                ImportButton.Content = "Импортировать";
            }
            else
            {
                var failures = new List<string>();
                foreach (var plan in _plans)
                {
                    _work.Token.ThrowIfCancellationRequested();
                    string name = plan.Candidate.Name; DateTime last = DateTime.MinValue;
                    var progress = new Progress<(long Done, long Total)>(value =>
                    {
                        if (DateTime.UtcNow - last < TimeSpan.FromMilliseconds(150) && value.Done != value.Total) return;
                        last = DateTime.UtcNow; Progress.IsIndeterminate = false;
                        Progress.Value = value.Total == 0 ? 1 : (double)value.Done / value.Total;
                        Status.Text = $"{name}: {InstancePack.SizeTextOf(value.Done)} / {InstancePack.SizeTextOf(value.Total)}";
                    });
                    try
                    {
                        // Copy I/O off the UI thread; commit Config on the dispatcher to avoid concurrent saves.
                        var instance = await LauncherImportService.ImportAsync(plan, _cfg, progress, _work.Token);
                        imported++; _importedAny = true; InstanceImported?.Invoke(instance);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { failures.Add(name + ": " + ex.Message); }
                }
                Status.Text = $"Импортировано сборок: {imported}. Исходные папки не изменены.";
                if (failures.Count > 0) Status.Text += "\nНе удалось перенести:\n" + string.Join("\n", failures);
                InvalidatePlan(); Render();
            }
        }
        catch (OperationCanceledException) { Status.Text = $"Отменено. Завершённых копий: {imported}; незавершённая копия удалена."; }
        catch (Exception ex) { Status.Text = "Перенос не выполнен: " + ex.Message; InvalidatePlan(); }
        finally { if (copying) { InvalidatePlan(); Render(); } FinishWork(); }
    }
}
