namespace NingLauncher.Models;

public class CosmeticItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string CssClass { get; set; } = "";
    public string Description { get; set; } = "";
}

public class MyCosmeticsResponse
{
    public List<string> Items { get; set; } = new();
    public Dictionary<string, string> Active { get; set; } = new(); // type -> itemId
}