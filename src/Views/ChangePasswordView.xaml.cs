using System.Windows;
using System.Windows.Controls;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>
/// Смена пароля из лаунчера: пароль общий с игрой, поэтому /l сразу принимает новый.
/// Старый пароль обязателен — так чужой человек за компьютером не сменит его молча.
/// </summary>
public partial class ChangePasswordView : UserControl
{
    private readonly AuthService _auth;

    public event Action? CloseRequested;
    public event Action? Changed;

    public ChangePasswordView(AuthService auth)
    {
        InitializeComponent();
        _auth = auth;

        Loaded += (_, _) =>
        {
            OldPass.Focus();
            RunDebugTest();
        };
    }

    /// <summary>Отладка: NINGLAUNCHER_PASSWORD_TEST=ok|wrong — заполнить форму и отправить.</summary>
    private void RunDebugTest()
    {
        var mode = Environment.GetEnvironmentVariable("NINGLAUNCHER_PASSWORD_TEST");
        if (string.IsNullOrWhiteSpace(mode)) return;

        OldPass.Password = mode == "wrong" ? "badpass" : "oldpass";
        NewPass.Password = "newpass123";
        RepeatPass.Password = "newpass123";

        _ = Dispatcher.BeginInvoke(new Action(() => Save_Click(this, new RoutedEventArgs())),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        string current = OldPass.Password;
        string fresh = NewPass.Password;
        string repeat = RepeatPass.Password;

        if (current.Length == 0)
        {
            ShowError("Введите текущий пароль");
            return;
        }

        if (fresh.Length < 6)
        {
            ShowError("Новый пароль — минимум 6 символов");
            return;
        }

        if (fresh != repeat)
        {
            ShowError("Новые пароли не совпадают");
            return;
        }

        if (fresh == current)
        {
            ShowError("Новый пароль должен отличаться от текущего");
            return;
        }

        SaveButton.IsEnabled = false;
        ShowError("");

        try
        {
            var result = await _auth.ChangePasswordAsync(current, fresh);

            if (!result.Success)
            {
                ShowError(result.Message ?? "Не удалось сменить пароль");
                return;
            }

            OldPass.Password = "";
            NewPass.Password = "";
            RepeatPass.Password = "";

            Changed?.Invoke();
            CloseRequested?.Invoke();
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void ShowError(string text) => ErrorText.Text = text;
}
