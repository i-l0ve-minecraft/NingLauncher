using System.Windows;
using System.Windows.Controls;
using NingLauncher.Core.Achievements;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>Session-bound read-only archive. No local inference and no cached data across account changes.</summary>
public partial class AchievementsView : UserControl
{
    private readonly AuthService _auth;
    private readonly ApiClient _api;
    private CancellationTokenSource? _request;
    private int _generation;
    private AchievementPage? _last;
    private readonly List<AchievementEntry> _entries = new();
    public event Action? LoginRequested;
    public AchievementsView(AuthService auth, ApiClient api)
    {
        InitializeComponent(); _auth = auth; _api = api;
        Loaded += async (_, _) => { _auth.PlayerChanged += AccountChanged; await LoadAsync(false); };
        Unloaded += (_, _) => { _auth.PlayerChanged -= AccountChanged; Clear(); };
    }
    private void AccountChanged() => Dispatcher.InvokeAsync(async () => { Clear(); if (IsLoaded) await LoadAsync(false); });
    private void Clear()
    {
        _generation++; _request?.Cancel(); _request?.Dispose(); _request = null; _last = null; _entries.Clear(); History.ItemsSource = null;
        MoreButton.Visibility = Visibility.Collapsed;
    }
    private async Task LoadAsync(bool more)
    {
        if (!IsLoaded) return;
        if (!more) Clear();
        if (!_auth.IsAuthenticated)
        {
            StateTitle.Text = "Войдите, чтобы увидеть свою историю";
            StateDescription.Text = "Используется ваш аккаунт NingSite. История другого игрока не запрашивается.";
            LoginButton.Visibility = Visibility.Visible; RefreshButton.IsEnabled = true; return;
        }
        if (more && _last?.NextCursor == null) return;
        _request?.Cancel(); _request?.Dispose(); _request = new();
        var ct = _request.Token;
        var generation = ++_generation;
        var account = _auth.CurrentPlayer?.Uuid;
        var token = _auth.Token;
        var previous = more ? _last : null;
        LoginButton.Visibility = Visibility.Collapsed; RefreshButton.IsEnabled = false; MoreButton.IsEnabled = false;
        StateTitle.Text = more ? "Загружаю следующую страницу…" : "Загружаю серверную историю…";
        if (!more) StateDescription.Text = "Проверяем архив NingMine. Локальные файлы игры не используются.";
        try
        {
            string url = "achievements/my?limit=60";
            if (previous != null) url += "&cursor=" + Uri.EscapeDataString(previous.NextCursor!) + "&snapshotAt=" + previous.SnapshotAt + "&snapshotRevision=" + previous.SnapshotRevision;
            var page = await _api.GetAsync<AchievementPage>(url, ct);
            if (ct.IsCancellationRequested || generation != _generation || token != _auth.Token) return;
            page.Validate(account, previous);
            if (_entries.Count + page.Entries.Count > page.Total
                || (page.NextCursor == null && _entries.Count + page.Entries.Count != page.Total)
                || page.Entries.Any(e => _entries.Any(old => old.Id == e.Id))) throw new InvalidDataException("Повторяющаяся страница истории.");
            _entries.AddRange(page.Entries); _last = page;
            History.ItemsSource = _entries.OrderByDescending(e => e.CompletedAt ?? e.ObservedAt).ThenBy(e => e.Id).ToArray();
            StateTitle.Text = page.Total == 0 ? "В архиве пока нет записей" : $"Подтверждено: {page.Total} · показано: {_entries.Count}";
            StateDescription.Text = (page.HistoryPartial
                ? "История частичная: архив ведётся с " + DateTimeOffset.FromUnixTimeMilliseconds(page.TrackingSince).ToLocalTime().ToString("dd.MM.yyyy")
                    + ". Достижения удалённых миров и прошлых сезонов до установки архива могут отсутствовать. "
                : "История получена из серверного архива. ")
                + (page.CurrentWorldImportedAt == null ? "Для импорта выполненных достижений текущего мира войдите на игровой сервер. " : "Текущий мир проверен при входе игрока. ")
                + "У импортированных записей дата получения может быть неизвестна.";
            MoreButton.Visibility = page.NextCursor == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (generation != _generation || token != _auth.Token) return;
            StateTitle.Text = more ? "Не удалось загрузить следующую страницу" : "История недоступна";
            StateDescription.Text = ex switch
            {
                ApiException { StatusCode: 401 } => "Сессия истекла. Войдите в аккаунт снова.",
                ApiException { ErrorCode: "identity_unlinked" } => "Сначала войдите на игровой сервер этим аккаунтом: сервер ещё не связал его с UUID игрока.",
                ApiException { StatusCode: 404 or 405 } => "Сервер ещё не поддерживает архив. Нужен мод NingSite NeoForge 8.1.0 или новее.",
                ApiException { StatusCode: 429 } => "Слишком много запросов. Подождите минуту и попробуйте снова.",
                ApiException { StatusCode: 503 } => "Архив сервера временно недоступен. Это не означает, что достижений нет.",
                InvalidDataException => "Ответ сервера несовместим с этой версией лаунчера. Проверьте обновление мода и аккаунт.",
                _ => "Не удалось связаться с сервером или прочитать ответ. Проверьте соединение и нажмите «Обновить». Это не пустая история."
            };
            if (ex is ApiException { StatusCode: 401 })
            {
                _entries.Clear(); History.ItemsSource = null; _last = null;
                LoginButton.Visibility = Visibility.Visible; MoreButton.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            if (generation == _generation) { RefreshButton.IsEnabled = true; MoreButton.IsEnabled = true; }
        }
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(false);
    private async void More_Click(object sender, RoutedEventArgs e) => await LoadAsync(true);
    private void Login_Click(object sender, RoutedEventArgs e) => LoginRequested?.Invoke();
}
