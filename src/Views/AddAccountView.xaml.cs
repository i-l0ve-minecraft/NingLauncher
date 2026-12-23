using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class AddAccountView : UserControl
{
    private readonly ApiClient _api;
    private readonly AuthService _auth;

    private string _msSessionNick = "";
    private string _msAccessToken = "";
    private string _msUuid = "";

    public event Action? CloseRequested;
    public event Action<Account>? AccountReady;

    public AddAccountView(ApiClient api, AuthService auth)
    {
        InitializeComponent();
        _api = api;
        _auth = auth;
        Loaded += (_, _) => NickBox.Focus();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (OfflinePanel == null || MicrosoftPanel == null || ApplyPanel == null) return;

        bool microsoft = ModeMicrosoft.IsChecked == true;
        bool apply = ModeApply.IsChecked == true;
        bool offline = !microsoft && !apply;

        OfflinePanel.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
        MicrosoftPanel.Visibility = microsoft ? Visibility.Visible : Visibility.Collapsed;
        ApplyPanel.Visibility = apply ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private async void AddOffline_Click(object sender, RoutedEventArgs e)
    {
        OfflineError.Text = "";

        var nick = NickBox.Text.Trim();
        var password = OfflinePassBox.Password;

        if (!Account.ValidNick(nick)) { OfflineError.Text = "Некорректный ник"; return; }
        if (string.IsNullOrWhiteSpace(password)) { OfflineError.Text = "Введите пароль от сайта"; return; }

        AddOfflineBtn.IsEnabled = false;
        AddOfflineBtn.Content = "Проверка…";

        try
        {
            var login = await _auth.LoginAsync(nick, password);

            if (!login.Success || login.Player == null)
            {
                OfflineError.Text = "Ошибка авторизации: " + login.Message;
                return;
            }

            AccountReady?.Invoke(new Account
            {
                Type = "offline",
                Name = nick,
                Uuid = Account.OfflineUuid(nick),
                ApiToken = _auth.Token ?? "",
                IsAdmin = login.Player.IsAdmin,
                InGamePasswordConfirmed = login.Player.InGamePasswordConfirmed,
                SavedPassword = password,
                RememberPassword = true,
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            OfflineError.Text = "Не удалось войти: " + ex.Message;
        }
        finally
        {
            AddOfflineBtn.IsEnabled = true;
            AddOfflineBtn.Content = "Добавить";
        }
    }

    private async void Microsoft_Click(object sender, RoutedEventArgs e)
    {
        MsButton.IsEnabled = false;
        MsStatus.Foreground = (Brush)FindResource("Muted");
        MsStatus.Text = "Ожидание входа в открывшемся окне…";

        try
        {
            var session = await GameService.MicrosoftLoginAsync(interactive: true);
            _msSessionNick = session.Username ?? "Player";
            _msAccessToken = session.AccessToken ?? "0";
            _msUuid = session.UUID ?? "";

            MsStatus.Foreground = (Brush)FindResource("Accent");
            MsStatus.Text = $"Успешный вход: {_msSessionNick}. Введите пароль от сайта и нажмите кнопку ниже.";
            AddMsBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MsStatus.Foreground = (Brush)FindResource("Danger");
            MsStatus.Text = "Не удалось войти: " + ex.Message;
            MsButton.IsEnabled = true;
        }
    }

    private async void AddMs_Click(object sender, RoutedEventArgs e)
    {
        var password = MsPassBox.Password;

        if (string.IsNullOrWhiteSpace(password))
        {
            MsStatus.Foreground = (Brush)FindResource("Danger");
            MsStatus.Text = "Введите пароль от сайта";
            return;
        }

        AddMsBtn.IsEnabled = false;
        AddMsBtn.Content = "Проверка…";

        try
        {
            var login = await _auth.LoginAsync(_msSessionNick, password);

            if (!login.Success || login.Player == null)
            {
                MsStatus.Foreground = (Brush)FindResource("Danger");
                MsStatus.Text = "Ошибка сайта: " + login.Message;
                AddMsBtn.Content = "Завершить добавление";
                return;
            }

            AccountReady?.Invoke(new Account
            {
                Type = "microsoft",
                Name = _msSessionNick,
                Uuid = _msUuid,
                AccessToken = _msAccessToken,
                ApiToken = _auth.Token ?? "",
                IsAdmin = login.Player.IsAdmin,
                InGamePasswordConfirmed = login.Player.InGamePasswordConfirmed,
                SavedPassword = password,
                RememberPassword = true,
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MsStatus.Foreground = (Brush)FindResource("Danger");
            MsStatus.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            AddMsBtn.IsEnabled = true;
            AddMsBtn.Content = "Завершить добавление";
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        ApplyStatus.Text = "";

        var nick = ApplyNickBox.Text.Trim();
        var pass = ApplyPassBox.Password;
        var repeat = ApplyPassRepeatBox.Password;
        var telegram = ApplyTelegramBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(nick) || string.IsNullOrWhiteSpace(pass))
        {
            ApplyStatus.Text = "Заполните ник и пароль";
            return;
        }

        if (pass != repeat)
        {
            ApplyStatus.Text = "Пароли не совпадают";
            return;
        }

        ApplyBtn.IsEnabled = false;
        ApplyBtn.Content = "Отправка…";

        try
        {
            await _api.PostAsync("apply", new { nick, password = pass, telegram = telegram });
            ApplyStatus.Foreground = (Brush)FindResource("Accent");
            ApplyStatus.Text = "Заявка отправлена. После одобрения войдите по нику и паролю.";
            ApplyNickBox.Text = "";
            ApplyPassBox.Password = "";
            ApplyPassRepeatBox.Password = "";
            ApplyTelegramBox.Text = "";
        }
        catch (ApiException ex)
        {
            ApplyStatus.Foreground = (Brush)FindResource("Danger");
            ApplyStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            ApplyStatus.Foreground = (Brush)FindResource("Danger");
            ApplyStatus.Text = "Ошибка сети: " + ex.Message;
        }
        finally
        {
            ApplyBtn.IsEnabled = true;
            ApplyBtn.Content = "Отправить заявку";
        }
    }
}
