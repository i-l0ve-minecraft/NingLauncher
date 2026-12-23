namespace NingLauncher.Models;

public sealed class PlayerProfile
{
    public string Nick { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string Description { get; set; } = "";
    public string LongDescription { get; set; } = "";
    public bool DescriptionHidden { get; set; }
    public string? ActiveGlow { get; set; }
    public List<string> Tags { get; set; } = new();

    public string AvatarUrl => $"https://mc-heads.net/avatar/{Nick}/64";
}