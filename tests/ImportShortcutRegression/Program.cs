using System.Text.Json;
using NingLauncher;
using NingLauncher.Core.Import;
using NingLauncher.Core.Launch;
using NingLauncher.Services;

string root = Path.Combine(Path.GetTempPath(), "ning-import-regression-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root); Environment.SetEnvironmentVariable("NINGLAUNCHER_HOME", Path.Combine(root, "own"));
int passed = 0;
try
{
    await Test("Prism exact Fabric and opted-in RAM", () =>
    {
        var c = Prism("PrismLauncher/instances/Fabric"); Assert(c.Supported && c.MinecraftVersion == "1.21.1" && c.Loader == "fabric" && c.LoaderVersion == "0.16.9" && c.MemoryMb == 4096);
    });
    await Test("MultiMC vanilla, global RAM not guessed", () =>
    {
        var c = Prism("MultiMC/instances/Vanilla", "", "", "OverrideMemory=false\nMaxMemAlloc=8192"); Assert(c.Supported && c.Launcher == "MultiMC" && c.MemoryMb == null);
    });
    await Test("PolyMC NeoForge exact version", () =>
    { var c = Prism("PolyMC/instances/Neo", "net.neoforged", "21.1.80"); Assert(c.Supported && c.Loader == "neoforge" && c.LoaderVersion == "21.1.80"); });
    await Test("Forge never silently becomes vanilla", () =>
    { var c = Prism("forge", "net.minecraftforge", "51.0.0"); Assert(!c.Supported && c.Loader == "forge"); });
    await Test("Quilt visibly unsupported", () =>
    { var c = Prism("quilt", "org.quiltmc.quilt-loader", "0.26.0"); Assert(!c.Supported && c.Loader == "quilt"); });
    await Test("unknown Prism component visibly unsupported", () =>
    { var c = Prism("custom", "custom.loader", "1"); Assert(!c.Supported); });
    await Test("missing exact loader cannot import", () =>
    { var c = Prism("missingloader", "net.fabricmc.fabric-loader", ""); Assert(!c.Supported); });
    await Test("missing game directory is not invented", () =>
    {
        var c = Prism("missingdir"); Directory.Delete(c.GameDirectory);
        Assert(!Scan(Path.GetDirectoryName(c.GameDirectory)!).Candidates.Single().Supported);
    });
    await Test("malformed manifest isolated from valid siblings", () =>
    {
        W("siblings/instances/bad/mmc-pack.json", "{broken"); Prism("siblings/instances/good");
        var r = Scan(P("siblings")); Assert(r.Candidates.Count == 1 && r.Warnings.Count == 1);
    });
    await Test("missing required manifest field warns without losing siblings", () =>
    {
        W("bad-field/instances/bad/mmc-pack.json", "{}"); Prism("bad-field/instances/good");
        var r = Scan(P("bad-field")); Assert(r.Candidates.Count == 1 && r.Warnings.Count == 1);
    });
    await Test("custom components cannot be overwritten by supported loader", () =>
    {
        W("mixed/mmc-pack.json", """{"components":[{"uid":"net.minecraft","version":"1.21.1"},{"uid":"custom.patch","version":"1"},{"uid":"net.fabricmc.fabric-loader","version":"0.16.9"}]}""");
        Directory.CreateDirectory(P("mixed/.minecraft")); Assert(!Scan(P("mixed")).Candidates.Single().Supported);
    });
    await Test("duplicate roots do not duplicate discovery", () =>
    { var r = new LauncherDiscovery().Scan(new[] { P("PrismLauncher"), P("PrismLauncher/instances/Fabric") }, Paths.AppDir); Assert(r.Candidates.Count == 1); });
    await Test("own data directory excluded", () =>
    { W("own/instances/internal/mmc-pack.json", "{\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.21.1\"}]}"); Directory.CreateDirectory(P("own/instances/internal/.minecraft")); Assert(Scan(Paths.AppDir).Candidates.Count == 0); });
    await Test("scan cancellation", () =>
    { using var ct = new CancellationTokenSource(); ct.Cancel(); ThrowsSync<OperationCanceledException>(() => Scan(root, ct.Token)); });
    await Test("installed CurseForge NeoForge", () =>
    {
        W("curse/minecraftinstance.json", """{"name":"Curse pack","gameVersion":"1.21.1","baseModLoader":{"name":"neoforge-21.1.80"},"allocatedMemory":6144}""");
        var c = Scan(P("curse")).Candidates.Single(); Assert(c.Supported && c.LoaderVersion == "21.1.80" && c.MemoryMb == 6144);
    });
    await Test("CurseForge exported unresolved mods rejected", () =>
    {
        W("curseexport/manifest.json", """{"name":"Export","minecraft":{"version":"1.21.1","modLoaders":[{"id":"fabric-0.16.9","primary":true}]},"files":[{"projectID":1,"fileID":2}]}""");
        Assert(!Scan(P("curseexport")).Candidates.Single().Supported);
    });
    await Test("Modrinth metadata object and exact loader", () =>
    {
        W("modrinth/profile.json", """{"metadata":{"name":"Mod pack","game_version":"1.21.1","loader":"fabric","loader_version":{"id":"0.16.9"}}}""");
        var c = Scan(P("modrinth")).Candidates.Single(); Assert(c.Supported && c.LoaderVersion == "0.16.9");
    });
    await Test("Minecraft profile and gameDir with spaces", () =>
    {
        Directory.CreateDirectory(P("game with spaces"));
        W("minecraft/launcher_profiles.json", JsonSerializer.Serialize(new { profiles = new { stable = new { name = "Stable", lastVersionId = "1.21.1", gameDir = P("game with spaces"), javaArgs = "-Xmx4G -javaagent:untrusted.jar" } } }));
        var c = Scan(P("minecraft")).Candidates.Single(); Assert(c.Supported && c.GameDirectory == P("game with spaces") && c.MemoryMb == 4096);
    });
    await Test("Minecraft Store manifest", () =>
    {
        W("store/launcher_profiles_microsoft_store.json", """{"profiles":{"one":{"name":"Store","lastVersionId":"1.21.1"}}}""");
        Assert(Scan(P("store")).Candidates.Single().Supported);
    });
    await Test("relative gameDir resolved relative to launcher", () =>
    {
        Directory.CreateDirectory(P("relative/game")); W("relative/launcher_profiles.json", """{"profiles":{"p":{"lastVersionId":"1.21.1","gameDir":"game"}}}""");
        Assert(Scan(P("relative")).Candidates.Single().GameDirectory == Path.GetFullPath(P("relative/game")));
    });
    await Test("latest-release is not guessed", () =>
    {
        W("latest/launcher_profiles.json", """{"profiles":{"p":{"lastVersionId":"latest-release"}}}""");
        Assert(!Scan(P("latest")).Candidates.Single().Supported);
    });
    await Test("version traversal rejected without opening outside", () =>
    {
        W("traversal/launcher_profiles.json", """{"profiles":{"p":{"lastVersionId":"../../private"}}}""");
        Assert(!Scan(P("traversal")).Candidates.Single().Supported);
    });
    await Test("Minecraft exact Fabric from libraries", () =>
    {
        W("fabric/.minecraft/versions/fabric-test/fabric-test.json", """{"id":"fabric-test","inheritsFrom":"1.21.1","mainClass":"net.fabricmc.loader.impl.launch.knot.KnotClient","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.9"}]}""");
        var c = Scan(P("fabric/.minecraft")).Candidates.Single(); Assert(c.Supported && c.Loader == "fabric" && c.LoaderVersion == "0.16.9");
    });
    await Test("mixed Minecraft loaders cannot mask unsupported Forge", () =>
    {
        W("mixedmc/.minecraft/versions/mixed/mixed.json", """{"id":"mixed","inheritsFrom":"1.21.1","libraries":[{"name":"net.minecraftforge:forge:1.21.1-52.0.0"},{"name":"net.fabricmc:fabric-loader:0.16.9"}]}""");
        Assert(!Scan(P("mixedmc/.minecraft")).Candidates.Single().Supported);
    });
    await Test("custom Minecraft descriptor not treated as vanilla", () =>
    {
        W("custommc/.minecraft/versions/custom/custom.json", """{"id":"custom","inheritsFrom":"1.21.1","mainClass":"unknown.Main"}""");
        Assert(!Scan(P("custommc/.minecraft")).Candidates.Single().Supported);
    });
    await Test("key is stable and contains no absolute path", () =>
    { var c = Scan(P("PrismLauncher")).Candidates.Single(); Assert(c.Key == Scan(P("PrismLauncher")).Candidates.Single().Key && c.Key.Length == 64 && c.Key.All(char.IsAsciiHexDigit)); });
    var source = Prism("copy-source", "", "");
    foreach (string file in new[] { "options.txt", "optionsof.txt", "mods/a.jar", "mods/b.jar.disabled", "config/x.toml", "defaultconfigs/d.cfg", "kubejs/server_scripts/test.js", "scripts/a.zs", "saves/world/level.dat", "resourcepacks/a.zip", "shaderpacks/b.zip", "screenshots/a.png", "servers.dat" })
        FileAt(Path.Combine(source.GameDirectory, file), "fixture:" + file);
    foreach (string file in new[] { "accounts.json", "launcher_accounts.json", "launcher_profiles.json", "auth.json", "instance.cfg", "logs/latest.log", "versions/test/test.json", "libraries/a.jar", "java.exe", "command.bat" })
        FileAt(Path.Combine(source.GameDirectory, file), "never-copy");
    var sourceSnapshot = Snapshot(source.GameDirectory);
    await Test("allowlist includes all selected data and excludes account/runtime files", () =>
    {
        var p = ImportCopier.Plan(source, ImportParts.All); Assert(p.Files.Count == 13 && p.Files.All(f => !File.ReadAllText(f.Source).Contains("never-copy")));
    });
    await TestAsync("unchecked categories not copied", async () =>
    {
        var plan = ImportCopier.Plan(source, ImportParts.Worlds | ImportParts.Settings);
        await ImportCopier.CopyAsync(plan, P("selected-copy"));
        Assert(File.Exists(P("selected-copy/saves/world/level.dat")) && File.Exists(P("selected-copy/options.txt")) && !Directory.Exists(P("selected-copy/mods")));
    });
    await TestAsync("byte exact copying and immutable source", async () =>
    {
        await ImportCopier.CopyAsync(ImportCopier.Plan(source, ImportParts.All), P("exact-copy"));
        foreach (var f in ImportCopier.Plan(source, ImportParts.All).Files) Assert(File.ReadAllBytes(f.Source).SequenceEqual(File.ReadAllBytes(P("exact-copy/" + f.Relative))));
        Assert(Snapshot(source.GameDirectory) == sourceSnapshot);
    });
    await TestAsync("existing destination never overwritten or deleted", async () =>
    {
        W("existing/keep", "untouched"); await Throws<IOException>(() => ImportCopier.CopyAsync(ImportCopier.Plan(source, ImportParts.All), P("existing")));
        Assert(File.ReadAllText(P("existing/keep")) == "untouched");
    });
    await TestAsync("copy into source rejected", async () =>
    { await Throws<IOException>(() => ImportCopier.CopyAsync(ImportCopier.Plan(source, ImportParts.All), Path.Combine(source.GameDirectory, "nested"))); Assert(!Directory.Exists(Path.Combine(source.GameDirectory, "nested"))); });
    await TestAsync("copy pre-cancelled leaves no destination", async () =>
    {
        using var ct = new CancellationTokenSource(); ct.Cancel();
        await Throws<OperationCanceledException>(() => ImportCopier.CopyAsync(ImportCopier.Plan(source, ImportParts.All), P("cancelled"), ct: ct.Token)); Assert(!Directory.Exists(P("cancelled")));
    });
    await TestAsync("copy cancelled mid-stream removes staged files", async () =>
    {
        File.WriteAllBytes(Path.Combine(source.GameDirectory, "mods", "large.jar"), new byte[512 * 1024]);
        using var ct = new CancellationTokenSource();
        await Throws<OperationCanceledException>(() => ImportCopier.CopyAsync(ImportCopier.Plan(source, ImportParts.Mods), P("mid-cancel"), new InlineProgress(_ => ct.Cancel()), ct.Token));
        Assert(!Directory.Exists(P("mid-cancel"))); File.Delete(Path.Combine(source.GameDirectory, "mods", "large.jar"));
    });
    await TestAsync("changed source after preview rejected and stage removed", async () =>
    {
        var p = ImportCopier.Plan(source, ImportParts.Settings); File.AppendAllText(Path.Combine(source.GameDirectory, "options.txt"), "changed");
        await Throws<IOException>(() => ImportCopier.CopyAsync(p, P("changed"))); Assert(!Directory.Exists(P("changed")));
    });
    await TestAsync("forged plan traversal cannot escape destination", async () =>
    {
        var bad = new ImportPlan(source, ImportParts.Worlds, new[] { new ImportFile(P("outside"), "../../outside", 0, DateTime.UtcNow) });
        await Throws<IOException>(() => ImportCopier.CopyAsync(bad, P("forged"))); Assert(!Directory.Exists(P("forged")));
    });
    await Test("source symlink is rejected", () =>
    {
        string link = Path.Combine(source.GameDirectory, "mods", "linked"); Directory.CreateSymbolicLink(link, P("exact-copy"));
        try { ThrowsSync<IOException>(() => ImportCopier.Plan(source, ImportParts.Mods)); } finally { Directory.Delete(link); }
    });
    await Test("discovery does not follow directory links", () =>
    {
        string link = P("linked-launcher"); Directory.CreateSymbolicLink(link, P("PrismLauncher"));
        var r = Scan(link); Assert(r.Candidates.Count == 0 && r.Warnings.Count == 1); Directory.Delete(link);
    });
    await TestAsync("new source link introduced after plan is rejected", async () =>
    {
        var p = ImportCopier.Plan(source, ImportParts.Servers); string f = Path.Combine(source.GameDirectory, "servers.dat");
        string old = File.ReadAllText(f); File.Delete(f); File.CreateSymbolicLink(f, P("existing/keep"));
        try { await Throws<IOException>(() => ImportCopier.CopyAsync(p, P("link-swap"))); Assert(!Directory.Exists(P("link-swap"))); }
        finally { File.Delete(f); File.WriteAllText(f, old); }
    });
    var cfg = new Config { ImportDiscoveryDone = false, ActiveAccount = "offline:fixture", Accounts = new() { new Account { Name = "Fixture", Uuid = "fixture-uuid" } } };
    await TestAsync("import transaction persists manifest and config without hooks", async () =>
    {
        var i = await LauncherImportService.ImportAsync(ImportCopier.Plan(source, ImportParts.Worlds), cfg);
        Assert(!i.IsExternal && i.PreLaunch == "" && i.Wrapper == "" && i.PostExit == "" && i.JavaPath == "" && i.RamMbOverride == null);
        Assert(cfg.Instances.Contains(i) && InstanceStore.LoadManifest(i.Dir)?.ImportSourceKey == source.Key && Config.Load().Instances.Count == 1);
        Assert(Config.Load().Accounts.Single().Name == "Fixture" && Config.Load().ActiveAccount == "offline:fixture");
    });
    await TestAsync("duplicate import does not create second instance", async () =>
    { await Throws<IOException>(() => LauncherImportService.ImportAsync(ImportCopier.Plan(source, ImportParts.All), cfg)); Assert(cfg.Instances.Count == 1); });
    await TestAsync("same name yields a new unique ID, no overwritten data", async () =>
    {
        var c = Prism("another-source", "", "") with { Name = source.Name };
        var i = await LauncherImportService.ImportAsync(ImportCopier.Plan(c, ImportParts.Worlds), cfg); Assert(cfg.Instances.Count == 2 && i.Id != cfg.Instances[0].Id);
    });
    await TestAsync("config-save failure rolls back only new instance", async () =>
    {
        var c = Prism("rollback-source", "", ""); int before = cfg.Instances.Count;
        Directory.CreateDirectory(Paths.ConfigFile + ".tmp");
        try { await Throws<Exception>(() => LauncherImportService.ImportAsync(ImportCopier.Plan(c, ImportParts.Worlds), cfg)); }
        finally { Directory.Delete(Paths.ConfigFile + ".tmp"); }
        Assert(cfg.Instances.Count == before && cfg.Instances.All(i => Directory.Exists(i.Dir)) && !Directory.GetDirectories(Paths.InstancesDir).Any(d => InstanceStore.LoadManifest(d)?.ImportSourceKey == c.Key));
    });
    await TestAsync("exact loader metadata and RAM persisted for first play", async () =>
    {
        var c = Scan(P("PrismLauncher")).Candidates.Single();
        var i = await LauncherImportService.ImportAsync(ImportCopier.Plan(c, ImportParts.Settings), cfg);
        Assert(i.ImportedRuntimePending && i.ImportedLoaderVersion == "0.16.9" && i.RamMbOverride == 4096 && i.Loader == "fabric");
    });
    await Test("discovery completion survives restart independently of telemetry flag", () =>
    { cfg.ImportDiscoveryDone = true; cfg.FirstRunDone = false; cfg.Save(true); Assert(Config.Load().ImportDiscoveryDone && !Config.Load().FirstRunDone); });
    await Test("empty CLI opens normal mode", () => { Assert(LaunchArguments.Parse(Array.Empty<string>()).InstanceId == null); });
    await Test("explicit home is normalized and preserved", () =>
    { var a = LaunchArguments.Parse(new[] { "--data-dir", P("home space"), "--launch-instance", "pack-1" }); Assert(a.InstanceId == "pack-1" && a.DataDirectory == P("home space")); });
    await Test("unknown/missing/duplicate CLI rejected", () =>
    {
        foreach (var args in new[] { new[] { "--wat", "x" }, new[] { "--launch-instance" }, new[] { "--launch-instance", "a", "--launch-instance", "b" }, new[] { "--data-dir", "relative" } })
            ThrowsSync<ArgumentException>(() => LaunchArguments.Parse(args));
    });
    await Test("path traversal and command separators rejected in instance ID", () =>
    { foreach (string id in new[] { "../x", "..", "C:\\foo", "a/b", "a&calc", "a\"b", "", "a\nb" }) Assert(!LaunchArguments.IsInstanceId(id)); });
    await Test("argument quoting handles quotes trailing slashes and Unicode", () =>
    {
        Assert(LaunchArguments.Quote("a\"b") == "\"a\\\"b\"");
        Assert(LaunchArguments.Quote("C:\\Папка с пробелами\\") == "\"C:\\Папка с пробелами\\\\\"");
        ThrowsSync<ArgumentException>(() => LaunchArguments.Quote("a\nb"));
    });
    await Test("shortcut arguments contain ID/home only, not account or name", () =>
    {
        string args = LaunchArguments.ForShortcut("pack-1", Paths.AppDir);
        Assert(args == "--launch-instance \"pack-1\" --data-dir " + LaunchArguments.Quote(Paths.AppDir) && !args.Contains("Fixture"));
    });
    await Test("data-directory lease blocks second writer and is reusable", () =>
    {
        using (var lease = LauncherDataLease.Acquire(Paths.AppDir)) ThrowsSync<IOException>(() => LauncherDataLease.Acquire(Paths.AppDir));
        using var next = LauncherDataLease.Acquire(Paths.AppDir); Assert(next.CanWrite);
    });
    Console.WriteLine($"{passed}/{passed} import/shortcut regression cases passed. No Windows COM or Minecraft runtime executed.");
}
finally { Directory.Delete(root, true); }

string P(string relative) => Path.Combine(root, relative);
void FileAt(string path, string value) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, value); }
void W(string relative, string value) => FileAt(P(relative), value);
DiscoveryResult Scan(string path, CancellationToken ct = default) => new LauncherDiscovery().Scan(new[] { path }, Paths.AppDir, ct);
ImportCandidate Prism(string relative, string loader = "net.fabricmc.fabric-loader", string version = "0.16.9", string memory = "OverrideMemory=true\nMaxMemAlloc=4096")
{
    var components = new List<object> { new { uid = "net.minecraft", version = "1.21.1" }, new { uid = "org.lwjgl3", version = "3.3.3" } };
    if (loader.Length > 0) components.Add(new { uid = loader, version });
    W(relative + "/mmc-pack.json", JsonSerializer.Serialize(new { components })); W(relative + "/instance.cfg", "name=Тестовая сборка\n" + memory);
    Directory.CreateDirectory(P(relative + "/.minecraft")); return Scan(P(relative)).Candidates.Single();
}
string Snapshot(string directory) => string.Join("\n", Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Order().Select(f => f + ":" + File.GetLastWriteTimeUtc(f).Ticks + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
void Assert(bool value) { if (!value) throw new Exception("Assertion failed"); }
async Task Test(string name, Action action) { await TestAsync(name, () => { action(); return Task.CompletedTask; }); }
async Task TestAsync(string name, Func<Task> action) { await action(); passed++; Console.WriteLine("PASS " + name); }
void ThrowsSync<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }
async Task Throws<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }
sealed class InlineProgress(Action<(long Done, long Total)> action) : IProgress<(long Done, long Total)> { public void Report((long Done, long Total) value) => action(value); }
