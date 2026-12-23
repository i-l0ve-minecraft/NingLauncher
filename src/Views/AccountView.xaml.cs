using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class AccountView : UserControl
{
    private readonly ApiClient _api;
    private readonly AuthService _auth;
    private readonly Config _cfg;
    private readonly ObservableCollection<Account> _accounts;
    private bool _updatingList = false;

    public event Action? AccountsChanged;
    public event Action<Account>? ActiveAccountSelected;
    public event Action? AuthStateChanged;

    public AccountView(ApiClient api, AuthService auth, Config cfg, ObservableCollection<Account> accounts)
    {
        InitializeComponent();
        _api = api;
        _auth = auth;
        _cfg = cfg;
        _accounts = accounts;

        AccountsList.ItemsSource = _accounts;
    }

    public void UpdateAuthUI(Account? active)
    {
        _updatingList = true;
        AccountsList.SelectedItem = active;
        _updatingList = false;

        LoadAvatar(active);

        if (active != null && !string.IsNullOrEmpty(active.ApiToken))
        {
            StatusTitle.Text = "Синхронизировано с NingSite";
            StatusTitle.Foreground = (Brush)FindResource("Accent");
            StatusDesc.Text = "Вы можете управлять контентом и запускать игру.";
            DetailsPanel.Visibility = Visibility.Visible;

            UserNick.Text = active.Name;

            if (active.IsAdmin)
            {
                PasswordStatus.Text = "Администратор";
                PasswordStatus.Foreground = (Brush)FindResource("Accent");
            }
            else if (active.InGamePasswordConfirmed)
            {
                PasswordStatus.Text = "Подтвержден";
                PasswordStatus.Foreground = (Brush)FindResource("Accent");
            }
            else
            {
                PasswordStatus.Text = "Не подтвержден (функции ограничены)";
                PasswordStatus.Foreground = (Brush)FindResource("Danger");
            }
        }
        else
        {
            StatusTitle.Text = "Аккаунт не синхронизирован";
            StatusTitle.Foreground = (Brush)FindResource("Text");
            StatusDesc.Text = "Для доступа к функциям удалите аккаунт и добавьте его заново.";
            DetailsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private string? _avatarKey;

    /// <summary>Аватар аккаунта с mc-heads (кэшируется общим ImageCache).</summary>
    private async void LoadAvatar(Account? account)
    {
        if (account == null)
        {
            AccountAvatar.Source = null;
            _avatarKey = null;
            return;
        }

        string key = account.Name;
        _avatarKey = key;

        var image = await ImageCache.GetAsync($"https://mc-heads.net/avatar/{Uri.EscapeDataString(account.Name)}/128", 128);

        // Пока грузилось, пользователь мог выбрать другой аккаунт.
        if (_avatarKey == key) AccountAvatar.Source = image;
    }

    private void AccountsList_SelectionChanged(object sender, SelectionChangedEventArgs e)    {
        if (_updatingList) return;
        if (AccountsList.SelectedItem is Account acc)
        {
            ActiveAccountSelected?.Invoke(acc);
        }
    }

    /// <summary>Открыть форму добавления аккаунта (используется в том числе для отладки).</summary>
    public void OpenAddAccountDialog() => AddAccount_Click(this, new RoutedEventArgs());

    /// <summary>Открыть смену пароля (отладка/переход NINGLAUNCHER_OPEN=change-password).</summary>
    public void OpenChangePasswordDialog() => ChangePassword_Click(this, new RoutedEventArgs());

    private void AddAccount_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow host) return;

        var view = new AddAccountView(_api, _auth);
        view.CloseRequested += host.CloseModal;
        view.AccountReady += account =>
        {
            host.CloseModal();

            var existing = _accounts.FirstOrDefault(a => a.Key == account.Key);
            if (existing != null) _accounts.Remove(existing);
            _accounts.Add(account);

            _cfg.Accounts = _accounts.ToList();
            _cfg.Save();
            AccountsChanged?.Invoke();

            ActiveAccountSelected?.Invoke(account);
        };

        host.ShowModal(view);
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow host) return;

        var view = new ChangePasswordView(_auth);
        view.CloseRequested += host.CloseModal;
        view.Changed += () => host.ShowNotification("Пароль изменён — используйте его на сайте и в игре (/l)");

        host.ShowModal(view);
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        var active = AccountsList.SelectedItem as Account ?? _accounts.FirstOrDefault();
        if (active == null) return;

        if (Window.GetWindow(this) is not MainWindow host) return;

        var answer = await host.ConfirmAsync("Выйти из аккаунта?",
            $"«{active.Name}» будет отвязан от сайта. Придётся войти заново.",
            "Выйти", "Отмена");

        if (answer != true) return;

        active.ApiToken = "";
        active.IsAdmin = false;
        active.InGamePasswordConfirmed = false;

        _auth.Logout();
        _cfg.Save();

        UpdateAuthUI(active);
        AuthStateChanged?.Invoke();
    }

    private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not Account acc) return;
        if (Window.GetWindow(this) is not MainWindow host) return;

        var answer = await host.ConfirmAsync("Удалить аккаунт?",
            $"«{acc.Name}» будет удалён из лаунчера.", "Удалить", "Отмена", danger: true);

        if (answer != true) return;

        _accounts.Remove(acc);
        _cfg.Accounts = _accounts.ToList();
        if (_cfg.ActiveAccount == acc.Key) _cfg.ActiveAccount = "";
        _cfg.Save();

        AccountsChanged?.Invoke();

        var next = _accounts.FirstOrDefault();
        if (next != null) ActiveAccountSelected?.Invoke(next);
        else UpdateAuthUI(null);
    }
}