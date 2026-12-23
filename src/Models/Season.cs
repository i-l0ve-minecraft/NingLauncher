namespace NingLauncher.Models;

public sealed class Season
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Players { get; set; } = new();
    public List<SeasonEvent> Events { get; set; } = new();
    public override string ToString() => Name;
}

public sealed class SeasonEvent
{
    public int Year { get; set; }
    public int Day { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string LongDescription { get; set; } = "";
    public bool Clickable { get; set; }
    public string DateText { get; set; } = "";
    public List<string> Images { get; set; } = new();
}