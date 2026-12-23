namespace NingLauncher.Models;

/// <summary>Профиль игрока, как его отдаёт NingSite API.</summary>
public sealed class PlayerInfo
{
    public string Nick { get; set; } = "";
    public string Uuid { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool InGamePasswordConfirmed { get; set; }
    public string? ActiveGlow { get; set; }
    public List<string> Tags { get; set; } = new();
    public List<string> Rewards { get; set; } = new();
}