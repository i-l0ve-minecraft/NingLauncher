using System.Text;
namespace NingLauncher.Core.Launch;

public sealed record LaunchArguments(string? InstanceId, string? DataDirectory)
{
    public static LaunchArguments Parse(string[] args)
    {
        string? id = null, home = null;
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (++i >= args.Length) throw new ArgumentException("У параметра запуска нет значения.");
            switch (option)
            {
                case "--launch-instance" when id == null: id = args[i]; break;
                case "--data-dir" when home == null: home = args[i]; break;
                default: throw new ArgumentException("Неизвестный или повторный параметр запуска.");
            }
        }
        if (id != null && !IsInstanceId(id)) throw new ArgumentException("Недопустимый ID инстанса.");
        if (home != null)
        {
            if (home.Length == 0 || !Path.IsPathFullyQualified(home)) throw new ArgumentException("Каталог данных должен быть абсолютным путём.");
            home = Path.GetFullPath(home);
        }
        return new(id, home);
    }
    public static bool IsInstanceId(string id) => id.Length is > 0 and <= 128 && id != "." && id != ".." && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    public static string ForShortcut(string instanceId, string home)
    {
        if (!IsInstanceId(instanceId)) throw new ArgumentException("Недопустимый ID инстанса.");
        if (!Path.IsPathFullyQualified(home)) throw new ArgumentException("Каталог данных должен быть абсолютным путём.");
        return "--launch-instance " + Quote(instanceId) + " --data-dir " + Quote(Path.GetFullPath(home));
    }
    /// <summary>Windows CommandLineToArgvW quoting, not shell escaping. No cmd.exe or PowerShell.</summary>
    public static string Quote(string value)
    {
        if (value.Any(c => c is '\0' or '\r' or '\n')) throw new ArgumentException("Недопустимый символ аргумента.");
        var result = new StringBuilder("\""); int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            result.Append('\\', c == '"' ? slashes * 2 + 1 : slashes); result.Append(c); slashes = 0;
        }
        result.Append('\\', slashes * 2); return result.Append('"').ToString();
    }
}
