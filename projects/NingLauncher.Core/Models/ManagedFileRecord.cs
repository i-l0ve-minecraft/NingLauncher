namespace NingLauncher.Services;
public sealed class ManagedFileRecord
{
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Algorithm { get; set; } = "SHA256";
}
