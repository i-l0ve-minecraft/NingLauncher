using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class HomeView : UserControl
{
    /// <summary>Сколько нажатий «Играть» терпит кнопка, прежде чем сдвинуться.</summary>
    private const int PlayClicksForJoke = 10;

    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private ObservableCollection<Instance> _instances;
    private readonly ApiClient _api;
    private readonly WebSocketService _ws;
    private readonly AuthService _auth;
    private readonly Config _cfg;
    private bool _ready;

    // Пасхалка «10 кликов по Играть»: сдвиг кнопки и всплывающая подсказка.
    private readonly TranslateTransform _playShift = new();
    private readonly DispatcherTimer _playJokeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private int _playClicks;
    private ToolTip? _playJokeTip;

    public event Action<Instance>? PlayRequested;
    public event Action<Instance>? InstanceOpenRequested;
    public event Action? AddInstanceRequested;
    public event Action? LoginRequested;

    public HomeView(ObservableCollection<Instance> instances, ApiClient api, WebSocketService ws, AuthService auth, Config cfg)
    {
        InitializeComponent();
        _instances = instances;
        _api = api;
        _ws = ws;
        _auth = auth;
        _cfg = cfg;

        InstanceBox.ItemsSource = _instances;
        LibraryList.ItemsSource = _instances;

        // Кнопка «Играть» умеет съезжать в сторону (пасхалка), поэтому трансформация своя.
        PlayButton.RenderTransform = _playShift;
        _playJokeTimer.Tick += (_, _) => ResetPlayButton();
        _instances.CollectionChanged += (_, _) => { UpdateListVisibility(); UpdateHero(); };
        UpdateListVisibility();
        UpdateHero();

        _statusTimer.Tick += async (_, _) => await RefreshServerAsync();

        Loaded += async (_, _) =>
        {
            Subscribe();
            _statusTimer.Start();
            await RefreshServerAsync();
            await LoadNewsAsync();
            await LoadOnlineAsync(); // Первичная загрузка онлайна через API
            await RefreshSkinAsync();
        };

        Unloaded += (_, _) =>
        {
            _statusTimer.Stop();
            ResetPlayButton();
            Unsubscribe();
        };

        _ready = true;
    }

    // Подписки живут ровно столько, сколько страница в дереве: Loaded/Unloaded
    // вызываются при каждом переключении вкладок, поэтому подписываемся симметрично.
    private void Subscribe()
    {
        Unsubscribe();
        _ws.OnlineUpdated += OnOnlineUpdated;
        _ws.ConnectionChanged += OnWsConnectionChanged;
        _ws.StatusUpdated += OnStatusUpdated;
        _auth.PlayerChanged += OnPlayerChanged;
    }

    private void Unsubscribe()
    {
        _ws.OnlineUpdated -= OnOnlineUpdated;
        _ws.ConnectionChanged -= OnWsConnectionChanged;
        _ws.StatusUpdated -= OnStatusUpdated;
        _auth.PlayerChanged -= OnPlayerChanged;
    }

    private void OnStatusUpdated(string status) =>
        Dispatcher.Invoke(() => StatusLabel.Text = status);

    private void OnPlayerChanged() =>
        Dispatcher.InvokeAsync(async () => await RefreshSkinAsync());

    /// <summary>
    /// Показывает то, что выбрано в настройках: 3D-скин, карточку игрока или голову.
    /// Вызывается и при смене настроек, без перезахода на главную.
    /// </summary>
    public async Task RefreshSkinAsync()
    {
        var player = _auth.CurrentPlayer;
        string mode = string.IsNullOrWhiteSpace(_cfg.SkinDisplay) ? "skin" : _cfg.SkinDisplay;

        SkinViewerCtrl.Configure(mode, _cfg.SkinAnimation, _cfg.SkinWalkSpeed,
            _cfg.SkinRotation, _cfg.SkinRotationSpeed, _cfg.SkinSize);

        if (mode == "card")
        {
            SkinViewerCtrl.SetActive(false);
            SkinViewerCtrl.Visibility = Visibility.Collapsed;
            PlayerCardPanel.Visibility = Visibility.Visible;

            PlayerCardName.Text = player?.Nick ?? "Гость";
            HomePlayerCard.ShowPlayer(player?.Nick);
            return;
        }

        SkinViewerCtrl.SetActive(true);
        PlayerCardPanel.Visibility = Visibility.Collapsed;
        SkinViewerCtrl.Visibility = Visibility.Visible;

        if (player == null)
        {
            SkinViewerCtrl.ShowPlaceholder();
            return;
        }

        await SkinViewerCtrl.LoadSkinAsync(player.Uuid, player.Nick);
    }

    private void OnWsConnectionChanged()
    {
        Dispatcher.Invoke(() =>
        {
            if (_ws.IsConnected)
            {
                OnlineCountText.Foreground = (Brush)FindResource("Accent");
            }
            else
            {
                OnlineCountText.Foreground = (Brush)FindResource("Muted");
                OnlineCountText.Text = "0";
                OnlineList.ItemsSource = null;
            }
        });
    }

    private void OnOnlineUpdated(List<OnlinePlayer> players, int max)
    {
        Dispatcher.Invoke(() =>
        {
            OnlineList.ItemsSource = players;
            OnlineCountText.Text = max > 0 ? $"{players.Count} / {max}" : players.Count.ToString();
        });
    }

    private async Task LoadOnlineAsync()
    {
        try
        {
            var resp = await _api.GetAsync<OnlineResponse>("online");
            OnOnlineUpdated(resp.Players, resp.Max);
        }
        catch (Exception ex)
        {
            Log.Info($"[HomeView] Не удалось загрузить онлайн через REST: {ex.Message}");
        }
    }

    private async Task LoadNewsAsync()
    {
        try
        {
            var news = await _api.GetAsync<List<NewsItem>>("news/latest?count=3");
            NewsList.ItemsSource = news;
        }
        catch { /* Игнорируем, если нет новостей */ }
    }

    public void UpdatePlayButtonState(bool isAuthenticated)
    {
        bool has = _instances.Count > 0;
        PlayButton.IsEnabled = has && isAuthenticated;

        if (!isAuthenticated) HomeHint.Text = "Требуется вход в аккаунт NingSite";
        else if (!has) HomeHint.Text = "Создайте инстанс на вкладке «Инстансы»";
        else HomeHint.Text = ActiveInstance?.HomeMeta ?? "Выберите инстанс";

        UpdateHero();

        // Пустое состояние предлагает только то, чего действительно не хватает.
        if (EmptyLoginButton != null)
            EmptyLoginButton.Visibility = isAuthenticated ? Visibility.Collapsed : Visibility.Visible;
        if (EmptyHomeTitle != null)
            EmptyHomeTitle.Text = isAuthenticated ? "Пока нет ни одной сборки" : "Начните с входа в аккаунт";
        if (EmptyHomeHint != null)
            EmptyHomeHint.Text = isAuthenticated
                ? "Создайте инстанс — моды, миры и настройки будут лежать в его собственной папке."
                : "Аккаунт NingSite нужен для игры на сервере, скинов и загрузки сборок.";
    }

    public Instance? ActiveInstance => InstanceBox.SelectedItem as Instance;

    private void InstanceBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        // Выбранный инстанс запоминаем, иначе после перезапуска открывается первый.
        if (!_ready) return;
        _cfg.ActiveInstance = ActiveInstance?.Id ?? "";
        _cfg.Save();
        UpdateHero();
    }

    private void Home_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AsideColumn == null || Aside == null || MainColumn == null) return;
        bool stacked = ActualWidth < 920;
        AsideColumn.Width = new GridLength(stacked ? 0 : 300);
        Grid.SetColumn(Aside, stacked ? 0 : 1);
        Grid.SetRow(Aside, stacked ? 1 : 0);
        MainColumn.Margin = new Thickness(0, 0, stacked ? 0 : 20, stacked ? 20 : 0);
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveInstance != null) PlayRequested?.Invoke(ActiveInstance);
    }

    /// <summary>
    /// Пасхалка: десять нажатий по «Играть» — кнопка съезжает в сторону и честно
    /// признаётся, что игра уже запускается. Считать щелчки нужно на карточке:
    /// после первого нажатия кнопка блокируется (идёт установка) и событий Click
    /// уже не присылает, а Preview-событие на карточке — присылает.
    /// </summary>
    private void PlayCard_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!EasterEggs.Enabled) return;

        var point = e.GetPosition(PlayButton);
        if (point.X < 0 || point.Y < 0 || point.X > PlayButton.ActualWidth || point.Y > PlayButton.ActualHeight)
            return;

        _playClicks++;
        if (_playClicks < PlayClicksForJoke) return;

        _playClicks = 0;
        ShiftPlayButton();
    }

    private void ShiftPlayButton()
    {
        Log.Info("[Egg] Десять кликов по «Играть»");

        _playShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(10, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });

        PlayButton.ToolTip = "Игра уже запустилась, честно";

        _playJokeTip = new ToolTip
        {
            Content = PlayButton.ToolTip,
            PlacementTarget = PlayButton,
            Placement = PlacementMode.Bottom,
            StaysOpen = true,
        };
        _playJokeTip.IsOpen = true;

        _playJokeTimer.Stop();
        _playJokeTimer.Start();
    }

    /// <summary>Отладка (NINGLAUNCHER_EGG_TEST=play): показать пасхалку без десяти кликов.</summary>
    public void TriggerPlayJoke()
    {
        _playClicks = 0;
        ShiftPlayButton();
    }

    private void ResetPlayButton()
    {
        _playJokeTimer.Stop();
        _playClicks = 0;

        if (_playJokeTip != null)
        {
            _playJokeTip.IsOpen = false;
            _playJokeTip = null;
        }

        _playShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    // --- Клики по карточкам инстансов ---

    private void JumpPlay_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement el && el.Tag is Instance instance)
            PlayRequested?.Invoke(instance);
    }

    private void InstanceRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement el && el.Tag is Instance instance)
            InstanceOpenRequested?.Invoke(instance);
    }

    private void InstanceTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && el.Tag is Instance instance)
            InstanceOpenRequested?.Invoke(instance);
    }

    private void CreateInstance_Click(object sender, RoutedEventArgs e) => AddInstanceRequested?.Invoke();

    private void Login_Click(object sender, RoutedEventArgs e) => LoginRequested?.Invoke();

    private void UpdateListVisibility()
    {
        if (LibraryList == null) return;

        // Пустые списки не должны занимать место и показывать заголовки без содержимого.
        bool has = _instances.Count > 0;

        LibraryList.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (LibrarySection != null) LibrarySection.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (EmptyHomeState != null) EmptyHomeState.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Тема: большой арт на Главной и частицы поверх него.</summary>
    public void ApplyTheme(ThemeInfo theme)
    {
        try
        {
            HeroImage.Source = ThemeCatalog.Hero(theme.Id, 1400);
        }
        catch (Exception ex)
        {
            Log.Info($"[Home] Не удалось загрузить арт темы {theme.Id}: {ex.Message}");
        }

        ConfigureAmbient(theme);
        UpdateHero();
    }

    public void ConfigureAmbient(ThemeInfo theme)
    {
        var seasonOverride = Environment.GetEnvironmentVariable("NINGLAUNCHER_SEASON");
        var season = string.IsNullOrWhiteSpace(seasonOverride) ? _cfg.SeasonalTheme : seasonOverride;
        HeroImage.ParticleMode = Helpers.AmbientPolicy.Resolve(theme.Ambient, _cfg.ThemeParticles, season, DateTime.Now).Particles;
        HeroImage.Animate = _cfg.AnimateWallpaper && theme.Id != "Terminal";
    }

    /// <summary>Подписи на картинке и текст большой кнопки зависят от выбранного инстанса.</summary>
    private void UpdateHero()
    {
        if (HeroTitle == null) return;

        var instance = ActiveInstance;
        if (instance == null)
        {
            HeroChip.Text = "NINGMINE · " + ServerInfo.Address;
            HeroTitle.Text = "NingMine";
            HeroMeta.Text = "Выберите или создайте сборку — и можно играть";
            PlayLabel.Text = "ИГРАТЬ";
            return;
        }

        HeroChip.Text = instance.Subtitle.ToUpperInvariant();
        HeroTitle.Text = instance.Name;
        HeroMeta.Text = instance.LastPlayedAt is { } played
            ? $"Вы играли {HomeAgo(played)} · {instance.Subtitle}"
            : $"{instance.Subtitle} · ещё не запускалась";
        PlayLabel.Text = instance.LastPlayedAt != null ? "ПРОДОЛЖИТЬ" : "ИГРАТЬ";

        HomeHint.Text = !_auth.IsAuthenticated ? "Требуется вход в аккаунт NingSite" : instance.HomeMeta;
    }

    private static string HomeAgo(DateTime when)
    {
        var delta = DateTime.UtcNow - when.ToUniversalTime();
        return delta.TotalMinutes < 2 ? "только что"
            : delta.TotalHours < 1 ? $"{Math.Max(1, (int)delta.TotalMinutes)} мин назад"
            : delta.TotalDays < 1 ? $"{Math.Max(1, (int)delta.TotalHours)} ч назад"
            : delta.TotalDays < 2 ? "вчера"
            : $"{(int)delta.TotalDays} дн назад";
    }

    private async Task RefreshServerAsync()
    {
        var s = await ServerPinger.PingAsync(ServerInfo.Host, ServerInfo.Port);
        if (s.Online)
        {
            StatusDot.Fill = (Brush)FindResource("Accent");
            StatusText.Foreground = (Brush)FindResource("Accent");
            StatusText.Text = "Онлайн";
            HeroStatusDot.Fill = (Brush)FindResource("Accent");
            HeroStatusText.Foreground = (Brush)FindResource("OnImageStrong");
            HeroStatusText.Text = s.MaxPlayers > 0 ? $"Онлайн · {s.Players} / {s.MaxPlayers}" : $"Онлайн · {s.Players}";
            var players = s.MaxPlayers > 0 ? $"Игроков: {s.Players} / {s.MaxPlayers}" : $"Игроков: {s.Players}";
            StatusDetails.Text = $"{players}  ·  {s.PingMs} мс" + (s.Version.Length > 0 ? $"  ·  {s.Version}" : "");
        }
        else
        {
            StatusDot.Fill = (Brush)FindResource("Danger");
            StatusText.Foreground = (Brush)FindResource("Danger");
            StatusText.Text = "Оффлайн";
            HeroStatusDot.Fill = (Brush)FindResource("Danger");
            HeroStatusText.Text = "Сервер оффлайн";
            StatusDetails.Text = "Сервер не отвечает";
        }
    }

    private void CopyAddress_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(ServerInfo.Address); } catch { }
    }

    private class OnlineResponse
    {
        public List<OnlinePlayer> Players { get; set; } = new();
        public int Count { get; set; }
        public int Max { get; set; }
    }
}