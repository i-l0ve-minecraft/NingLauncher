using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NingLauncher.Services;

namespace NingLauncher.Core.Import;

/// <summary>Bounded, read-only discovery. Parses data manifests, never executes launcher code.</summary>
public sealed class LauncherDiscovery
{
    private readonly Dictionary<string, ImportCandidate> _found = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _visited = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _warnings = new();
    private CancellationToken _ct;
    private string _ownDirectory = "";
    private const int MaxCandidates = 1000;
    public static IEnumerable<string> DefaultRoots(string executableDirectory)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var bases = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), home,
            Path.Combine(home, "Games"), Path.Combine(home, "curseforge", "minecraft"),
            Path.Combine(home, "Documents", "Curse", "Minecraft"), executableDirectory,
            Path.GetDirectoryName(executableDirectory) ?? executableDirectory };
        foreach (var b in bases.Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            yield return b;
            foreach (string name in LauncherFolders) yield return Path.Combine(b, name);
            yield return Path.Combine(b, "Programs");
        }
        yield return Path.Combine(home, ".minecraft");
    }
    private static readonly string[] LauncherFolders = { ".minecraft", "PrismLauncher", "MultiMC", "PolyMC",
        "CurseForge", "curseforge", "ModrinthApp", "com.modrinth.theseus", "ATLauncher", "GDLauncher", "TLauncher", "HMCL", "PCL", "PCL2" };

    public DiscoveryResult Scan(IEnumerable<string> roots, string ownDirectory, CancellationToken ct = default)
    {
        _ct = ct; _ownDirectory = Path.GetFullPath(ownDirectory); _found.Clear(); _visited.Clear(); _warnings.Clear();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            ct.ThrowIfCancellationRequested();
            try { Visit(Path.GetFullPath(root), _ownDirectory, 0); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { Warn(Path.GetFileName(root) + ": каталог недоступен — " + ex.Message); }
        }
        return new(_found.Values.OrderBy(x => x.Launcher).ThenBy(x => x.Name).ToList(), _warnings.ToList());
    }
    private void Visit(string dir, string own, int depth)
    {
        _ct.ThrowIfCancellationRequested();
        if (_visited.Count >= 4000) { Warn("Достигнут предел поиска. Выберите папку нужного лаунчера вручную."); return; }
        if (Inside(dir, own) || !Directory.Exists(dir) || !_visited.Add(dir)) return;
        try
        {
            SafeFiles.RejectLinks(dir);
            if (File.Exists(Path.Combine(dir, "mmc-pack.json"))) { Prism(dir); return; }
            if (File.Exists(Path.Combine(dir, "minecraftinstance.json"))) { Curse(dir, "minecraftinstance.json"); return; }
            if (File.Exists(Path.Combine(dir, "manifest.json")))
            {
                using var doc = ReadJson(dir, "manifest.json");
                if (doc.RootElement.TryGetProperty("minecraft", out _)) { Curse(dir, "manifest.json"); return; }
            }
            if (File.Exists(Path.Combine(dir, "profile.json"))) { Modrinth(dir); return; }
            if (File.Exists(Path.Combine(dir, "launcher_profiles.json"))) { Minecraft(dir); return; }
            if (File.Exists(Path.Combine(dir, "launcher_profiles_microsoft_store.json"))) { Minecraft(dir, "launcher_profiles_microsoft_store.json"); return; }
            // A manually selected game folder without profiles can still have installed version descriptors.
            if (Directory.Exists(Path.Combine(dir, "versions")) && (Path.GetFileName(dir).Equals(".minecraft", StringComparison.OrdinalIgnoreCase) || depth == 0))
                Minecraft(dir, "");
            if (depth >= 3) return;
            foreach (var child in Directory.EnumerateDirectories(dir).Take(1001))
            {
                _ct.ThrowIfCancellationRequested();
                string name = Path.GetFileName(child);
                bool container = name.Equals("instances", StringComparison.OrdinalIgnoreCase) || name.Equals("profiles", StringComparison.OrdinalIgnoreCase);
                bool known = LauncherFolders.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Equals("Programs", StringComparison.OrdinalIgnoreCase) || name.Equals("minecraft", StringComparison.OrdinalIgnoreCase);
                bool isContainer = new[] { "instances", "profiles" }.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase);
                if (container || known || isContainer) Visit(child, own, depth + 1);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        { Warn(Path.GetFileName(dir) + ": " + ex.Message); }
    }
    private void Prism(string dir)
    {
        using var doc = ReadJson(dir, "mmc-pack.json");
        string mc = "", loader = "", version = ""; bool custom = false; int loaderCount = 0;
        foreach (var c in doc.RootElement.GetProperty("components").EnumerateArray())
        {
            string uid = S(c, "uid");
            if (uid == "net.minecraft") mc = S(c, "version");
            else if (uid is "net.fabricmc.fabric-loader" or "net.minecraftforge" or "net.neoforged" or "org.quiltmc.quilt-loader")
            { loaderCount++; loader = uid.Contains("fabric") ? "fabric" : uid.Contains("neoforged") ? "neoforge" : uid.Contains("quilt") ? "quilt" : "forge"; version = S(c, "version"); }
            else if (uid != "org.lwjgl" && uid != "org.lwjgl3") { custom = true; }
        }
        if (custom || loaderCount > 1) { loader = "custom"; version = ""; }
        var cfg = ReadIni(Path.Combine(dir, "instance.cfg"));
        string game = Directory.Exists(Path.Combine(dir, ".minecraft")) ? Path.Combine(dir, ".minecraft") : Path.Combine(dir, "minecraft");
        string brand = dir.Contains("MultiMC", StringComparison.OrdinalIgnoreCase) ? "MultiMC" : dir.Contains("PolyMC", StringComparison.OrdinalIgnoreCase) ? "PolyMC" : "PrismLauncher";
        Add(brand, cfg.GetValueOrDefault("name", Path.GetFileName(dir)), game, "instance", mc, loader, version,
            cfg.GetValueOrDefault("OverrideMemory", "").Equals("true", StringComparison.OrdinalIgnoreCase) ? Memory(cfg.GetValueOrDefault("MaxMemAlloc", "")) : null);
    }
    private void Curse(string dir, string file)
    {
        using var doc = ReadJson(dir, file); var j = doc.RootElement;
        string mc = S(j, "gameVersion"), loader = "", version = "";
        if (j.TryGetProperty("minecraft", out var minecraft))
        {
            mc = S(minecraft, "version");
            if (minecraft.TryGetProperty("modLoaders", out var loaders))
            {
                var list = loaders.EnumerateArray().ToList();
                var primary = list.FirstOrDefault(x => x.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True);
                if (primary.ValueKind == JsonValueKind.Undefined) primary = list.FirstOrDefault();
                (loader, version) = LoaderId(S(primary, "id"));
            }
        }
        else if (j.TryGetProperty("baseModLoader", out var l) && l.ValueKind == JsonValueKind.Object)
        {
            (loader, version) = LoaderId(S(l, "name"));
            if (mc.Length == 0) mc = S(l, "minecraftVersion");
        }
        // Manifest export directories contain overrides, installed instances store data at the root.
        string game = file == "manifest.json" && Directory.Exists(Path.Combine(dir, "overrides")) ? Path.Combine(dir, "overrides") : dir;
        Add("CurseForge", S(j, "name", Path.GetFileName(dir)), game, "instance", mc, loader, version,
            j.TryGetProperty("allocatedMemory", out var mem) ? Memory(mem.ToString()) : null,
            file == "manifest.json" && j.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0
                ? "Экспорт CurseForge содержит ссылки на моды, а не установленные файлы. Выберите установленную сборку." : "");
    }
    private void Modrinth(string dir)
    {
        using var doc = ReadJson(dir, "profile.json"); var root = doc.RootElement;
        var j = root.TryGetProperty("metadata", out var m) && m.ValueKind == JsonValueKind.Object ? m : root;
        string loader = S(j, "loader").ToLowerInvariant(); if (loader == "vanilla") loader = "";
        string version = S(j, "loader_version");
        if (j.TryGetProperty("loader_version", out var lv) && lv.ValueKind == JsonValueKind.Object) version = S(lv, "id", S(lv, "version"));
        string mc = S(j, "game_version", S(j, "gameVersion"));
        if (version.StartsWith(mc + "-", StringComparison.Ordinal)) version = version[(mc.Length + 1)..];
        Add("Modrinth App", S(j, "name", Path.GetFileName(dir)), dir, "instance", mc, loader, version, null);
    }
    private void Minecraft(string dir, string manifest = "launcher_profiles.json")
    {
        if (manifest.Length > 0)
        {
            using var doc = ReadJson(dir, manifest);
            foreach (var item in doc.RootElement.GetProperty("profiles").EnumerateObject().Take(MaxCandidates + 1))
            {
                _ct.ThrowIfCancellationRequested();
                try
                {
                    var p = item.Value; string id = S(p, "lastVersionId");
                    string game = S(p, "gameDir", dir);
                    if (!Path.IsPathRooted(game)) game = Path.Combine(dir, game);
                    var (mc, loader, version, problem) = DescribeVersion(dir, id);
                    Add("Minecraft / совместимый", S(p, "name", item.Name), game, item.Name, mc, loader, version,
                        ParseMemory(S(p, "javaArgs")), problem);
                }
                catch (Exception ex) when (ex is IOException or JsonException or ArgumentException)
                { Warn("Профиль " + item.Name + ": " + ex.Message); }
            }
        }
        else
        {
            string versions = Path.Combine(dir, "versions"); SafeFiles.RejectLinks(versions);
            if (!Directory.Exists(versions)) return;
            foreach (var v in Directory.EnumerateDirectories(versions).Take(200))
            {
                string id = Path.GetFileName(v); var (mc, loader, version, problem) = DescribeVersion(dir, id);
                Add("Minecraft / совместимый", id, dir, id, mc, loader, version, null, problem);
            }
        }
    }
    private static (string Mc, string Loader, string Version, string Problem) DescribeVersion(string dir, string id)
    {
        if (!SafeVersion(id)) return (id, "", "", "Версия не определена. Запустите этот профиль в исходном лаунчере и повторите поиск.");
        string file = SafeFiles.Under(dir, $"versions/{id}/{id}.json");
        if (!File.Exists(file))
            return Regex.IsMatch(id, @"^(\d+\.\d+(\.\d+)?|\d{2}w\d{2}[a-z])$", RegexOptions.CultureInvariant)
                ? (id, "", "", "") : (id, "", "", "Нет описания установленной версии.");
        using var doc = ReadJson(Path.GetDirectoryName(file)!, Path.GetFileName(file)); var j = doc.RootElement;
        string mc = S(j, "inheritsFrom", id), loader = "", version = "";
        var detectedLoaders = new HashSet<string>();
        if (j.TryGetProperty("libraries", out var libs))
        foreach (var lib in libs.EnumerateArray())
        {
            string[] name = S(lib, "name").Split(':'); if (name.Length < 3) continue;
            string found = name[0] switch { "net.fabricmc" when name[1] == "fabric-loader" => "fabric", "net.neoforged" when name[1] == "neoforge" => "neoforge", "net.minecraftforge" => "forge", "org.quiltmc" when name[1] == "quilt-loader" => "quilt", _ => "" };
            if (found.Length > 0) { detectedLoaders.Add(found); loader = found; version = name[2]; }
        }
        if (detectedLoaders.Count > 1) return (mc, "custom", "", "Обнаружено несколько загрузчиков; автоматический перенос невозможен.");
        string main = S(j, "mainClass");
        string problem = loader.Length == 0 && (mc != id || main.Length > 0 && main != "net.minecraft.client.main.Main" && main != "net.minecraft.launchwrapper.Launch")
            ? "Нестандартная версия: автоматическое восстановление загрузчика не поддерживается." : "";
        if (main == "net.minecraft.launchwrapper.Launch" && loader.Length == 0) problem = "Нестандартный загрузчик не поддерживается.";
        return (mc, loader, version, problem);
    }
    private void Add(string launcher, string name, string game, string profile, string mc, string loader, string version, int? memory, string problem = "")
    {
        game = Path.GetFullPath(game);
        if (Inside(game, _ownDirectory)) return;
        if (_found.Count >= MaxCandidates) { Warn("Найдено более 1000 сборок. Выберите папку нужного лаунчера вручную."); return; }
        SafeFiles.RejectLinks(game);
        if (!Directory.Exists(game)) problem = "Папка игры отсутствует.";
        else if (!SafeVersion(mc)) problem = "Не удалось определить точную версию Minecraft.";
        else if (loader is not ("" or "fabric" or "neoforge")) problem = $"Загрузчик {loader} пока не поддерживается переносом. Исходная сборка не изменится.";
        else if (loader.Length > 0 && !SafeVersion(version)) problem = "Не удалось определить точную версию загрузчика.";
        string identity = game.TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant() + "\n" + profile;
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        _found.TryAdd(key, new() { Key = key, Launcher = launcher, Name = name.Length > 120 ? name[..120] : name,
            GameDirectory = game, MinecraftVersion = mc, Loader = loader, LoaderVersion = version, MemoryMb = memory, Problem = problem });
    }
    public static bool SafeVersion(string value) => value.Length is > 0 and <= 100 && value != "." && value != ".." && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') && value is not ("latest-release" or "latest-snapshot");
    private static bool Inside(string path, string root) => path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static string S(JsonElement j, string key, string fallback = "") => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;
    private static JsonDocument ReadJson(string dir, string name)
    {
        string path = SafeFiles.Under(dir, name); if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new IOException("Манифест больше 4 МиБ.");
        return JsonDocument.Parse(File.ReadAllText(path), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 48 });
    }
    private static Dictionary<string, string> ReadIni(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return result; SafeFiles.RejectLinks(path);
        if (new FileInfo(path).Length > 1024 * 1024) throw new IOException("Слишком большой instance.cfg.");
        foreach (string line in File.ReadLines(path)) { int i = line.IndexOf('='); if (i > 0) result[line[..i].Trim()] = line[(i + 1)..].Trim(); }
        return result;
    }
    private static (string Loader, string Version) LoaderId(string value)
    {
        foreach (string loader in new[] { "neoforge", "fabric", "forge", "quilt" })
            if (value.StartsWith(loader + "-", StringComparison.OrdinalIgnoreCase)) return (loader, value[(loader.Length + 1)..]);
        return value.Length == 0 ? ("", "") : ("custom", value);
    }
    private static int? Memory(string value) => int.TryParse(value, out int n) && n is >= 512 and <= 65536 ? n : null;
    private static int? ParseMemory(string args)
    {
        var m = Regex.Match(args, @"(?:^|\s)-Xmx(\d{1,5})([mMgG])(?:\s|$)", RegexOptions.CultureInvariant);
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int n)) return null;
        return Memory((m.Groups[2].Value.Equals("g", StringComparison.OrdinalIgnoreCase) ? n * 1024 : n).ToString());
    }
    private void Warn(string message) { if (_warnings.Count < 60 && !_warnings.Contains(message)) _warnings.Add(message); }
}
