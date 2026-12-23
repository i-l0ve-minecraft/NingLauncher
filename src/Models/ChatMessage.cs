namespace NingLauncher.Models;

public class ChatMessage
{
    public string Id { get; set; } = "";
    public string Nick { get; set; } = "";
    public string Text { get; set; } = "";
    public string Source { get; set; } = "web"; // "web" или "mc"
    public long Timestamp { get; set; }

    public string TimeStr => Timestamp > 0
        ? DateTimeOffset.FromUnixTimeMilliseconds(Timestamp).LocalDateTime.ToString("HH:mm")
        : "";

    // Определяет, отображать ли плашку "mc"
    public bool IsMc => Source == "mc";

    /// <summary>Сообщение отправлено текущим игроком — рисуем справа и с акцентным фоном.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsMine { get; set; }
}