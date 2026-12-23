namespace NingLauncher.Models;

public class AdminApplication
{
    public string Id { get; set; } = "";
    public string Nick { get; set; } = "";
    public string Telegram { get; set; } = "";
    public string Status { get; set; } = "pending";
    public long CreatedAt { get; set; }
}

public class RewardItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public class TagItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
}