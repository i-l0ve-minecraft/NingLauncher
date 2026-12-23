using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NingLauncher.Models;

namespace NingLauncher.Services;

public sealed class WebSocketService
{
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private string? _token;

    public event Action<List<OnlinePlayer>, int>? OnlineUpdated;
    public event Action<ChatMessage>? ChatMessageReceived;
    public event Action<string>? StatusUpdated;
    public event Action? ConnectionChanged;

    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public void Connect(string? token)
    {
        _token = token;
        Disconnect();

        if (string.IsNullOrEmpty(_token)) return;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        // Переподключение: раньше после любого обрыва онлайн-список умирал до перезапуска.
        _ = Task.Run(() => RunAsync(_token!, ct));
    }

    public void Disconnect()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        var socket = _socket;
        _socket = null;
        try { socket?.Dispose(); } catch { }

        ConnectionChanged?.Invoke();
    }

    public async Task SendMessageAsync(object message)
    {
        var socket = _socket;
        if (socket == null || socket.State != WebSocketState.Open) return;

        try
        {
            await SendRawAsync(socket, message, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private async Task RunAsync(string token, CancellationToken ct)
    {
        int attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            var socket = new ClientWebSocket();
            _socket = socket;

            try
            {
                var uri = new Uri($"{ApiClient.WsUrl}?token={token}");
                await socket.ConnectAsync(uri, ct);
                attempt = 0;
                ConnectionChanged?.Invoke();

                await SendRawAsync(socket, new { type = "get_online" }, ct);
                await ReceiveLoopAsync(socket, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Info($"[WS] Ошибка соединения: {ex.Message}");
            }
            finally
            {
                try { socket.Dispose(); } catch { }
                if (ReferenceEquals(_socket, socket)) _socket = null;
                ConnectionChanged?.Invoke();
            }

            if (ct.IsCancellationRequested) break;

            attempt = Math.Min(attempt + 1, 6);
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 2 * attempt)), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static async Task SendRawAsync(ClientWebSocket socket, object message, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(message);
        var bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[1024 * 4];
        using var ms = new MemoryStream();

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close) break;

            HandleMessage(Encoding.UTF8.GetString(ms.ToArray()));
        }
    }

    private void HandleMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return;

            var type = typeProp.GetString();

            if (type == "online")
            {
                var playersList = new List<OnlinePlayer>();
                if (root.TryGetProperty("players", out var playersArr))
                {
                    foreach (var p in playersArr.EnumerateArray())
                    {
                        playersList.Add(new OnlinePlayer
                        {
                            Nick = p.GetProperty("nick").GetString() ?? "",
                            Uuid = p.TryGetProperty("uuid", out var u) ? u.GetString() ?? "" : ""
                        });
                    }
                }
                int max = root.TryGetProperty("max", out var m) ? m.GetInt32() : 0;
                OnlineUpdated?.Invoke(playersList, max);
            }
            else if (type == "chat")
            {
                if (root.TryGetProperty("message", out var msgProp))
                {
                    var msg = JsonSerializer.Deserialize<ChatMessage>(msgProp.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (msg != null) ChatMessageReceived?.Invoke(msg);
                }
            }
            else if (type == "status")
            {
                var text = root.TryGetProperty("text", out var t) ? t.GetString() : null;
                if (text != null) StatusUpdated?.Invoke(text);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
