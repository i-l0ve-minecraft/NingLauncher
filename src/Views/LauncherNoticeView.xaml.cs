using System.Windows;
using System.Windows.Controls;
using NingLauncher.Core.Notifications;

namespace NingLauncher.Views;
public partial class LauncherNoticeView : UserControl
{
    private readonly LauncherNotice _notice;
    private readonly Func<bool, Task> _ack;
    private readonly Func<NoticeAction, Task<string>> _action;
    private readonly Action _later;
    private int _page;
    private bool _working;
    public LauncherNoticeView(LauncherNotice notice, int remaining, Func<bool, Task> ack, Func<NoticeAction, Task<string>> action, Action later)
    {
        InitializeComponent(); _notice = notice; _ack = ack; _action = action; _later = later;
        Heading.Text = notice.Title;
        QueueText.Text = remaining > 1 ? $"Уведомление сервера · в очереди ещё {remaining - 1}" : "Уведомление сервера";
        DismissBox.Visibility = notice.AllowDismiss ? Visibility.Visible : Visibility.Collapsed;
        Render();
    }
    private void Render()
    {
        var p = _notice.Pages[_page]; PageHeading.Text = p.Title; Body.Text = p.Text;
        PageHeading.Visibility = string.IsNullOrEmpty(p.Title) ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Visibility = _page == 0 ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = _page + 1 == _notice.Pages.Count ? "Готово" : $"Далее · {_page + 1}/{_notice.Pages.Count}";
        ActionButtons.Children.Clear();
        foreach (var a in p.Actions)
        {
            var button = new Button { Content = a.Label, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 8), Style = (Style)FindResource("PrimaryButton") };
            if (a.Type == "link") button.ToolTip = "Открыть в браузере: " + a.Value;
            button.Click += async (_, _) =>
            {
                SetWorking(true); Status.Text = a.Type == "create_pack" ? "Создаём сборку и скачиваем обязательные моды. Это может занять несколько минут…" : "Открываем…";
                try { Status.Text = await _action(a); }
                catch (Exception ex) { Status.Text = "Не удалось выполнить действие: " + ex.Message; }
                finally { SetWorking(false); }
            };
            ActionButtons.Children.Add(button);
        }
        PageScroll.ScrollToTop();
    }
    public void RequestClose() { if (!_working) _ = CompleteAsync(); }
    private async Task CompleteAsync()
    {
        if (_working) return;
        SetWorking(true); Status.Text = "Сохраняем отметку…";
        try { await _ack(_notice.AllowDismiss && DismissBox.IsChecked == true); }
        catch (Exception ex) { Status.Text = "Не удалось сохранить: " + ex.Message + " Нажмите «Закрыть» для повтора или «Позже» — уведомление останется непрочитанным."; LaterButton.Visibility = Visibility.Visible; }
        finally { SetWorking(false); }
    }
    private void SetWorking(bool value)
    {
        _working = value; ActionButtons.IsEnabled = !value; NextButton.IsEnabled = !value; BackButton.IsEnabled = !value;
        CloseButton.IsEnabled = !value; LaterButton.IsEnabled = !value; DismissBox.IsEnabled = !value;
    }
    private void Back_Click(object sender, RoutedEventArgs e) { if (_page > 0) { _page--; Render(); } }
    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_page + 1 == _notice.Pages.Count) await CompleteAsync(); else { _page++; Render(); NextButton.Focus(); }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => RequestClose();
    private void Later_Click(object sender, RoutedEventArgs e) { if (!_working) _later(); }
}
