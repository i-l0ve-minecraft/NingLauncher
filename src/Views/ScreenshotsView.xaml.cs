using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NingLauncher.Core.Gallery;

namespace NingLauncher.Views;

public partial class ScreenshotsView : UserControl
{
    private const int PageSize = 48;
    private static readonly SemaphoreSlim DecodeGate = new(2);
    private readonly ObservableCollection<Instance> _instances;
    private readonly ScreenshotLibrary _library = new(Path.Combine(Paths.AppDir, "screenshot-favorites.json"));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<ScreenshotEntry> _items = Array.Empty<ScreenshotEntry>();
    private CancellationTokenSource? _scan, _images;
    private int _page;
    private bool _changingFolders, _scanning;
    private string _warnings = "";
    private sealed record FolderOption(string? Id, string Label);

    public ScreenshotsView(ObservableCollection<Instance> instances)
    {
        InitializeComponent();
        _instances = instances;
        Loaded += async (_, _) => { await RefreshAsync(); _timer.Start(); };
        Unloaded += (_, _) => { _timer.Stop(); _scan?.Cancel(); _images?.Cancel(); };
        _timer.Tick += async (_, _) => await RefreshAsync(false);
    }

    private async Task RefreshAsync(bool force = true)
    {
        if (_scanning || !IsLoaded) return;
        _scanning = true;
        _scan?.Cancel(); _scan?.Dispose(); _scan = new();
        var ct = _scan.Token;
        var folders = _instances.Select(i => new ScreenshotFolder(i.Id, i.Name, Path.Combine(i.Dir, "screenshots"))).ToArray();
        try
        {
            if (force) Status.Text = "Читаю папки скриншотов…";
            var result = await Task.Run(() => _library.Scan(folders, ct), ct);
            if (ct.IsCancellationRequested || !IsLoaded) return;
            var selected = (Folders.SelectedItem as FolderOption)?.Id;
            var options = new[] { new FolderOption(null, "Все") }.Concat(folders.Select(f =>
                new FolderOption(f.Id, folders.Count(x => x.Name == f.Name) > 1 ? $"{f.Name} · {f.Id}" : f.Name))).ToArray();
            bool changedFolders = Folders.ItemsSource is not FolderOption[] previous || !previous.SequenceEqual(options);
            if (changedFolders)
            {
                _changingFolders = true;
                Folders.ItemsSource = options;
                Folders.SelectedItem = options.FirstOrDefault(x => x.Id == selected) ?? options[0];
                _changingFolders = false;
            }
            var current = _library.WithCurrentFavorites(result.Items);
            bool changed = !_items.SequenceEqual(current);
            _items = current;
            _warnings = string.Join(" · ", result.Warnings);
            if (force || changed || changedFolders) await RenderAsync(); else UpdateStatus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status.Text = "Не удалось прочитать галерею. Нажмите «Обновить»."; Log.Error(ex); }
        finally { _scanning = false; }
    }

    private ScreenshotEntry[] Filtered() => _items.Where(x => (Folders.SelectedItem as FolderOption)?.Id is not string id || x.InstanceId == id).ToArray();
    private void UpdateStatus()
    {
        int count = Filtered().Length;
        Status.Text = (count == 0 ? "В этой папке пока нет скриншотов. Сделайте снимок в игре клавишей F2." : $"Снимков: {count} · избранное сверху, затем новые")
            + (string.IsNullOrEmpty(_warnings) ? "" : "\n" + _warnings);
    }
    private async Task RenderAsync()
    {
        _images?.Cancel(); _images?.Dispose(); _images = new();
        var ct = _images.Token;
        var entries = Filtered();
        int pages = Math.Max(1, (entries.Length + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        var cards = entries.Skip(_page * PageSize).Take(PageSize).Select(e => new Card(e)).ToArray();
        Gallery.ItemsSource = cards;
        Previous.IsEnabled = _page > 0; Next.IsEnabled = _page + 1 < pages;
        PageLabel.Text = $"{_page + 1} / {pages}";
        UpdateStatus();
        // Bounded thumbnail decoding, off the UI thread, no original file locks retained.
        foreach (var card in cards)
        {
            if (ct.IsCancellationRequested) return;
            var image = await LoadImageAsync(card.Entry.Path, 440, ct);
            if (ct.IsCancellationRequested) return;
            card.SetImage(image);
        }
    }
    internal static async Task<BitmapSource?> LoadImageAsync(string path, int width, CancellationToken ct)
    {
        bool acquired = false;
        try
        {
            await DecodeGate.WaitAsync(ct); acquired = true;
            return await Task.Run(() => LoadImage(path, width), ct);
        }
        catch (OperationCanceledException) { return null; }
        finally { if (acquired) DecodeGate.Release(); }
    }
    internal static BitmapSource? LoadImage(string path, int width)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 100 * 1024 * 1024) return null;
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || frame.PixelWidth > 32768 || frame.PixelHeight > 32768
                || (long)frame.PixelWidth * frame.PixelHeight > 128_000_000) return null;
            bool portrait = frame.PixelHeight > frame.PixelWidth;
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (portrait) bitmap.DecodePixelHeight = width; else bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return null; }
    }
    private async void Folder_Changed(object sender, SelectionChangedEventArgs e)
    { if (_changingFolders || !IsLoaded) return; _page = 0; GalleryScroll.ScrollToTop(); await RenderAsync(); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Previous_Click(object sender, RoutedEventArgs e) { _page--; GalleryScroll.ScrollToTop(); await RenderAsync(); }
    private async void Next_Click(object sender, RoutedEventArgs e) { _page++; GalleryScroll.ScrollToTop(); await RenderAsync(); }
    private async void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ScreenshotEntry entry) return;
        try
        {
            _library.SetFavorite(entry.Key, !entry.IsFavorite);
            _items = ScreenshotLibrary.Order(_items.Select(x => x.Key == entry.Key ? x with { IsFavorite = !entry.IsFavorite } : x)).ToArray();
            _page = 0; GalleryScroll.ScrollToTop(); await RenderAsync();
        }
        catch (Exception ex) { Status.Text = "Не удалось сохранить избранное: " + ex.Message; }
    }
    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ScreenshotEntry entry) Reveal(entry.Path);
    }
    private void Reveal(string path)
    {
        try
        {
            if (!File.Exists(path)) { Status.Text = "Файл был перемещён или удалён. Обновите галерею."; return; }
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception) { Status.Text = "Не удалось открыть Проводник."; }
    }
    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ScreenshotEntry entry) return;
        var viewer = new ScreenshotPreview(Filtered(), entry, Reveal) { Owner = Window.GetWindow(this) };
        viewer.ShowDialog();
    }

    private sealed class Card(ScreenshotEntry entry) : INotifyPropertyChanged
    {
        public ScreenshotEntry Entry { get; } = entry;
        public string Heart => Entry.IsFavorite ? "♥" : "♡";
        public string FavoriteLabel => (Entry.IsFavorite ? "Убрать из избранного: " : "В избранное: ") + Entry.FileName;
        public string PreviewLabel => "Открыть скриншот " + Entry.FileName;
        public BitmapSource? Thumbnail { get; private set; }
        public string ImageStatus { get; private set; } = "Загрузка…";
        public event PropertyChangedEventHandler? PropertyChanged;
        public void SetImage(BitmapSource? image)
        { Thumbnail = image; ImageStatus = image == null ? "Не удалось прочитать изображение" : ""; PropertyChanged?.Invoke(this, new(null)); }
    }
}

internal sealed class ScreenshotPreview : Window
{
    private readonly ScreenshotEntry[] _items;
    private int _index, _generation;
    private CancellationTokenSource? _load;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _caption = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    private readonly Button _previous = new() { Content = "← Назад", Margin = new Thickness(6) };
    private readonly Button _next = new() { Content = "Далее →", Margin = new Thickness(6) };
    public ScreenshotPreview(ScreenshotEntry[] items, ScreenshotEntry selected, Action<string> reveal)
    {
        _items = items; _index = Array.FindIndex(items, x => x.Key == selected.Key);
        Width = 1080; Height = 760; MinWidth = 480; MinHeight = 360; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Bg"); _caption.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var root = new DockPanel { Margin = new Thickness(12) };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var close = new Button { Content = "Закрыть · Esc", Margin = new Thickness(6), IsCancel = true };
        var path = new Button { Content = "Показать файл", Margin = new Thickness(6) };
        foreach (var b in new[] { _previous, path, _next, close }) { b.SetResourceReference(StyleProperty, "GhostButton"); buttons.Children.Add(b); }
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        DockPanel.SetDock(_caption, Dock.Top); root.Children.Add(_caption); root.Children.Add(_image); Content = root;
        _previous.Click += async (_, _) => { _index--; await ShowImage(); };
        _next.Click += async (_, _) => { _index++; await ShowImage(); };
        close.Click += (_, _) => Close(); path.Click += (_, _) => reveal(_items[_index].Path);
        Loaded += async (_, _) => { close.Focus(); await ShowImage(); };
        Closed += (_, _) => { _generation++; _load?.Cancel(); _load?.Dispose(); _image.Source = null; };
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Left && _index > 0) { _index--; e.Handled = true; await ShowImage(); }
            else if (e.Key == Key.Right && _index + 1 < _items.Length) { _index++; e.Handled = true; await ShowImage(); }
        };
    }
    private async Task ShowImage()
    {
        _load?.Cancel(); _load?.Dispose(); _load = new();
        int generation = ++_generation;
        var item = _items[_index]; Title = item.FileName + " — " + item.InstanceName;
        _previous.IsEnabled = _index > 0; _next.IsEnabled = _index + 1 < _items.Length;
        _image.Source = null; _caption.Text = "Загрузка…";
        var image = await ScreenshotsView.LoadImageAsync(item.Path, 2560, _load.Token);
        if (generation != _generation) return;
        _image.Source = image;
        _caption.Text = image == null ? "Изображение повреждено, недоступно или слишком велико. Оригинал можно найти кнопкой «Показать файл»." : item.FileName + " · " + item.InstanceName;
    }
}
