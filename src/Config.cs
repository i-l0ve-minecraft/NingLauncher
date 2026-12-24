using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NingLauncher;

public static class ServerInfo
{
    public const string Name = "NingMine";
    public const string Host = "d2.linterna.cloud";
    public const int Port = 4001;
    public static string Address => $"{Host}:{Port}";
}

public static class Paths
{
    static Paths() { }
    /// <summary>
    /// Корень данных лаунчера. Переменная окружения NINGLAUNCHER_HOME позволяет держать
    /// профиль рядом с программой (портативная установка) или подменить его в тестах.
    /// </summary>
    public static readonly string AppDir = ResolveAppDir();

    /// <summary>Инстансы: versions\&lt;id&gt;\mods, saves, resourcepacks, config, logs...</summary>
    public static readonly string InstancesDir = Path.Combine(AppDir, "versions");

    /// <summary>Общий кэш игры: скачивается один раз на все инстансы.</summary>
    public static readonly string SharedDir = Path.Combine(AppDir, "shared");
    public static readonly string SharedLibraries = Path.Combine(SharedDir, "libraries");
    public static readonly string SharedAssets = Path.Combine(SharedDir, "assets");
    public static readonly string SharedVersions = Path.Combine(SharedDir, "versions");
    public static readonly string SharedRuntime = Path.Combine(SharedDir, "runtime");
    public static readonly string SharedResources = Path.Combine(SharedDir, "resources");

    public static readonly string ConfigFile = Path.Combine(AppDir, "config.json");
    public static readonly string LogFile = Path.Combine(AppDir, "error.log");

    /// <summary>Старая раскладка (единый .minecraft). Используется только миграцией.</summary>
    public static readonly string LegacyMcDir = Path.Combine(AppDir, "minecraft");

    /// <summary>Удалённые инстансы не стираются сразу: их можно достать отсюда.</summary>
    public static readonly string TrashDir = Path.Combine(AppDir, "trash");

    private static string ResolveAppDir()
    {
        var custom = Environment.GetEnvironmentVariable("NINGLAUNCHER_HOME");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try { return Path.GetFullPath(custom); } catch { }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ninglauncher");
    }
}

public static class Log
{
    private const long MaxLogBytes = 2 * 1024 * 1024;
    private static readonly object Sync = new();

    /// <summary>Ошибки дополнительно уходят в телеметрию: админ видит где и у кого сломалось.</summary>
    public static event Action<Exception, string>? ErrorReported;

    public static void Info(string message) => Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [INFO] {message}\n");

    public static void Error(Exception ex) => Error(ex, GuessWhere(ex));

    public static void Error(Exception ex, string where)
    {
        Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [ERROR] [{where}]\n{ex}\n\n");

        try { ErrorReported?.Invoke(ex, where); }
        catch { }
    }

    /// <summary>Где случилось: Тип.Метод по первому кадру стека.</summary>
    private static string GuessWhere(Exception ex)
    {
        try
        {
            var frame = new System.Diagnostics.StackTrace(ex, true).GetFrames()
                ?.FirstOrDefault(f => f.GetMethod()?.DeclaringType?.Namespace?.StartsWith("NingLauncher") == true);

            var method = frame?.GetMethod();
            if (method != null)
                return $"{method.DeclaringType!.Name}.{method.Name}";
        }
        catch { }

        return ex.TargetSite?.Name ?? "неизвестно";
    }

    private static void Append(string text)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Paths.AppDir);

                // Ротация не должна мешать записи: если файл занят, просто пишем дальше.
                try { RotateIfNeeded(); } catch { }

                File.AppendAllText(Paths.LogFile, text);
            }
        }
        catch { }
    }

    /// <summary>Лог не должен расти бесконечно: старше 2 МБ уезжает в error.log.1.</summary>
    private static void RotateIfNeeded()
    {
        try
        {
            var info = new FileInfo(Paths.LogFile);
            if (!info.Exists || info.Length < MaxLogBytes) return;
            File.Move(Paths.LogFile, Paths.LogFile + ".1", true);
        }
        catch { }
    }
}

public sealed class Account
{
    public string Type { get; set; } = "offline"; // offline | microsoft
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    [JsonConverter(typeof(ProtectedStringConverter))] public string AccessToken { get; set; } = "";
    [JsonConverter(typeof(ProtectedStringConverter))] public string RefreshToken { get; set; } = "";

    [JsonConverter(typeof(ProtectedStringConverter))] public string ApiToken { get; set; } = "";

    /// <summary>
    /// Пароль сайта, сохранённый через DPAPI. Нужен, чтобы молча продлевать сессию:
    /// иначе игроку при каждом истечении токена приходится входить заново.
    /// </summary>
    [JsonConverter(typeof(ProtectedStringConverter))] public string SavedPassword { get; set; } = "";

    public bool RememberPassword { get; set; } = true;
    public bool IsAdmin { get; set; }
    public bool InGamePasswordConfirmed { get; set; }

    [JsonIgnore] public string Key => $"{Type}:{Name.ToLowerInvariant()}";
    [JsonIgnore] public string Label => $"{Name}  ·  {(Type == "microsoft" ? "Microsoft" : "Offline")}";
    [JsonIgnore] public string KindLabel => Type == "microsoft" ? "Microsoft" : "NingSite";
    [JsonIgnore] public string BadgeLabel => IsAdmin ? "Администратор" : InGamePasswordConfirmed ? "Подтверждён" : "Не подтверждён";
    public override string ToString() => Label;

    public static string OfflineUuid(string name)
    {
        var h = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        h[6] = (byte)((h[6] & 0x0F) | 0x30);
        h[8] = (byte)((h[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(h).ToLowerInvariant();
        return $"{hex.Substring(0, 8)}-{hex.Substring(8, 4)}-{hex.Substring(12, 4)}-{hex.Substring(16, 4)}-{hex.Substring(20)}";
    }

    public static bool ValidNick(string? nick)
    {
        if (string.IsNullOrEmpty(nick) || nick.Length < 3 || nick.Length > 16) return false;
        foreach (var ch in nick)
        {
            bool ok = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_';
            if (!ok) return false;
        }
        return true;
    }
}

/// <summary>
/// Инстанс (сборка): отдельная папка versions\&lt;id&gt; со своими модами, мирами,
/// ресурспаками, конфигами и логами. Библиотеки, ассеты и версии игры — общие.
/// </summary>
public sealed class Instance
{
    // Provenance is a one-way identity, never credentials or a source path.
    public string ImportSourceKey { get; set; } = "";
    public string ImportedLoaderVersion { get; set; } = "";
    public bool ImportedRuntimePending { get; set; }
    /// <summary>Имя папки внутри versions. Генерируется один раз и не меняется при переименовании.</summary>
    public List<Services.ManagedFileRecord> ManagedFiles { get; set; } = new();
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Версия, которую запускаем (может быть fabric-loader-1.21.1-0.16.9).</summary>
    public string VersionId { get; set; } = "";

    /// <summary>Версия самой игры для интерфейса и фильтрации модов (1.21.1).</summary>
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string ServerPackKey { get; set; } = "";
    public bool ServerPackPending { get; set; }

    /// <summary>Подключённая внешняя .minecraft: файлы не копируются и не удаляются.</summary>
    public string? RootDir { get; set; }

    // --- Настройки конкретного инстанса ---
    public int? RamMbOverride { get; set; }

    /// <summary>Своя Java для инстанса (пусто — настройка лаунчера или автоподбор).</summary>
    public string JavaPath { get; set; } = "";
    public string PreLaunch { get; set; } = "";
    public string Wrapper { get; set; } = "";
    public string PostExit { get; set; } = "";
    public string LastLogPath { get; set; } = "";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastPlayedAt { get; set; }
    // ---------------------------------------

    [JsonIgnore] public bool IsActive { get; set; }
    [JsonIgnore] public bool IsExternal => !string.IsNullOrEmpty(RootDir);

    /// <summary>Занятое место (заполняется списком инстансов, не сохраняется).</summary>
    [JsonIgnore] public string SizeText { get; set; } = "";

    [JsonIgnore] public bool HasSize => !string.IsNullOrEmpty(SizeText);

    /// <summary>Корень инстанса: versions\&lt;id&gt; или внешняя .minecraft.</summary>
    [JsonIgnore] public string Dir => IsExternal ? RootDir! : Path.Combine(Paths.InstancesDir, Id);

    [JsonIgnore] public string ModsDir => Path.Combine(Dir, "mods");
    [JsonIgnore] public string SavesDir => Path.Combine(Dir, "saves");
    [JsonIgnore] public string ResourcePacksDir => Path.Combine(Dir, "resourcepacks");
    [JsonIgnore] public string ShaderPacksDir => Path.Combine(Dir, "shaderpacks");
    [JsonIgnore] public string DatapacksDir => Path.Combine(Dir, "datapacks");
    [JsonIgnore] public string ConfigDir => Path.Combine(Dir, "config");
    [JsonIgnore] public string LogsDir => Path.Combine(Dir, "logs");

    [JsonIgnore]
    public string Subtitle
    {
        get
        {
            var s = McVersion;
            if (!string.IsNullOrEmpty(Loader))
            {
                var title = Loader.ToLowerInvariant() switch
                {
                    "fabric" => "Fabric",
                    "neoforge" => "NeoForge",
                    "forge" => "Forge",
                    "quilt" => "Quilt",
                    _ => char.ToUpperInvariant(Loader[0]) + Loader.Substring(1),
                };
                s += "  ·  " + title;
                if (Loader == "fabric" && VersionId.StartsWith("fabric-loader-"))
                {
                    var parts = VersionId.Split('-', 4);
                    if (parts.Length == 4) s += " " + parts[2];
                }
                else if (Loader == "neoforge" && VersionId.StartsWith("neoforge-", StringComparison.OrdinalIgnoreCase))
                {
                    s += " " + VersionId["neoforge-".Length..];
                }
            }
            if (IsExternal) s += "  ·  внешняя";
            return s;
        }
    }

    [JsonIgnore] public string Display => $"{Name}  ·  {Subtitle}";
    public override string ToString() => Display;

    /// <summary>Первая буква названия — для плиток и карточек без иконок.</summary>
    [JsonIgnore]
    public string Initial
    {
        get
        {
            var name = (Name ?? "").Trim();
            return name.Length == 0 ? "?" : name[..1].ToUpperInvariant();
        }
    }

    /// <summary>Строка «1.21.1 · Fabric · 2 часа назад» для списка быстрого запуска.</summary>
    [JsonIgnore]
    public string HomeMeta
    {
        get
        {
            var s = Subtitle;
            if (LastPlayedAt is { } played)
            {
                var delta = DateTime.UtcNow - played.ToUniversalTime();
                string ago = delta.TotalMinutes < 2 ? "только что"
                    : delta.TotalHours < 1 ? $"{Math.Max(1, (int)delta.TotalMinutes)} мин назад"
                    : delta.TotalDays < 1 ? $"{Math.Max(1, (int)delta.TotalHours)} ч назад"
                    : delta.TotalDays < 2 ? "вчера"
                    : $"{(int)delta.TotalDays} дн назад";
                s += "  ·  " + ago;
            }
            else
            {
                s += "  ·  ещё не запускался";
            }

            return s;
        }
    }

    /// <summary>Определяет версию игры и загрузчик по json версии во внешней папке.</summary>
    public static (string Mc, string Loader) Describe(string root, string versionId)
    {
        string mc = versionId;
        try
        {
            var file = Path.Combine(root, "versions", versionId, versionId + ".json");
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("inheritsFrom", out var inh) && inh.ValueKind == JsonValueKind.String)
                mc = inh.GetString() ?? versionId;
        }
        catch { }

        return (mc, DetectLoader(versionId));
    }

    public static string DetectLoader(string versionId)
    {
        var low = versionId.ToLowerInvariant();
        if (low.Contains("neoforge")) return "neoforge";
        if (low.Contains("forge")) return "forge";
        if (low.Contains("fabric")) return "fabric";
        if (low.Contains("quilt")) return "quilt";
        return "";
    }
}

/// <summary>Профиль старой версии конфига. Нужен только для миграции на инстансы.</summary>
public sealed class LegacyProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string? RootDir { get; set; }
    public int? RamMbOverride { get; set; }
    public string PreLaunch { get; set; } = "";
    public string Wrapper { get; set; } = "";
    public string PostExit { get; set; } = "";
    public string LastLogPath { get; set; } = "";
}

public sealed class Session
{
    [JsonConverter(typeof(ProtectedStringConverter))] public string Token { get; set; } = "";
    public string Nick { get; set; } = "";
    public string Uuid { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool InGamePasswordConfirmed { get; set; }
    public DateTime SavedAt { get; set; }
}

public sealed class Config
{
    /// <summary>1 — профили с общим .minecraft, 2 — инстансы.</summary>
    public int Schema { get; set; } = 2;

    public List<Account> Accounts { get; set; } = new();
    public string ActiveAccount { get; set; } = "";

    public List<Instance> Instances { get; set; } = new();
    public string ActiveInstance { get; set; } = "";

    public string MsClientId { get; set; } = "";
    public int RamMb { get; set; } = 3072;

    public Session Session { get; set; } = new();

    public bool ShowGameConsole { get; set; } = false;
    public string OnGameLaunch { get; set; } = "hide";
    public string OnGameExit { get; set; } = "show";
    public bool BackupBeforeLaunch { get; set; } = true;
    public bool BackupBeforeModUpdate { get; set; } = true;
    public int BackupRetention { get; set; } = 5;
    public int ConfigBackupRetention { get; set; } = 10;
    public int DownloadLimitKiB { get; set; } = 0;
    public bool EnableNingOverlay { get; set; } = false;
    public string CustomAccent { get; set; } = "";
    public string CustomBackground { get; set; } = "";
    public string CustomText { get; set; } = "";
    // --- НАСТРОЙКИ ---
    public string Theme { get; set; } = "Dark";
    public bool Enable3D { get; set; } = true;
    public bool EnableGlow { get; set; } = true;

    /// <summary>Что показывать на главной: skin | card | head.</summary>
    public string SkinDisplay { get; set; } = "skin";

    /// <summary>Зимнее оформление: auto (по дате) | off | snow | newyear.</summary>
    public string SeasonalTheme { get; set; } = "auto";

    /// <summary>Масштаб интерфейса в процентах: 90 | 100 | 110.</summary>
    public int UiScale { get; set; } = 100;

    /// <summary>Плотность интерфейса: comfort (по умолчанию) | compact.</summary>
    public string Density { get; set; } = "comfort";

    /// <summary>Фон окна: theme (арт темы) | custom (свой файл) | none.</summary>
    public string BackgroundMode { get; set; } = "theme";

    /// <summary>Путь к своей картинке фона (BackgroundMode=custom).</summary>
    public string BackgroundPath { get; set; } = "";

    /// <summary>Затемнение фона, 0–100.</summary>
    public int BackgroundDim { get; set; } = 55;

    /// <summary>Медленное движение обоев; частицы настраиваются отдельно.</summary>
    public bool AnimateWallpaper { get; set; } = true;
    public bool ThemeParticles { get; set; } = true;

    /// <summary>Анимация ходьбы на главной.</summary>
    public bool SkinAnimation { get; set; } = true;

    /// <summary>Скорость ходьбы (множитель).</summary>
    public double SkinWalkSpeed { get; set; } = 1.0;

    /// <summary>Автоматическое вращение скина.</summary>
    public bool SkinRotation { get; set; } = true;

    /// <summary>Скорость вращения, градусов в секунду.</summary>
    public double SkinRotationSpeed { get; set; } = 8.0;

    /// <summary>Размер персонажа: доля высоты карточки (0.3–1.0).</summary>
    public double SkinSize { get; set; } = 0.6;

    public int Volume { get; set; } = 80;
    public bool EnableUiSounds { get; set; } = true;
    public bool EnableLaunchSound { get; set; } = true;

    public string JavaPath { get; set; } = "";
    public string JvmArgs { get; set; } = "";

    public bool AutoUpdateLauncher { get; set; } = true;
    public bool AutoUpdateMods { get; set; } = false;

    /// <summary>Отправлять администратору отчёты об ошибках (ник, место сбоя, стек).</summary>
    public bool SendErrorReports { get; set; } = true;

    /// <summary>Уникальный id этой установки: по нему считается «сколько игроков скачало».</summary>
    public string ClientId { get; set; } = "";

    /// <summary>Лаунчер уже запускался на этой машине (для события firstRun).</summary>
    public bool FirstRunDone { get; set; } = false;

    public bool ImportDiscoveryDone { get; set; } = false;

    /// <summary>Делать резервную копию миров перед каждым запуском игры.</summary>
    public bool BackupWorldsOnLaunch { get; set; } = false;

    public bool EasterEggReverse { get; set; } = false;

    // --- Совместимость со схемой 1 (только чтение, после миграции обнуляется) ---
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LegacyProfile>? Profiles { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveProfile { get; set; }
    // ---------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static Config Load()
    {
        try
        {
            if (File.Exists(Paths.ConfigFile))
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(Paths.ConfigFile), Opts) ?? new Config();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        return new Config();
    }

    public void Save(bool throwOnError = false)
    {
        try
        {
            Directory.CreateDirectory(Paths.AppDir);
            var tmp = Paths.ConfigFile + ".tmp";
            string json = JsonSerializer.Serialize(this, Opts);
            if (File.Exists(Paths.ConfigFile))
                Services.ConfigBackupService.Queue(File.ReadAllText(Paths.ConfigFile), ConfigBackupRetention);
            File.WriteAllText(tmp, json);
            File.Move(tmp, Paths.ConfigFile, true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (throwOnError) throw;
        }
    }
}
