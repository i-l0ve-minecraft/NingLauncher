namespace NingLauncher.Models;

public class RuleCategory
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<RuleItem> Rules { get; set; } = new();
}

public class RuleItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
}

public class RulesResponse
{
    public List<RuleCategory> Categories { get; set; } = new();
}