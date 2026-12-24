namespace NingLauncher.Core.Import;

[Flags]
public enum ImportParts
{
    None = 0, Settings = 1, Mods = 2, Config = 4, Worlds = 8,
    Resources = 16, Screenshots = 32, Servers = 64,
    All = Settings | Mods | Config | Worlds | Resources | Screenshots | Servers
}

public sealed record ImportCandidate
{
    public string Key { get; init; } = "";
    public string Launcher { get; init; } = "";
    public string Name { get; init; } = "";
    public string GameDirectory { get; init; } = "";
    public string MinecraftVersion { get; init; } = "";
    public string Loader { get; init; } = "";
    public string LoaderVersion { get; init; } = "";
    public int? MemoryMb { get; init; }
    public string Problem { get; init; } = "";
    public bool Supported => Problem.Length == 0;
    public string Description => $"{Launcher} · Minecraft {MinecraftVersion} · {(Loader.Length == 0 ? "Vanilla" : Loader + " " + LoaderVersion)}";
}

public sealed record DiscoveryResult(IReadOnlyList<ImportCandidate> Candidates, IReadOnlyList<string> Warnings);
public sealed record ImportFile(string Source, string Relative, long Length, DateTime Modified);
public sealed record ImportPlan(ImportCandidate Candidate, ImportParts Parts, IReadOnlyList<ImportFile> Files)
{
    public long Bytes => Files.Sum(f => f.Length);
}
