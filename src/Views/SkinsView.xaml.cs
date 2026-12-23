using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>
/// Библиотека скинов: предпросмотр с вращением, загрузка PNG и применение
/// через официальный API Microsoft. Провайдер вынесен отдельно — сюда же
/// подключится будущий NSkins (скины на сайте NingMine).
/// </summary>
public partial class SkinsView : UserControl
{
    private readonly AuthService _auth;
    private readonly Config _cfg;
    private readonly OfficialSkinProvider _official = new();
    private readonly ObservableCollection<SkinEntry> _entries = new();

    private Account? _account;
    private SkinEntry? _selected;

    private byte[]? _previewBytes;
    private bool _previewSlim;

    private byte[]? _officialBytes;
    private bool _officialSlim;

    private bool _loadingCurrent;

    public SkinsView(ApiClient api, AuthService auth, Config cfg)
    {
        InitializeComponent();
        _auth = auth;
        _cfg = cfg;

        LibraryList.ItemsSource = _entries;

        PreviewViewer.Configure("skin", walk: true, walkSpeed: 1.0, rotate: true, rotateSpeed: 7, size: 0.62);

        Loaded += async (_, _) =>
        {
            LoadLibrary();
            await LoadCurrentAsync();
        };
    }

    /// <summary>Вызывается при смене активного аккаунта в главном окне.</summary>
    public void SetActiveAccount(Account? account)
    {
        if (ReferenceEquals(_account, account)) return;
        _account = account;

        if (IsLoaded) _ = LoadCurrentAsync();
    }

    // --- Библиотека ---

    private void LoadLibrary()
    {
        _entries.Clear();

        foreach (var entry in SkinLibrary.Load())
        {
            entry.Bytes ??= SkinLibrary.ReadBytes(entry);
            if (entry.Bytes != null) entry.Preview ??= SkinPreview.CreateHead(entry.Bytes);
            _entries.Add(entry);
        }

        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        if (EmptyText == null) return;
        EmptyText.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Select_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not SkinEntry entry) return;
        SelectEntry(entry);
    }

    private void SelectEntry(SkinEntry entry)
    {
        foreach (var item in _entries) item.IsSelected = ReferenceEquals(item, entry);
        _selected = entry;

        var bytes = entry.Bytes ??= SkinLibrary.ReadBytes(entry);
        if (bytes == null)
        {
            Notify("Файл скина не найден", true);
            return;
        }

        _previewBytes = bytes;
        _previewSlim = entry.Slim;

        ShowPreview(entry.Name, $"{entry.SourceLabel} · {entry.ModelLabel} · выбрано из библиотеки");
        PreviewViewer.LoadSkinFromBytes(bytes, entry.Slim);
        UpdateButtons();
    }

    private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not SkinEntry entry) return;

        var host = Window.GetWindow(this) as MainWindow;
        if (host != null)
        {
            var answer = await host.ConfirmAsync("Удалить скин?",
                $"«{entry.Name}» будет удалён из библиотеки.", "Удалить", "Отмена", danger: true);
            if (answer != true) return;
        }

        SkinLibrary.Delete(entry);
        _entries.Remove(entry);
        SkinLibrary.SaveIndex(_entries);

        if (ReferenceEquals(_selected, entry))
        {
            _selected = null;
            _previewBytes = _officialBytes;
            _previewSlim = _officialSlim;

            if (_officialBytes != null)
            {
                ShowPreview("Текущий скин Microsoft", $"Microsoft · {(_officialSlim ? "Slim" : "Classic")}");
                PreviewViewer.LoadSkinFromBytes(_officialBytes, _officialSlim);
            }
            else
            {
                PreviewViewer.ShowPlaceholder();
                ShowPreview("Скин не выбран", "Выберите скин из библиотеки");
            }
        }

        UpdateEmptyState();
        UpdateButtons();
    }

    private void Upload_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите PNG-скин",
            Filter = "Скин Minecraft (*.png)|*.png",
            Multiselect = true,
        };

        if (dialog.ShowDialog() != true) return;

        bool slim = SlimCheck.IsChecked == true;
        int added = 0;

        foreach (var file in dialog.FileNames)
        {
            try
            {
                var bytes = File.ReadAllBytes(file);

                if (!SkinLibrary.IsValidSkin(bytes))
                {
                    Notify($"«{Path.GetFileName(file)}» не похож на скин 64×64 или 64×32", true);
                    continue;
                }

                var entry = SkinLibrary.Add(bytes, Path.GetFileNameWithoutExtension(file), slim);
                _entries.Insert(0, entry);
                added++;

                // Сразу показываем последний загруженный.
                foreach (var item in _entries) item.IsSelected = ReferenceEquals(item, entry);
                _selected = entry;
                _previewBytes = bytes;
                _previewSlim = slim;
                ShowPreview(entry.Name, $"файл · {entry.ModelLabel} · выбрано из библиотеки");
                PreviewViewer.LoadSkinFromBytes(bytes, slim);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Notify($"Не удалось загрузить {Path.GetFileName(file)}: {ex.Message}", true);
            }
        }

        if (added > 0)
        {
            SkinLibrary.SaveIndex(_entries);
            Notify(added == 1 ? "Скин добавлен в библиотеку" : $"Добавлено скинов: {added}");
        }

        UpdateEmptyState();
        UpdateButtons();
    }

    // --- Текущий скин Microsoft ---

    private async Task LoadCurrentAsync()
    {
        if (_loadingCurrent) return;

        if (_account is not { Type: "microsoft" })
        {
            _officialBytes = null;

            // Без Microsoft показываем скин из библиотеки, чтобы страница не была пустой.
            if (_entries.Count > 0)
            {
                SelectEntry(_entries[0]);
                SetStatus("Войдите через Microsoft, чтобы применить скин на аккаунт.");
            }
            else
            {
                PreviewViewer.ShowPlaceholder();
                ShowPreview("Скин недоступен", "Войдите через Microsoft или загрузите PNG в библиотеку");
            }

            UpdateButtons();
            return;
        }

        _loadingCurrent = true;
        SetStatus("Загружаю текущий скин…");

        try
        {
            var skin = await _official.GetCurrentAsync(_account);

            if (skin == null)
            {
                _officialBytes = null;

                if (_entries.Count > 0)
                {
                    SelectEntry(_entries[0]);
                }
                else
                {
                    PreviewViewer.ShowPlaceholder();
                    ShowPreview("У аккаунта нет скина", "Можно загрузить свой PNG и применить");
                }

                SetStatus("");
                UpdateButtons();
                return;
            }

            _officialBytes = skin.Png;
            _officialSlim = skin.Slim;

            // Не перебиваем выбор из библиотеки, если пользователь уже что-то выбрал.
            if (_selected == null)
            {
                _previewBytes = skin.Png;
                _previewSlim = skin.Slim;
                PreviewViewer.LoadSkinFromBytes(skin.Png, skin.Slim);
                ShowPreview("Текущий скин Microsoft", $"Microsoft · {(skin.Slim ? "Slim" : "Classic")}");
            }

            SetStatus("");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus(ex.Message, error: true);
        }
        finally
        {
            _loadingCurrent = false;
            UpdateButtons();
        }
    }

    private async void RefreshCurrent_Click(object sender, RoutedEventArgs e) => await LoadCurrentAsync();

    private void SaveCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (_account is not { Type: "microsoft" } || _officialBytes == null)
        {
            Notify("Сначала войдите через Microsoft и загрузите скин аккаунта", true);
            return;
        }

        var entry = SkinLibrary.Add(_officialBytes, $"Скин {_account.Name}", _officialSlim, source: "mojang");
        _entries.Insert(0, entry);
        SkinLibrary.SaveIndex(_entries);

        foreach (var item in _entries) item.IsSelected = ReferenceEquals(item, entry);
        _selected = entry;
        _previewBytes = entry.Bytes;
        _previewSlim = entry.Slim;

        ShowPreview(entry.Name, "Mojang · сохранён в библиотеку");
        UpdateEmptyState();
        UpdateButtons();
        Notify("Текущий скин сохранён в библиотеку");
    }

    private bool _applying;

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_account is not { Type: "microsoft" })
        {
            Notify("Применение скина доступно только для аккаунта Microsoft", true);
            return;
        }

        if (_selected == null || _previewBytes == null)
        {
            Notify("Выберите скин в библиотеке", true);
            return;
        }

        if (_applying) return;
        _applying = true;
        var account = _account;
        ApplyButton.IsEnabled = false;
        Notify($"Применяю скин «{_selected.Name}»…");

        try
        {
            await _official.ApplyAsync(account, _previewBytes, _previewSlim);
            Notify($"Скин применён к {account.Name}. В игре он появится после перезахода.");
            SetStatus("Скин применён на аккаунт Microsoft", error: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Не удалось применить скин", true, ex.Message);
            SetStatus(ex.Message, error: true);
        }
        finally
        {
            _applying = false;
            UpdateButtons();
        }
    }

    // --- Вспомогательное ---

    private void ShowPreview(string name, string meta)
    {
        CurrentName.Text = name;
        CurrentMeta.Text = meta;
    }

    private void SetStatus(string text, bool error = false)
    {
        if (StatusText == null) return;

        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "Danger" : "Muted");
    }

    private void UpdateButtons()
    {
        bool microsoft = _account is { Type: "microsoft" };
        ApplyButton.IsEnabled = !_applying && microsoft && _selected != null && _previewBytes != null;
        SaveCurrentButton.IsEnabled = microsoft && _officialBytes != null;
    }

    private void Notify(string text, bool error = false, string? details = null) =>
        (Window.GetWindow(this) as MainWindow)?.ShowNotification(text, error, details);
}
