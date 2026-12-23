namespace NingLauncher.Models;

public class RecommendedMod
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Url { get; set; } = "";
    public string Version { get; set; } = "";
    public string Loader { get; set; } = "";
    public bool EnabledByDefault { get; set; }
}