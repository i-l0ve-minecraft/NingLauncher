using NingLauncher.Services;

namespace NingLauncher.Models;

public sealed class Kingdom
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortDescription { get; set; } = "";
    public string Ruler { get; set; } = "";
    public string Flag { get; set; } = "";
    public string Photo { get; set; } = "";
    public List<string> Members { get; set; } = new();

    // НОВОЕ: Полный URL для картинки флага
    public string FlagUrl => ApiClient.MediaUrl(Flag);
}