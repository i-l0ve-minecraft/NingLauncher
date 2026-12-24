using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;
using NingLauncher.Views;

namespace NingLauncher;

public partial class MainWindow : Window
{
    private readonly Config _cfg = Config.Load();
    private readonly ObservableCollection<Instance> _instances = new();
    private readonly ObservableCollection<Account> _accounts = new();

    private readonly ApiClient _api;
    private readonly AuthService _auth;
    private readonly WebSocketService _ws;

    private readonly HomeView _homeView;
    private readonly VersionsView _versionsView;
    private readonly AccountView _accountView;
    private readonly ServerView _serverView;
    private readonly NewsView _newsView;
    private readonly RulesView _rulesView;
    private readonly ChatView _chatView;
    private readonly CosmeticsView _cosmeticsView;
    private readonly SkinsView _skinsView;
    private readonly SettingsView _settingsView;
    private readonly AchievementsView _achievementsView;
    private readonly ScreenshotsView _screenshotsView;
    private readonly AdminView _adminView;

    private InstanceView? _instanceView;
    private Process? _gameProcess;
    private DateTime? _gameStartedAt;
    private string _gameInstanceName = "";
    private bool _handlingUnauthorized;

    private bool _loading = true;
    private bool _navigationHidden;
    private bool _busy;
    private readonly DispatcherTimer _hideStatusTimer;

    // --- Пасхалки (см. Services/EasterEggs.cs) ---
    private readonly KonamiCode _konami = new();
    private readonly DispatcherTimer _discoTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _logoVersionTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _aprilTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly List<RotateTransform> _dancingIcons = new();
    private readonly Random _random = new();
    private int _logoClicks;
    private bool _aprilShuffledOnce;
    private string _versionText = "";
    private string _versionTip = "NingLauncher";

    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (ModalContent.Content is LauncherImportView import)
            { e.Cancel = true; import.RequestClose(); }
        };
        Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged += AmbientSystemChanged;
            ApplySeasonalTheme();
        };
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= AmbientSystemChanged;
        Activated += (_, _) => ApplySeasonalTheme();
        Deactivated += (_, _) => ApplySeasonalTheme();
        StateChanged += (_, _) => ApplySeasonalTheme();

        // Переход со схемы «профили + общий .minecraft» на инстансы versions\<id>.
        // Идемпотентно: на свежей установке просто создаёт папки.
        LayoutMigration.Run(_cfg);
        BackupService.Settings = _cfg;
        BackupService.GameRunning = () => IsGameRunning;
        DownloadManager.Shared.BytesPerSecondLimit = Math.Max(0L, _cfg.DownloadLimitKiB) * 1024;
        foreach (var instance in _cfg.Instances)
            try { CrashRecoveryService.Restore(instance); } catch (Exception ex) { Log.Info("[CrashRecovery] " + ex.Message); }
        Closed += (_, _) => { _ningOverlay?.Dispose(); _launcherTray?.Dispose(); };

        _api = new ApiClient();
        _auth = new AuthService(_api, _cfg);

        // 401 больше не выкидывает из аккаунта: сначала ApiClient пробует продлить сессию.
        _api.ReauthorizeAsync = () => _auth.TrySilentReauthAsync();
        _api.Unauthorized += OnUnauthorized;
        _ws = new WebSocketService();
        SoundService.Initialize(_cfg);

        UiSettings.Enable3D = _cfg.Enable3D;
        UiSettings.EnableGlow = _cfg.EnableGlow;

        VersionLabel.Text = $"v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "3.0"}";
        VersionLabel.ToolTip = "NingLauncher";
        _versionText = VersionLabel.Text;
        _versionTip = VersionLabel.ToolTip as string ?? "NingLauncher";

        // Пасхалки: таймеры дискотеки, «старой версии» и первоапрельского меню.
        _discoTimer.Tick += (_, _) => StopDisco();
        _logoVersionTimer.Tick += (_, _) => RestoreVersionLabel();
        Garland.AllBulbsOff += () =>
            ShowNotification("Все лампочки погасли. Ладно, включаю обратно.");

        ApplyTheme();
        ApplyUiPreferences();
        ApplySeasonalTheme();

        _hideStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _hideStatusTimer.Tick += (_, _) => HideStatus();

        foreach (var a in _cfg.Accounts) _accounts.Add(a);
        foreach (var p in _cfg.Instances) _instances.Add(p);

        AccountBox.ItemsSource = _accounts;

        _homeView = new HomeView(_instances, _api, _ws, _auth, _cfg);
        _homeView.ApplyTheme(ThemeCatalog.Get(_cfg.Theme));
        _versionsView = new VersionsView(_instances, _api);
        _accountView = new AccountView(_api, _auth, _cfg, _accounts);
        _serverView = new ServerView(_api);
        _newsView = new NewsView(_api);
        _rulesView = new RulesView(_api);
        _adminView = new AdminView(_api);
        _chatView = new ChatView(_api, _ws, _auth);
        _cosmeticsView = new CosmeticsView(_api);
        _skinsView = new SkinsView(_api, _auth, _cfg);
        _settingsView = new SettingsView(_cfg);
        _achievementsView = new AchievementsView(_auth, _api);
        _screenshotsView = new ScreenshotsView(_instances);
        _achievementsView.LoginRequested += () => NavAccount.IsChecked = true;
        _homeView.PlayRequested += OnPlayRequested;
        _homeView.InstanceOpenRequested += OpenInstance;
        _homeView.AddInstanceRequested += AddInstance_Click;
        _homeView.LoginRequested += () => NavAccount.IsChecked = true;
        _versionsView.AddInstanceRequested += AddInstance_Click;
        _versionsView.DeleteInstanceRequested += DeleteInstance_Click;
        _versionsView.InstanceSelected += OpenInstance;
        _versionsView.CloneRequested += CloneInstance_Click;
        _versionsView.ExportRequested += ExportInstance_Click;
        _versionsView.ImportRequested += ImportInstance_Click;
        _versionsView.TrashRequested += OpenTrashDialog;
        _versionsView.DiscoverRequested += async () => await ShowLauncherImportAsync();
        _versionsView.ShortcutRequested += CreateDesktopShortcut;

        _accountView.AccountsChanged += () => { AccountBox.SelectedItem = _accounts.FirstOrDefault(a => a.Key == _cfg.ActiveAccount) ?? _accounts.FirstOrDefault(); };
        _accountView.ActiveAccountSelected += (acc) => { AccountBox.SelectedItem = acc; };
        _accountView.AuthStateChanged += () =>
        {
            _auth.LoadAccount(ActiveAccount);
            _accountView.UpdateAuthUI(ActiveAccount);
            UpdateAuthDependencies();
            if (_auth.IsAuthenticated) _ws.Connect(_auth.Token); else _ws.Disconnect();
        };

        _settingsView.ThemeChanged += ApplyTheme;
        _settingsView.SettingsChanged += OnSettingsChanged;

        _serverView.ErrorOccurred += (title, details) => ShowNotification(title, true, details);
        _newsView.ErrorOccurred += (title, details) => ShowNotification(title, true, details);
        _rulesView.ErrorOccurred += (title, details) => ShowNotification(title, true, details);
        _adminView.ErrorOccurred += (title, msg) => ShowNotification(title, true, msg);
        _chatView.ErrorOccurred += (title, msg) => ShowNotification(title, true, msg);
        _cosmeticsView.ErrorOccurred += (title, msg) => ShowNotification(title, true, msg);

        var acc = _accounts.FirstOrDefault(a => a.Key == _cfg.ActiveAccount) ?? _accounts.FirstOrDefault();
        AccountBox.SelectedItem = acc;
        var inst = _instances.FirstOrDefault(p => p.Id == _cfg.ActiveInstance) ?? _instances.FirstOrDefault();
        _homeView.InstanceBox.SelectedItem = inst;

        _loading = false;
        ApplyActive(inst);
        _auth.LoadAccount(acc);
        _skinsView.SetActiveAccount(acc);
        _accountView.UpdateAuthUI(acc);
        UpdateAuthDependencies();

        // Телеметрия: свой id установки + текущий аккаунт для отчётов.
        if (string.IsNullOrWhiteSpace(_cfg.ClientId))
        {
            _cfg.ClientId = Guid.NewGuid().ToString("N");
            _cfg.Save();
        }

        Telemetry.Configure(_api,
            () => (ActiveAccount?.Name ?? "", ActiveAccount?.Uuid ?? ""),
            _cfg.ClientId,
            _cfg.SendErrorReports,
            typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "");

        Loaded += async (_, _) =>
        {
            if (!_cfg.ImportDiscoveryDone) await ShowLauncherImportAsync();
            await CheckLauncherUpdatesAsync();

            // Телеметрия: первый запуск = «скачал лаунчер», дальше — просто запуски.
            bool firstRun = !_cfg.FirstRunDone;

            if (firstRun)
            {
                _cfg.FirstRunDone = true;
                _cfg.Save();
            }

            _ = Telemetry.ReportLauncherStartAsync(firstRun);

            if (!string.IsNullOrEmpty(_cfg.Session.Token))
            {
                await _auth.RefreshAsync();
                var current = ActiveAccount;
                if (current != null && _auth.IsAuthenticated)
                {
                    current.ApiToken = _auth.Token ?? "";
                    current.IsAdmin = _auth.IsAdmin;
                    current.InGamePasswordConfirmed = _auth.InGamePasswordConfirmed;
                    _cfg.Save();
                }
                _accountView.UpdateAuthUI(current);
                UpdateAuthDependencies();
            }

            if (_auth.IsAuthenticated) _ws.Connect(_auth.Token);
            _noticesReady = true;
            UpdateNoticeIdentity();
        };

        InitializeNotices();

        if (_cfg.EasterEggReverse) TextHelper.SetReversed(true);

        // Отладка запуска: NINGLAUNCHER_PLAY=<id или имя инстанса> — сразу нажать «Играть».
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var playTarget = Environment.GetEnvironmentVariable("NINGLAUNCHER_PLAY");
            if (string.IsNullOrWhiteSpace(playTarget)) return;

            var instance = _instances.FirstOrDefault(i => i.Id == playTarget || i.Name == playTarget);
            if (instance != null) OnPlayRequested(instance);
        }), System.Windows.Threading.DispatcherPriority.Background);

        NavHome.IsChecked = true;
        Nav_Checked(this, new RoutedEventArgs());

        // Отладочный переход на нужный экран (используется при проверке интерфейса):
        // NINGLAUNCHER_OPEN=instances | settings | <id или имя инстанса>
        var openTarget = Environment.GetEnvironmentVariable("NINGLAUNCHER_OPEN");
        if (!string.IsNullOrWhiteSpace(openTarget))
        {
            var target = _instances.FirstOrDefault(i => i.Id == openTarget || i.Name == openTarget);
            if (target != null)
            {
                NavVersions.IsChecked = true;
                OpenInstance(target);
            }
            else if (openTarget == "instances") NavVersions.IsChecked = true;
            else if (openTarget == "settings") NavSettings.IsChecked = true;
            else if (openTarget == "account") NavAccount.IsChecked = true;
            else if (openTarget == "screenshots") NavScreenshots.IsChecked = true;
            else if (openTarget == "achievements") NavAchievements.IsChecked = true;
            else if (openTarget == "skins") NavSkins.IsChecked = true;
            else if (openTarget == "cosmetics") NavCosmetics.IsChecked = true;
            else if (openTarget == "chat") NavChat.IsChecked = true;
            else if (openTarget == "news") NavNews.IsChecked = true;
            else if (openTarget == "rules") NavRules.IsChecked = true;
            else if (openTarget == "server") NavServer.IsChecked = true;
            else if (openTarget == "admin") NavAdmin.IsChecked = true;
            else if (openTarget == "new-instance") AddInstance_Click();
            else if (openTarget == "trash") OpenTrashDialog();
            else if (openTarget == "add-account")
            {
                NavAccount.IsChecked = true;
                _accountView.OpenAddAccountDialog();
            }
            else if (openTarget == "change-password")
            {
                NavAccount.IsChecked = true;
                Dispatcher.BeginInvoke(new Action(() => _accountView.OpenChangePasswordDialog()),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            else if (openTarget == "confirm")
            {
                _ = ConfirmAsync("Удалить инстанс?", "ntcn\n\nУдалить папку со всеми модами, мирами и конфигами?\nИли только убрать из списка — папка останется.\n\nC:\\Users\\Asus\\.ninglauncher\\versions\\ntcn",
                    "Удалить папку", "Убрать из списка", cancel: true, danger: true);
            }
        }

        // Отладка: NINGLAUNCHER_AUTH_TEST=grant — проверить запрос пропуска автовхода.
        if (string.Equals(Environment.GetEnvironmentVariable("NINGLAUNCHER_AUTH_TEST"), "grant",
                StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(new Action(async () => await _auth.RequestGameGrantAsync()),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        // Первое апреля: пункты меню перемешиваются сразу и потом каждые пять минут.
        SetupAprilFools();

        // Отладка пасхалок: NINGLAUNCHER_EGG_TEST=konami|logo|play|snow|garland|april
        // показывает эффект сразу, не заставляя кликать по семь раз.
        var eggTest = (Environment.GetEnvironmentVariable("NINGLAUNCHER_EGG_TEST") ?? "").Trim().ToLowerInvariant();
        if (eggTest.Length > 0)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                RunEggSelfTest(eggTest);
            };
            timer.Start();
        }
    }

    private void RunEggSelfTest(string what)
    {
        Log.Info($"[Egg] Самопроверка: {what}");

        switch (what)
        {
            case "konami": StartDisco(); break;
            case "logo": BounceLogo(); ShowOldVersion(); break;
            case "play": _homeView.TriggerPlayJoke(); break;
            case "snow": CatchSnowForSelfTest(); break;
            case "garland": Garland.TurnOffAllForSelfTest(); break;
            case "april": ShuffleNavMenu(); break;
        }
    }

    /// <summary>Самопроверка снега: ищем снежинку сеткой и ловим первую попавшуюся.</summary>
    private void CatchSnowForSelfTest()
    {
        for (double y = 60; y < Snow.ActualHeight; y += 10)
            for (double x = 60; x < Snow.ActualWidth; x += 10)
                if (Snow.TryCatchSnowflake(new Point(x, y))) return;
    }

    private void OpenInstance(Instance instance)
    {
        _instanceView = new InstanceView(instance, _api, _cfg);
        _instanceView.BackRequested += GoToInstances;
        _instanceView.PlayRequested += OnPlayRequested;
        PageHost.Content = _instanceView;
        PageTitle.Text = "Инстансы";
    }

    private void OnSettingsChanged()
    {
        _cfg.Save();

        UiSettings.Enable3D = _cfg.Enable3D;
        UiSettings.EnableGlow = _cfg.EnableGlow;
        SoundService.ApplyVolume(_cfg);
        DownloadManager.Shared.BytesPerSecondLimit = Math.Max(0L, _cfg.DownloadLimitKiB) * 1024;
        ThemeEditor.Apply(_cfg);

        Telemetry.SetEnabled(_cfg.SendErrorReports);
        ApplySeasonalTheme();
        ApplyUiPreferences();
        ApplyBackdrop();

        // Скин на главной должен реагировать на смену настроек сразу, без перезахода.
        _ = _homeView.RefreshSkinAsync();
    }

    private void AmbientSystemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            Dispatcher.InvokeAsync(ApplySeasonalTheme);
    }

    /// <summary>
    /// Снег и гирлянды: режим берём из настроек, а NINGLAUNCHER_SEASON=off|snow|newyear
    /// позволяет посмотреть оформление вне сезона (скриншоты, проверки).
    /// </summary>
    private void ApplySeasonalTheme()
    {
        var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_SEASON");
        var setting = string.IsNullOrWhiteSpace(custom) ? _cfg.SeasonalTheme : custom;
        var theme = ThemeCatalog.Get(_cfg.Theme);
        var ambient = AmbientPolicy.Resolve(theme.Ambient, _cfg.ThemeParticles, setting, DateTime.Now);
        var mode = ambient.Season;
        BackdropImage.ParticleMode = "none";
        ForegroundParticles.Mode = ambient.Particles;
        Application.Current.Resources["ForegroundParticleMode"] = ambient.Particles;
        BackdropImage.Animate = _cfg.AnimateWallpaper && theme.Id != "Terminal";
        _homeView?.ConfigureAmbient(theme);
        // Hide winter decoration while inactive; SnowOverlay stops its clock when hidden.
        if (!AmbientClock.MotionAllowed || !IsActive || WindowState == WindowState.Minimized)
            mode = SeasonMode.Off;

        Snow.Visibility = mode == SeasonMode.Off ? Visibility.Collapsed : Visibility.Visible;
        Snowbanks.Visibility = Snow.Visibility;
        Garland.Visibility = mode == SeasonMode.NewYear ? Visibility.Visible : Visibility.Collapsed;

        Log.Info($"[Season] Оформление: {SeasonalTheme.Describe(mode)} (настройка: {setting})");
    }

    /// <summary>
    /// Сессия истекла. Сначала пробуем молча продлить (пароль сохранён), и только если это
    /// не вышло — просим войти заново. Данные инстансов при этом не трогаются.
    /// </summary>
    private async void OnUnauthorized()
    {
        if (_handlingUnauthorized) return;
        _handlingUnauthorized = true;

        try
        {
            if (await _auth.TrySilentReauthAsync())
            {
                Dispatcher.Invoke(() =>
                {
                    var account = ActiveAccount;
                    _accountView.UpdateAuthUI(account);
                    UpdateAuthDependencies();
                });
                return;
            }

            Dispatcher.Invoke(() =>
            {
                var account = ActiveAccount;
                if (account != null)
                {
                    account.ApiToken = "";
                    account.IsAdmin = false;
                    account.InGamePasswordConfirmed = false;
                }

                _auth.Logout();
                _ws.Disconnect();
                _cfg.Save();

                _accountView.UpdateAuthUI(account);
                UpdateAuthDependencies();
                NavAccount.IsChecked = true;
                ShowNotification("Не удалось продлить вход — введите пароль ещё раз", true);
            });
        }
        finally
        {
            _handlingUnauthorized = false;
        }
    }

    /// <summary>Проверка обновлений на старте (настройка «Автообновление лаунчера»).</summary>
    private async Task CheckLauncherUpdatesAsync()
    {
        if (!_cfg.AutoUpdateLauncher) return;

        var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(3, 0, 0);

        // Маркер от прошлой попытки: либо мы только что обновились, либо замена ещё идёт.
        var marker = UpdateService.CheckMarker(current);
        if (marker.Updated) ShowNotification($"Лаунчер обновлён до {marker.Version}");
        if (marker.Skip) return;

        var info = await UpdateService.CheckAsync();
        Log.Info($"[Update] Проверка: авто={_cfg.AutoUpdateLauncher}, сейчас {current}, " +
                 $"на сервере {(info == null ? "нет данных" : info.Version)}");

        if (info == null) return;
        if (!UpdateService.IsNewer(info.Version, current)) return;

        // Обязательное обновление ставим без вопросов, необязательное — спрашиваем.
        if (!UpdateService.IsRequired(info, current))
        {
            var notes = string.IsNullOrWhiteSpace(info.Notes) ? "" : Environment.NewLine + info.Notes;
            var answer = await ConfirmAsync("Обновление NingLauncher",
                $"Доступна версия {info.Version}.{notes}\n\nЛаунчер скачает обновление, закроется и запустится заново.",
                "Обновить", "Позже");

            if (answer != true) return;
        }

        ShowNotification($"Загрузка обновления {info.Version}…");

        var progress = new Progress<UpdateProgress>(p =>
        {
            ShowNotification($"{p.Message} {(int)Math.Round(p.Fraction * 100)}%");
            SetProgress(p.Fraction);
        });

        var result = await UpdateService.DownloadAndApplyAsync(info, progress);

        if (result.Ok && result.Restarting)
        {
            ShowNotification($"Версия {info.Version} установлена, перезапускаюсь…");
            Application.Current.Shutdown();
            return;
        }

        ShowNotification("Не удалось обновить лаунчер", true, result.Error);
    }

    private IInputElement? _modalReturnFocus;
    private DispatcherOperation? _modalFocusOperation;

    public void ShowModal(UserControl content)
    {
        if (ModalOverlay.Visibility != Visibility.Visible) _modalReturnFocus = Keyboard.FocusedElement;
        _modalFocusOperation?.Abort();
        ModalContent.Content = content;
        ModalOverlay.Visibility = Visibility.Visible;
        ShellLayer.IsEnabled = false;
        BottomBar.IsEnabled = false;
        Motion.SetModalBackdrop(ShellLayer, true);
        _modalFocusOperation = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (ReferenceEquals(ModalContent.Content, content) && ModalOverlay.IsVisible)
                content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }));
    }

    public void CloseModal()
    {
        _modalFocusOperation?.Abort();
        _modalFocusOperation = null;
        // Close synchronously: confirmation callbacks and the next dialog must not race a fade-out.
        ModalOverlay.Visibility = Visibility.Collapsed;
        ModalContent.Content = null;
        Motion.SetModalBackdrop(ShellLayer, false);
        ShellLayer.IsEnabled = true;
        BottomBar.IsEnabled = true;
        if (_modalReturnFocus is UIElement { IsVisible: true, IsEnabled: true } target) target.Focus();
        _modalReturnFocus = null;
    }

    private void ModalOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != ModalOverlay) return;

        // Для подтверждений клик мимо окна = отмена, формы так не закрываем.
        if (ModalContent.Content is LauncherImportView import) import.RequestClose();
        else if (ModalContent.Content is LauncherNoticeView notice) notice.RequestClose();
        else if (ModalContent.Content is ConfirmDialog dialog) dialog.Cancel();
        else CloseModal();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // ↑↑↓↓←→←→BA — пасхалка. Остальные клавиши ведут себя как обычно.
        if (_konami.Feed(e.Key))
        {
            StartDisco();
            return;
        }

        if (e.Key != Key.Escape || ModalOverlay.Visibility != Visibility.Visible) return;

        if (ModalContent.Content is LauncherImportView import) import.RequestClose();
        else if (ModalContent.Content is LauncherNoticeView notice) notice.RequestClose();
        else if (ModalContent.Content is ConfirmDialog dialog) dialog.Cancel();
        else CloseModal();

        e.Handled = true;
    }

    /// <summary>Клик по снежинке превращает её в алмаз (снег мышь не перехватывает, поэтому считаем здесь).</summary>
    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!EasterEggs.Enabled) return;
        if (Snow.Visibility != Visibility.Visible) return;
        if (ModalOverlay.Visibility == Visibility.Visible) return;

        Snow.TryCatchSnowflake(e.GetPosition(Snow));
    }

    // --- Пасхалки ---

    /// <summary>Пасхалка: семь кликов по логотипу — он подпрыгивает, а версия «стареет».</summary>
    private void Logo_Click(object sender, RoutedEventArgs e)
    {
        _navigationHidden = !_navigationHidden;
        UpdateNavigation();
        if (!EasterEggs.Enabled) return;

        _logoClicks++;
        if (_logoClicks < 7) return;

        _logoClicks = 0;
        Log.Info("[Egg] Семь кликов по логотипу");

        SoundService.PlayClick();
        BounceLogo();
        ShowOldVersion();
    }

    private void BounceLogo()
    {
        if (Logo.RenderTransform is not TranslateTransform shift)
        {
            shift = new TranslateTransform();
            Logo.RenderTransform = shift;
        }

        var bounce = new DoubleAnimationUsingKeyFrames();
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(-11, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(330)),
            new BounceEase { Bounces = 1, Bounciness = 3 }));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(-6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(430))));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(590))));

        shift.BeginAnimation(TranslateTransform.YProperty, bounce);
    }

    private void ShowOldVersion()
    {
        VersionLabel.Text = "v1.0 (Win95)";
        VersionLabel.ToolTip = "NingLauncher 1.0 — Windows 95 Edition";

        _logoVersionTimer.Stop();
        _logoVersionTimer.Start();
    }

    private void RestoreVersionLabel()
    {
        _logoVersionTimer.Stop();
        VersionLabel.Text = _versionText;
        VersionLabel.ToolTip = _versionTip;
    }

    /// <summary>Пасхалка Konami: радуга поверх окна и иконки меню в пляс на шесть секунд.</summary>
    private void StartDisco()
    {
        if (!EasterEggs.Enabled) return;

        Log.Info("[Egg] Konami-код");

        Disco.Visibility = Visibility.Visible;

        DiscoSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(3.2)) { RepeatBehavior = RepeatBehavior.Forever });

        DiscoSheet.BeginAnimation(OpacityProperty, new DoubleAnimation(0.08, 0.18, TimeSpan.FromSeconds(0.45))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });

        DanceNavIcons();

        _discoTimer.Stop();
        _discoTimer.Start();

        ShowNotification("↑↑↓↓←→←→BA — дискотека до конца трека");
    }

    private void StopDisco()
    {
        _discoTimer.Stop();

        DiscoSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        DiscoSheet.BeginAnimation(OpacityProperty, null);
        Disco.Visibility = Visibility.Collapsed;

        foreach (var rotate in _dancingIcons) rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _dancingIcons.Clear();

        foreach (var child in NavPanel.Children)
            if (child is FrameworkElement element) element.RenderTransform = Transform.Identity;
    }

    private void DanceNavIcons()
    {
        StopDancingOnly();

        int index = 0;

        foreach (var child in NavPanel.Children)
        {
            if (child is not FrameworkElement nav) continue;

            nav.RenderTransformOrigin = new Point(0.5, 0.5);

            var rotate = new RotateTransform();
            nav.RenderTransform = rotate;

            rotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9 + index * 0.07))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = TimeSpan.FromSeconds(index * 0.05),
                });

            _dancingIcons.Add(rotate);
            index++;
        }
    }

    private void StopDancingOnly()
    {
        foreach (var rotate in _dancingIcons) rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _dancingIcons.Clear();

        foreach (var child in NavPanel.Children)
            if (child is FrameworkElement element) element.RenderTransform = Transform.Identity;
    }

    /// <summary>1 апреля меню перемешивается при запуске и потом каждые пять минут.</summary>
    private void SetupAprilFools()
    {
        if (!EasterEggs.IsAprilFools(DateTime.Now)) return;

        Log.Info("[Egg] 1 апреля: меню будет перемешиваться");

        ShuffleNavMenu();
        _aprilTimer.Tick += (_, _) => ShuffleNavMenu();
        _aprilTimer.Start();
    }

    private void ShuffleNavMenu()
    {
        if (!EasterEggs.Enabled) return;
        if (NavPanel.Children.Count < 3) return;

        var items = NavPanel.Children.Cast<UIElement>().ToList();

        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }

        NavPanel.Children.Clear();
        foreach (var item in items) NavPanel.Children.Add(item);

        Log.Info("[Egg] Пункты меню перемешаны: " +
                 string.Join(", ", items.Select(i => (i as FrameworkElement)?.Name ?? "?")));

        if (_aprilShuffledOnce) return;

        _aprilShuffledOnce = true;
        ShowNotification("Кое-что в меню поменялось. Это не баг — 1 апреля.");
    }

    /// <summary>Внутренний диалог подтверждения (вместо MessageBox). true — да, false — нет, null — отмена.</summary>
    public Task<bool?> ConfirmAsync(string title, string message, string yesText, string? noText = "Нет",
        bool cancel = false, bool danger = false)
    {
        var tcs = new TaskCompletionSource<bool?>();
        var dialog = new ConfirmDialog(title, message, yesText, noText, cancel, danger);

        dialog.Result += result =>
        {
            CloseModal();
            tcs.TrySetResult(result);
        };

        ShowModal(dialog);
        return tcs.Task;
    }

    public Task InfoAsync(string title, string message) =>
        ConfirmAsync(title, message, "Понятно", null);

    /// <summary>Возврат из инстанса к списку. Раньше здесь повторно выставлялся IsChecked,
    /// а так как вкладка уже была выбрана, события Checked не было и ничего не происходило.</summary>
    private void GoToInstances()
    {
        _versionsView.UpdateListState();
        PageHost.Content = _versionsView;
        PageTitle.Text = "Инстансы";
        NavVersions.IsChecked = true;
    }

    public void ShowNotification(string text, bool isError = false, string? details = null)
    {
        Dispatcher.Invoke(() =>
        {
            _hideStatusTimer.Stop();
            NoticeMotion.Show(BottomBar);
            Progress.Visibility = Visibility.Collapsed;
            DetailsBtn.Tag = null;
            StatusLine.Text = text;
            TextHelper.ApplyReverseIfNeeded(StatusLine);

            if (isError)
            {
                StatusIcon.Fill = (Brush)FindResource("Danger");
                DetailsBtn.Visibility = string.IsNullOrEmpty(details) ? Visibility.Collapsed : Visibility.Visible;
                DetailsBtn.Tag = details;
            }
            else
            {
                StatusIcon.Fill = (Brush)FindResource("Accent");
                DetailsBtn.Visibility = Visibility.Collapsed;
                _hideStatusTimer.Start();
            }
        });
    }

    private async void DetailsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string details)
            await InfoAsync("Детали ошибки", details);
    }
    private void CloseStatus_Click(object sender, RoutedEventArgs e) => HideStatus();

    private void HideStatus()
    {
        _hideStatusTimer.Stop();
        NoticeMotion.Hide(BottomBar);
    }

    public void SetProgress(double v)
    {
        Dispatcher.Invoke(() =>
        {
            if (v > 0 && v < 1) { _hideStatusTimer.Stop(); Progress.Visibility = Visibility.Visible; Progress.Value = v; NoticeMotion.Show(BottomBar); }
            else Progress.Visibility = Visibility.Collapsed;
        });
    }

    private void UpdateAuthDependencies()
    {
        UpdateNoticeIdentity();
        // Отладка интерфейса: NINGLAUNCHER_DEV_ADMIN=1 показывает админ-разделы без реального входа.
        bool devAdmin = Environment.GetEnvironmentVariable("NINGLAUNCHER_DEV_ADMIN") == "1";

        bool isAuth = _auth.IsAuthenticated || devAdmin;
        bool isAdmin = _auth.IsAdmin || devAdmin;

        NavVersions.Visibility = isAuth ? Visibility.Visible : Visibility.Collapsed;
        NavChat.Visibility = isAuth ? Visibility.Visible : Visibility.Collapsed;
        NavCosmetics.Visibility = isAuth ? Visibility.Visible : Visibility.Collapsed;
        NavSkins.Visibility = isAuth ? Visibility.Visible : Visibility.Collapsed;
        NavAdmin.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        if (!isAuth)
        {
            if (NavVersions.IsChecked == true || NavChat.IsChecked == true || NavCosmetics.IsChecked == true
                || NavSkins.IsChecked == true || NavAdmin.IsChecked == true) NavHome.IsChecked = true;
        }
        UpdateHomeState();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHost == null || _homeView == null) return;

        if (IsLoaded) SoundService.PlayClick();
        if (NavHome.IsChecked == true) { PageHost.Content = _homeView; PageTitle.Text = "Главная"; }
        else if (NavVersions.IsChecked == true) { _versionsView.UpdateListState(); PageHost.Content = _versionsView; PageTitle.Text = "Инстансы"; }
        else if (NavAccount.IsChecked == true) { PageHost.Content = _accountView; PageTitle.Text = "Аккаунт"; }
        else if (NavServer.IsChecked == true) { _serverView.RefreshData(); PageHost.Content = _serverView; PageTitle.Text = "О сервере"; }
        else if (NavNews.IsChecked == true) { PageHost.Content = _newsView; PageTitle.Text = "Новости"; }
        else if (NavRules.IsChecked == true) { PageHost.Content = _rulesView; PageTitle.Text = "Правила"; }
        else if (NavChat.IsChecked == true) { PageHost.Content = _chatView; PageTitle.Text = "Чат"; }
        else if (NavCosmetics.IsChecked == true) { PageHost.Content = _cosmeticsView; PageTitle.Text = "Косметика"; }
        else if (NavSkins.IsChecked == true) { PageHost.Content = _skinsView; PageTitle.Text = "Скины"; }
        else if (NavScreenshots.IsChecked == true) { PageHost.Content = _screenshotsView; PageTitle.Text = "Скриншоты"; }
        else if (NavAchievements.IsChecked == true) { PageHost.Content = _achievementsView; PageTitle.Text = "Достижения"; }
        else if (NavAdmin.IsChecked == true) { PageHost.Content = _adminView; PageTitle.Text = "Админ-панель"; }
        else if (NavSettings.IsChecked == true) { PageHost.Content = _settingsView; PageTitle.Text = "Настройки"; }

        TextHelper.ApplyReverseIfNeeded(PageTitle);
    }

    private void SetBusy(bool busy) { _busy = busy; UpdateHomeState(); }

    private NingOverlayService? _ningOverlay;
    private LauncherTrayService? _launcherTray;
    private Instance? _gameInstance;
    private string[]? _trialCandidates;
    internal bool MaintenanceBlocked => _busy || IsGameRunning;
    internal void LaunchTrial(Instance instance, string[] files)
    {
        if (MaintenanceBlocked || OperationsView.MaintenanceBusy) return;
        _trialCandidates = files;
        OnPlayRequested(instance);
    }
    private bool IsGameRunning => _gameProcess != null && !_gameProcess.HasExited;

    private void UpdateHomeState()
    {
        _homeView.UpdatePlayButtonState(_auth.IsAuthenticated);
        _homeView.PlayButton.IsEnabled = _instances.Count > 0 && !_busy && _auth.IsAuthenticated && !IsGameRunning;
    }

    private void OnGameExited()
    {
        Dispatcher.InvokeAsync(async () =>
        {
            if (_gameProcess == null) return;
            var process = _gameProcess;
            if (!process.HasExited) return;
            int code = process.ExitCode;
            var startedAt = _gameStartedAt;
            var instanceName = _gameInstanceName;
            var instance = _gameInstance;
            _gameStartedAt = null; _gameProcess = null; _gameInstance = null;
            _ningOverlay?.Dispose(); _ningOverlay = null;
            if (instance != null)
                try { CrashRecoveryService.Restore(instance); } catch (Exception ex) { ShowNotification("Не удалось вернуть моды", true, ex.Message); }
            UpdateHomeState();
            if (_cfg.OnGameExit == "show") { Show(); WindowState = WindowState.Normal; Activate(); }
            ShowNotification(code == 0 ? "Игра закрыта" : "Игра завершилась с ошибкой. Диагностика: Настройки → Управление → Сборки и копии.", code != 0);
            if (code != 0 && instance != null)
            {
                try
                {
                    var finding = await Task.Run(() => CrashRecoveryService.Analyze(instance));
                    ShowNotification(finding.Message, true);
                }
                catch (Exception ex) { Log.Info("[CrashAnalyzer] " + ex.Message); }
            }
            if (startedAt is { } start)
                _ = Telemetry.ReportGameSessionAsync(instanceName, "", start, DateTime.UtcNow - start, ok: code == 0);
            process.Dispose();
            if (_cfg.OnGameExit == "close") Application.Current.Shutdown();
        });
    }

    private Account? ActiveAccount => AccountBox.SelectedItem as Account;

    private void AccountBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var acc = ActiveAccount;
        _cfg.ActiveAccount = acc?.Key ?? "";
        _cfg.Save();

        _auth.LoadAccount(acc);
        _skinsView.SetActiveAccount(acc);
        if (_auth.IsAuthenticated) _ws.Connect(_auth.Token); else _ws.Disconnect();

        _accountView.UpdateAuthUI(acc);
        UpdateAuthDependencies();
    }

    private Instance? ActiveInstance => _homeView.ActiveInstance;

    private void ApplyActive(Instance? active)
    {
        foreach (var i in _instances) i.IsActive = active != null && i.Id == active.Id;
        CollectionViewSource.GetDefaultView(_instances).Refresh();
        UpdateHomeState();
    }

    private async void DeleteInstance_Click(Instance instance)
    {
        if (_busy) return;
        if (IsGameRunning) { ShowNotification("Сначала закройте игру", true); return; }

        bool deleteFiles = false;

        if (instance.IsExternal)
        {
            var answer = await ConfirmAsync("Убрать инстанс?",
                $"«{instance.Name}» будет убран из списка. Файлы игры останутся на диске.",
                "Убрать", "Отмена");
            if (answer != true) return;
        }
        else
        {
            var result = await ConfirmAsync("Удалить инстанс?",
                $"«{instance.Name}»\n\nПереместить папку с модами, мирами и конфигами в корзину лаунчера " +
                $"(её можно восстановить) или только убрать из списка?\n\n{instance.Dir}",
                "В корзину", "Убрать из списка", cancel: true, danger: true);

            if (result == null) return;
            deleteFiles = result == true;
        }

        string? trashPath = null;

        if (deleteFiles)
        {
            // Раньше папка удалялась безвозвратно. Теперь — в .ninglauncher\trash.
            trashPath = InstanceStore.MoveToTrash(instance);

            if (trashPath == null)
                ShowNotification("Не удалось переместить папку инстанса в корзину", true, instance.Dir);
        }

        _loading = true;
        _instances.Remove(instance);
        _homeView.InstanceBox.SelectedItem = _instances.FirstOrDefault();
        _loading = false;
        _cfg.Instances = _instances.ToList();
        _cfg.ActiveInstance = ActiveInstance?.Id ?? "";
        _cfg.Save();
        ApplyActive(ActiveInstance);
        _versionsView.UpdateListState();

        if (trashPath != null)
            ShowNotification($"«{instance.Name}» в корзине лаунчера — папку можно вернуть: {trashPath}");
    }

    // --- Копия, экспорт, импорт и корзина сборок ---

    private async void CloneInstance_Click(Instance source)
    {
        if (_busy) { ShowNotification("Дождитесь завершения текущей операции"); return; }
        if (source.IsExternal)
        {
            ShowNotification("Внешнюю .minecraft не копируем — подключите папку отдельным инстансом", true);
            return;
        }

        var answer = await ConfirmAsync("Создать копию?",
            $"«{source.Name}» будет скопирован в новый инстанс: моды, конфиги и {source.VersionId}.",
            "С мирами", "Без миров", cancel: true);

        if (answer == null) return;
        bool withSaves = answer == true;

        SetBusy(true);
        try
        {
            var clone = await Task.Run(() => InstancePack.Clone(source, _instances.Select(i => i.Id), withSaves));
            if (clone == null)
            {
                ShowNotification("Не удалось создать копию — смотрите лог", true);
                return;
            }

            _instances.Add(clone);
            _cfg.Instances = _instances.ToList();
            _cfg.Save();
            _versionsView.UpdateListState();
            ShowNotification($"Копия создана: «{clone.Name}»{(withSaves ? " (с мирами)" : "")}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ExportInstance_Click(Instance source)
    {
        var answer = await ConfirmAsync("Экспорт сборки",
            $"«{source.Name}» → файл .ningpack: моды, конфиги, ресурспаки.\nВключить миры?",
            "С мирами", "Без миров", cancel: true);

        if (answer == null) return;
        bool includeSaves = answer == true;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Экспорт сборки",
            Filter = InstancePack.Filter,
            FileName = InstanceStore.Slugify(source.Name) + InstancePack.Extension,
            AddExtension = true,
            DefaultExt = InstancePack.Extension,
        };

        if (dialog.ShowDialog(this) != true) return;

        SetBusy(true);
        try
        {
            var result = await Task.Run(() => InstancePack.Export(source, dialog.FileName, includeSaves));
            ShowNotification($"Сборка выгружена: {result.Files} файлов, {result.SizeText}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            ShowNotification("Не удалось экспортировать сборку", true, ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ImportInstance_Click()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Импорт сборки",
            Filter = InstancePack.Filter,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true) return;

        SetBusy(true);
        try
        {
            var (instance, error) = await Task.Run(() =>
                InstancePack.Import(dialog.FileName, _instances.Select(i => i.Id)));

            if (instance == null)
            {
                ShowNotification("Не удалось импортировать сборку", true, error);
                return;
            }

            _instances.Add(instance);
            _cfg.Instances = _instances.ToList();
            _cfg.Save();
            _versionsView.UpdateListState();
            ShowNotification($"Импортирован инстанс «{instance.Name}»");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OpenTrashDialog()
    {
        var view = new TrashView(() => _instances.Select(i => i.Id));
        view.CloseRequested += CloseModal;
        view.Restored += instance =>
        {
            _instances.Add(instance);
            _cfg.Instances = _instances.ToList();
            _cfg.Save();
            _versionsView.UpdateListState();
            ShowNotification(view.RestoreMessage ?? $"Восстановлен инстанс «{instance.Name}»");
        };

        ShowModal(view);
    }

    private void AddInstance_Click()    {
        if (_busy) { ShowNotification("Дождитесь завершения текущей операции"); return; }
        if (!_auth.IsAuthenticated) { ShowNotification("Сначала авторизуйтесь на вкладке «Аккаунт».", true); return; }

        var view = new AddInstanceView();
        view.CloseRequested += CloseModal;
        view.InstanceRequested += async request =>
        {
            CloseModal();
            await CreateInstanceAsync(request);
        };

        ShowModal(view);
    }

    private async Task CreateInstanceAsync(InstanceRequest req)
    {
        SetBusy(true);
        try
        {
            Instance instance;

            if (req.External)
            {
                var (mc, loader) = Instance.Describe(req.Root, req.VersionId);
                instance = new Instance
                {
                    Id = InstanceStore.NewId(req.Name, _instances.Select(i => i.Id)),
                    Name = req.Name,
                    VersionId = req.VersionId,
                    McVersion = mc,
                    Loader = loader,
                    RootDir = req.Root,
                };
                ShowNotification("Инстанс добавлен");
            }
            else
            {
                instance = new Instance
                {
                    Id = InstanceStore.NewId(req.Name, _instances.Select(i => i.Id)),
                    Name = req.Name,
                    McVersion = req.McVersion,
                    VersionId = req.McVersion,
                };

                // Папка versions\<id> с mods, saves, resourcepacks и т.д.
                InstanceStore.EnsureLayout(instance);

                string versionId = req.McVersion;
                string loader = req.Loader is "fabric" or "neoforge" ? req.Loader : "";

                if (loader == "fabric")
                {
                    ShowNotification("Получаю профиль Fabric…");
                    var fabricId = await VersionSources.InstallFabricProfileAsync(Paths.SharedVersions, req.McVersion);
                    if (fabricId != null) { versionId = fabricId; loader = "fabric"; }
                    else { loader = ""; ShowNotification($"Fabric пока не поддерживает {req.McVersion}: ставим обычную версию"); }
                }
                else if (loader == "neoforge")
                {
                    ShowNotification("Получаю NeoForge…");

                    // Установщику NeoForge нужна Java подходящей версии. Ищем её так же,
                    // как при запуске игры; подойдёт и более новая, чем требует игра.
                    var javas = await Task.Run(() => JavaFinder.FindAll());
                    int requiredJava = JavaFinder.RequiredMajor(req.McVersion);
                    var java = JavaFinder.Best(javas, requiredJava) ?? javas.OrderByDescending(j => j.Major).FirstOrDefault()
                        ?? throw new InvalidOperationException(
                            $"Для установки NeoForge нужна Java {requiredJava}, но она не найдена. Установите Java и повторите.");

                    versionId = await NeoForgeInstaller.InstallAsync(req.McVersion, Paths.SharedDir, java.Path,
                        (message, frac) => Dispatcher.InvokeAsync(() => { SetProgress(frac); ShowNotification(message); }));
                    ShowNotification($"NeoForge установлен, скачиваю файлы игры {req.McVersion}…");
                }

                instance.VersionId = versionId;
                instance.Loader = loader;

                ShowNotification($"Установка {req.McVersion}…");
                await GameService.InstallAsync(instance, versionId, (name, frac) =>
                    Dispatcher.InvokeAsync(() => { SetProgress(frac); ShowNotification($"Установка {req.McVersion}: {name}"); }));

                ShowNotification($"Инстанс «{req.Name}» установлен");
                await EnsureRequiredModsAsync(instance);
            }

            _instances.Add(instance);
            _cfg.Instances = _instances.ToList();
            _homeView.InstanceBox.SelectedItem = instance;
            _cfg.ActiveInstance = instance.Id;
            _cfg.Save();
            _versionsView.UpdateListState();
            NavVersions.IsChecked = true;
        }
        catch (Exception ex) { Log.Error(ex); ShowNotification("Ошибка установки", true, ex.Message); }
        finally { SetProgress(0); SetBusy(false); }
    }

    /// <summary>Перед запуском и после создания инстанса: обязательные моды должны стоять.</summary>
    private async Task EnsureRequiredModsAsync(Instance instance)
    {
        try
        {
            var catalog = await ModCatalog.LoadAsync(_api);
            var report = await ModManager.EnsureRequiredAsync(instance, catalog);

            if (report.Failed.Count > 0)
                ShowNotification("Обязательные моды: " + string.Join("; ", report.Failed), true);
            else if (report.Installed.Count + report.Enabled.Count + report.Updated.Count > 0)
                ShowNotification("Обязательные моды: " + report.Summary());
        }
        catch (Exception ex)
        {
            Log.Info($"[Mods] Обязательные моды не синхронизированы: {ex.Message}");
        }
    }

    private async void OnPlayRequested(Instance instance)
    {
        if (instance.ServerPackPending) { ShowNotification("Серверная сборка ещё не готова. Завершите её через уведомление или кнопку «Сборка сервера» в разделе «Версии».", true); return; }
        if (_busy || OperationsView.MaintenanceBusy) { _trialCandidates = null; return; }
        var trialCandidates = _trialCandidates;
        _trialCandidates = null;

        if (IsGameRunning)
        {
            ShowNotification("Игра уже запущена");
            return;
        }

        if (!_auth.IsAuthenticated)
        {
            // Отладка: NINGLAUNCHER_PLAY позволяет проверить запуск без входа на сайт.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_PLAY") is not { Length: > 0 })
            {
                ShowNotification("Для запуска игры необходимо авторизоваться.", true);
                return;
            }
        }

        var account = ActiveAccount ?? (Environment.GetEnvironmentVariable("NINGLAUNCHER_PLAY") is { Length: > 0 }
            ? new Account { Type = "offline", Name = "DevPlayer", Uuid = Account.OfflineUuid("DevPlayer") }
            : null);

        if (account == null) { ShowNotification("Сначала добавьте игровой аккаунт на вкладке «Аккаунт».", true); return; }

        SetBusy(true);
        try
        {
            string name = account.Name, uuid = account.Uuid, token = "0";

            if (account.Type == "microsoft" &&
                Environment.GetEnvironmentVariable("NINGLAUNCHER_PLAY") is not { Length: > 0 })
            {
                ShowNotification("Вход в Microsoft…");
                var session = await GameService.MicrosoftLoginAsync(interactive: false);
                name = session.Username ?? name;
                uuid = session.UUID ?? uuid;
                token = session.AccessToken ?? "0";

                // Обновлённую сессию сохраняем, чтобы не логиниться заново каждый запуск.
                account.Name = name;
                account.Uuid = uuid;
                account.AccessToken = token;
            }

            using var backupBatch = BackupService.BeginBatch();
            CrashRecoveryService.Restore(instance);
            if (CrashRecoveryService.HasTrial(instance)) throw new InvalidOperationException("Предыдущий пробный запуск ещё работает.");
            InstanceStore.EnsureLayout(instance);
            if (_cfg.BackupBeforeLaunch || trialCandidates != null)
            {
                ShowNotification("Создаю снимок saves и config…");
                await BackupService.CreateAsync(instance);
            }

            await LauncherImportService.EnsureRuntimeAsync(instance, _cfg, text => ShowNotification(text));
            ShowNotification("Проверяю файлы игры…");
            await GameService.InstallAsync(instance, instance.VersionId, (file, frac) =>
                Dispatcher.InvokeAsync(() => { SetProgress(frac); ShowNotification($"Загрузка: {file}"); }));

            ShowNotification("Добавляю сервер в список…");
            ServersDat.EnsureServer(instance.Dir, ServerInfo.Name, ServerInfo.Address);

            await EnsureRequiredModsAsync(instance);

            if (_cfg.BackupWorldsOnLaunch && Directory.Exists(instance.SavesDir))
            {
                ShowNotification("Делаю резервную копию миров…");
                try
                {
                    var backups = await WorldBackup.CreateAllAsync(instance);
                    if (backups.Count > 0) ShowNotification($"Бэкап миров: {backups.Count}");
                }
                catch (Exception ex)
                {
                    Log.Info($"[Worlds] Автобэкап не удался: {ex.Message}");
                }
            }

            // Одноразовый пропуск автовхода: сайт разрешит NingSite/NReg пустить без /l.
            // Делаем перед самым запуском, чтобы не истёк трёхминутный срок.
            if (_auth.IsAuthenticated) await _auth.RequestGameGrantAsync();

            ShowNotification("Запуск игры…");
            SoundService.PlayLaunch();

            int ram = instance.RamMbOverride ?? _cfg.RamMb;
            // Java: своя настройка инстанса → настройка лаунчера → автоподбор под версию игры.
            // Какую Java просит сама версия игры (javaVersion в её json), иначе — по таблице версий.
            ShowNotification("Подбираю Java для версии игры…");
            var javaPath = await JavaRuntimeManager.EnsureAsync(instance, _cfg);
            if (trialCandidates != null) CrashRecoveryService.Begin(instance, trialCandidates);
            bool closeLauncher = _cfg.OnGameLaunch == "close" && trialCandidates == null;
            var process = await GameService.LaunchAsync(instance, name, uuid, token, ram, javaPath, _cfg.JvmArgs,
                _cfg.ShowGameConsole, !closeLauncher);
            _gameInstance = instance;
            _gameProcess = process;
            try { CrashRecoveryService.Attach(instance, process); }
            catch (Exception ex) { Log.Info("[CrashRecovery] " + ex.Message); ShowNotification("Журнал пробного запуска не обновлён. Не открывайте второй лаунчер до выхода из игры.", true); }
            _gameStartedAt = DateTime.UtcNow;
            _gameInstanceName = instance.Name;
            _cfg.Save(); // LastLogPath и LastPlayedAt пишутся в LaunchAsync
            ShowNotification($"Игра запущена ({name})");
            _ningOverlay?.Dispose();
            if (!closeLauncher) _ningOverlay = new NingOverlayService(this, process, instance,
                () => _cfg.EnableNingOverlay && _auth.IsAuthenticated && _auth.IsAdmin);
            if (closeLauncher) Application.Current.Shutdown();
            else if (_cfg.OnGameLaunch == "hide" || _cfg.OnGameLaunch == "close")
            {
                _launcherTray ??= new LauncherTrayService(this);
                if (_launcherTray.Ready) Hide(); else WindowState = WindowState.Minimized;
            }
        }
        catch (Exception ex)
        {
            if (_gameProcess == null) try { CrashRecoveryService.Restore(instance); } catch (Exception recovery) { Log.Info(recovery.Message); }
            Show(); Log.Error(ex); ShowNotification("Не удалось запустить игру", true, ex.Message);
        }
        finally
        {
            SetProgress(0);
            SetBusy(false);

            // Подписываемся после старта, чтобы кнопка «Играть» снова стала активной
            // только когда клиент действительно закроется.
            var started = _gameProcess;
            if (started != null)
            {
                started.EnableRaisingEvents = true;
                started.Exited += (_, _) => OnGameExited();
                if (started.HasExited) OnGameExited();
            }

            UpdateHomeState();
        }
    }

    private void ApplyTheme()
    {
        var theme = ThemeCatalog.Get(_cfg.Theme);
        var dict = new ResourceDictionary { Source = new Uri($"Themes/{theme.Id}.xaml", UriKind.Relative) };
        var merged = Application.Current.Resources.MergedDictionaries;

        int index = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            string? source = merged[i].Source?.OriginalString;
            if (source == null) continue;

            string name = System.IO.Path.GetFileNameWithoutExtension(source);
            if (ThemeCatalog.All.Any(t => string.Equals(t.Id, name, StringComparison.OrdinalIgnoreCase)))
            {
                index = i;
                break;
            }
        }

        if (index >= 0) merged[index] = dict;
        else merged.Insert(0, dict);

        ThemeEditor.Apply(_cfg);
        ApplyBackdrop();
        _homeView?.ApplyTheme(theme);
        ApplySeasonalTheme();
    }

    /// <summary>Масштаб и плотность интерфейса: значения хранятся в конфиге.</summary>
    private void ApplyUiPreferences()
    {
        double scale = Math.Clamp(_cfg.UiScale, 80, 125) / 100.0;
        UiZoom.ScaleX = scale;
        UiZoom.ScaleY = scale;
        ToastZoom.ScaleX = ToastZoom.ScaleY = scale;
        HeaderBand.Height = 64 * scale + 1;
        NavigationRailBackdrop.Margin = new Thickness(0, HeaderBand.Height, 0, 0);
        NavigationLogoButton.Height = 64 * scale - 16;
        ApplyRootSize();

        bool compact = string.Equals(_cfg.Density, "compact", StringComparison.OrdinalIgnoreCase);
        var res = Application.Current.Resources;
        res["UiControlHeight"] = compact ? 34d : 40d;
        res["UiNavSize"] = compact ? 40d : 46d;
        res["UiNavMargin"] = compact ? new Thickness(0, 2, 0, 2) : new Thickness(0, 3, 0, 3);
        res["UiTabPadding"] = compact ? new Thickness(10, 6, 10, 6) : new Thickness(14, 8, 14, 8);
        res["UiPageMargin"] = compact ? new Thickness(16, 12, 16, 6) : new Thickness(24, 18, 24, 8);
    }

    /// <summary>
    /// Логический размер содержимого = viewport / масштаб: LayoutTransform растягивает его
    /// обратно до окна, поэтому при 110 % ничего не обрезается, а страницы скроллятся внутри.
    /// </summary>
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateNavigation();

    private void UpdateNavigation()
    {
        if (NavColumn == null || NavigationRail == null || RestoreNavigation == null) return;
        bool expanded = ActualWidth >= 1180;
        NavColumn.Width = new GridLength(_navigationHidden ? 0 : expanded ? 204 : 72);
        NavigationRail.Visibility = _navigationHidden ? Visibility.Collapsed : Visibility.Visible;
        RestoreNavigation.Visibility = _navigationHidden ? Visibility.Visible : Visibility.Collapsed;
        Resources["NavLabelVisibility"] = expanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyRootSize()
    {
        if (UiViewport == null || UiRoot == null) return;

        double w = UiViewport.ActualWidth;
        double h = UiViewport.ActualHeight;
        if (w <= 0 || h <= 0) return;

        double scale = UiZoom.ScaleX <= 0 ? 1 : UiZoom.ScaleX;
        UiRoot.Width = Math.Max(320, w / scale);
        UiRoot.Height = Math.Max(240, h / scale);
    }

    private void UiViewport_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRootSize();

    /// <summary>Фон окна: арт текущей темы, своя картинка или ничего.</summary>
    private void ApplyBackdrop()
    {
        if (BackdropLayer == null) return;

        string mode = string.IsNullOrWhiteSpace(_cfg.BackgroundMode) ? "theme" : _cfg.BackgroundMode;
        if (mode == "none")
        {
            BackdropLayer.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            ImageSource? source = null;
            if (mode == "custom")
            {
                if (File.Exists(_cfg.BackgroundPath)) source = LoadBackdropFile(_cfg.BackgroundPath);
            }
            else
            {
                source = ThemeCatalog.Hero(ThemeCatalog.Get(_cfg.Theme).Id, 1920);
            }

            if (source == null)
            {
                BackdropLayer.Visibility = Visibility.Collapsed;
                return;
            }

            BackdropImage.Source = source;
            BackdropLayer.Visibility = Visibility.Visible;

            var bg = (SolidColorBrush)FindResource("Bg");
            byte alpha = (byte)Math.Clamp((int)Math.Round(Math.Clamp(_cfg.BackgroundDim, 0, 100) * 2.55), 0, 255);
            BackdropScrim.Fill = new SolidColorBrush(Color.FromArgb(alpha, bg.Color.R, bg.Color.G, bg.Color.B));
        }
        catch (Exception ex)
        {
            Log.Info($"[Backdrop] Не удалось поставить фон: {ex.Message}");
            BackdropLayer.Visibility = Visibility.Collapsed;
        }
    }

    private static ImageSource? LoadBackdropFile(string path)
    {
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            bmp.DecodePixelWidth = 1920;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}