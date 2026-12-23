using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class ChatView : UserControl
{
    private readonly ApiClient _api;
    private readonly WebSocketService _ws;
    private readonly AuthService? _auth;
    private readonly ObservableCollection<ChatMessage> _messages = new();

    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _cooldownTimer;
    private bool _isLoaded = false;
    private bool _polling = false;
    private int _cooldownSeconds = 0;

    private const int MaxMessages = 200;

    public event Action<string, string>? ErrorOccurred;

    public ChatView(ApiClient api, WebSocketService ws, AuthService? auth = null)
    {
        InitializeComponent();
        _api = api;
        _ws = ws;
        _auth = auth;

        MessagesList.ItemsSource = _messages;

        // Таймер опроса чата (каждые 3 секунды)
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _pollTimer.Tick += async (_, _) => await PollChatAsync();

        // Таймер кулдауна кнопки отправки
        _cooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _cooldownTimer.Tick += (_, _) =>
        {
            _cooldownSeconds--;
            if (_cooldownSeconds <= 0)
            {
                _cooldownTimer.Stop();
                SendButton.IsEnabled = true;
                SendButton.Content = "Отправить";
            }
            else
            {
                SendButton.Content = $"Ждите {_cooldownSeconds}с";
            }
        };
    }

    private async void ChatView_Loaded(object sender, RoutedEventArgs e)
    {
        _ws.ChatMessageReceived += OnChatMessageReceived;
        _pollTimer.Start();

        if (!_isLoaded)
        {
            _isLoaded = true;
            await PollChatAsync();
        }
    }

    private void ChatView_Unloaded(object sender, RoutedEventArgs e)
    {
        _pollTimer.Stop();
        _ws.ChatMessageReceived -= OnChatMessageReceived;
    }

    private async System.Threading.Tasks.Task PollChatAsync()
    {
        // Опрос идёт каждые 3 секунды: не запускаем второй запрос, пока не вернулся первый.
        if (_polling) return;
        _polling = true;

        try
        {
            var history = await _api.GetAsync<ChatHistoryResponse>("chat/history?limit=50");
            var messages = history?.Messages;
            if (messages == null || messages.Count == 0) return;

            bool wasAtBottom = ScrollViewer.VerticalOffset >= ScrollViewer.ScrollableHeight - 50;

            // Добавляем всё, чего у нас ещё нет. Раньше сообщения терялись, если последнее
            // известное выпадало из последних 50, и новые уже никогда не подхватывались.
            var known = new HashSet<string>(_messages
                .Select(m => m.Id)
                .Where(id => !string.IsNullOrEmpty(id)));

            bool added = false;
            foreach (var msg in messages)
            {
                if (!string.IsNullOrEmpty(msg.Id) && !known.Add(msg.Id)) continue;
                MarkMine(msg);
                _messages.Add(msg);
                added = true;
            }

            if (!added) return;

            while (_messages.Count > MaxMessages) _messages.RemoveAt(0);

            if (wasAtBottom || _messages.Count <= messages.Count) ScrollToBottom();
        }
        catch (Exception ex)
        {
            Log.Info($"[Chat] Не удалось загрузить историю: {ex.Message}");
        }
        finally
        {
            _polling = false;
        }
    }

    private void OnChatMessageReceived(ChatMessage msg)
    {
        Dispatcher.Invoke(() =>
        {
            bool known = !string.IsNullOrEmpty(msg.Id) && _messages.Any(m => m.Id == msg.Id);
            if (known) return;

            MarkMine(msg);
            _messages.Add(msg);
            while (_messages.Count > MaxMessages) _messages.RemoveAt(0);
            ScrollToBottom();
        });
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_cooldownSeconds > 0) return;

        var text = InputBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;

        try
        {
            if (_ws.IsConnected)
                await _ws.SendMessageAsync(new { type = "chat", text = text });
            else
                await _api.PostAsync("chat/send", new { text = text });

            // Текст убираем только после успешной отправки — иначе он терялся при ошибке.
            InputBox.Text = "";

            // Включаем кулдаун на 15 секунд после успешной отправки
            StartCooldown(15);
        }
        catch (ApiException ex)
        {
            // Если сервер всё равно ругнулся на кулдаун
            if (ex.Message.Contains("секунд") || ex.Message.Contains("Подождите"))
            {
                StartCooldown(15);
            }
            else
            {
                ErrorOccurred?.Invoke("Не удалось отправить сообщение", ex.Message);
            }
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke("Не удалось отправить сообщение", ex.Message);
        }
    }

    private void StartCooldown(int seconds)
    {
        _cooldownSeconds = seconds;
        SendButton.IsEnabled = false;
        SendButton.Content = $"Ждите {_cooldownSeconds}с";
        _cooldownTimer.Start();
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Send_Click(sender, e);
    }

    private void ScrollToBottom()
    {
        if (ScrollViewer != null) ScrollViewer.ScrollToEnd();
    }

    /// <summary>Помечает свои сообщения, чтобы рисовать их справа.</summary>
    private void MarkMine(ChatMessage message)
    {
        var nick = _auth?.CurrentPlayer?.Nick;
        message.IsMine = !string.IsNullOrEmpty(nick) &&
                         string.Equals(message.Nick, nick, StringComparison.OrdinalIgnoreCase);
    }

    private class ChatHistoryResponse
    {
        public List<ChatMessage> Messages { get; set; } = new();
    }
}