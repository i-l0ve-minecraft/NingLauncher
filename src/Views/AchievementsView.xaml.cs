using System.Windows;
using System.Windows.Controls;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>No client-side inference: lifetime completions require NingMine's authoritative ledger.</summary>
public partial class AchievementsView : UserControl
{
    private readonly AuthService _auth;
    public event Action? LoginRequested;
    public AchievementsView(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;
        Loaded += (_, _) => { _auth.PlayerChanged += Refresh; Refresh(); };
        Unloaded += (_, _) => _auth.PlayerChanged -= Refresh;
    }
    private void Refresh() => Dispatcher.Invoke(() =>
    {
        bool signedIn = _auth.IsAuthenticated;
        StateTitle.Text = signedIn ? "Серверная история пока не подключена" : "Войдите, чтобы увидеть свою историю";
        StateDescription.Text = signedIn
            ? "Для этой вкладки нужен API NingSite с архивом выполненных достижений NingMine. Сейчас серверная история недоступна — это не означает, что у вас нет достижений."
            : "Достижения привязаны к игроку NingMine. Серверный API истории ещё не подключён; после входа данные пока не появятся.";
        LoginButton.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
    });
    private void Login_Click(object sender, RoutedEventArgs e) => LoginRequested?.Invoke();
}
