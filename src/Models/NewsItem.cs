using NingLauncher.Services;

namespace NingLauncher.Models;

public sealed class NewsItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Image { get; set; } = "";
    public string Author { get; set; } = "";
    public long CreatedAt { get; set; }
    public bool Pinned { get; set; }

    public string ImageUrl => ApiClient.MediaUrl(Image);

    // НОВОЕ: Форматированная дата для списка новостей
    public string FormattedDate => CreatedAt > 0
        ? System.DateTimeOffset.FromUnixTimeMilliseconds(CreatedAt).LocalDateTime.ToString("dd.MM.yyyy")
        : "";
}